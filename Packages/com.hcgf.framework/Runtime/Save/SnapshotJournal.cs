using System;
using System.Collections.Generic;
using HCGF.Core.Storage;
using HCGF.Core;
using System.Text;
using HCGF.Core.Identity;

namespace HCGF.Save
{
    public readonly struct SaveCommitResult
    {
        public SaveCommitStatus Status { get; }
        public string CommitId { get; }
        public bool CapacityExceeded { get; }
        internal SaveCommitResult(string commitId)
        { Status = SaveCommitStatus.NotCommitted; CommitId = commitId; CapacityExceeded = true; }
        public HCGF.Core.OperationResult ToOperationResult()
            => new HCGF.Core.OperationResult(Status == SaveCommitStatus.Committed ? HCGF.Core.OperationStatus.Completed :
                Status == SaveCommitStatus.Indeterminate ? HCGF.Core.OperationStatus.PendingRecovery : HCGF.Core.OperationStatus.Rejected,
                CapacityExceeded ? "snapshot_capacity" : Status == SaveCommitStatus.NotCommitted ? "persistence_not_committed" : null, CommitId);
        public SaveCommitResult(SaveCommitStatus status, string commitId) { Status = status; CommitId = commitId; CapacityExceeded = false; }
    }

    /// <summary>A/B persistence primitive. The service owns model batches, migration and publication.</summary>
    public sealed class SnapshotJournal
    {
        private readonly ISaveSnapshotStore _store;
        private readonly SaveScope _scope;
        private readonly string[] _slotKeys;
        private readonly int _keyBytes;
        private readonly ISerializer _codec;
        private readonly JsonUtilitySerializer _json = new JsonUtilitySerializer();
        private SaveSnapshot _committed;
        // Never expose the mutable committed DTO to callers. Rebuild only when the journal advances.
        private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.Ordinal);
        internal string CommittedId => _committed?.commitId;
        internal long CommittedEpoch => _committed.epoch;
        internal bool BlocksWrites { get; private set; }
        internal bool ContainsEntry(string key) => _keys.Contains(key);

        internal int RemainingBytes { get; private set; }

        private int AvailableBytes(int capacity, int bytes, long reserved)
            => (int)Math.Max(0L, (long)capacity - _keyBytes - bytes - reserved);

        private void InstallCommitted(SaveSnapshot snapshot, int remaining)
        {
            _committed = snapshot;
            RemainingBytes = remaining;
            _keys.Clear();
            BlocksWrites = false;
            if (snapshot == null) return;
            foreach (var entry in snapshot.entries) _keys.Add(entry.saveKey);
            BlocksWrites = snapshot.recovery.Exists(record => record.blocksWrites);
        }

        private OperationTiming _pendingTiming;
        private SaveSnapshot _pending;
        private string _pendingRaw;
        private int _pendingRemaining;
        private int _slot = -1;
        private int _pendingSlot;
        private bool _loaded;
        private bool _writing;
        public bool RecoveryRequired { get; private set; }
        public bool RecoveredOlderSlot { get; private set; }
        public string PendingCommitId => _pending?.commitId;
        public SaveSnapshot Committed => _committed == null ? null : Clone(_committed);

        public SnapshotJournal(ISaveSnapshotStore store, SaveScope scope, string integrityKey)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            if (!scope.IsValid) throw new ArgumentException("Scope is required.", nameof(scope));
            if (!store.Capabilities.IndependentRecords || !store.Capabilities.ConfirmsPersistence)
                throw new NotSupportedException("Snapshot store must isolate records and confirm host persistence.");
            if (string.IsNullOrWhiteSpace(integrityKey)) throw new ArgumentException("Integrity key is required.", nameof(integrityKey));
            _scope = scope;
            var prefix = "hcgf.snapshot." + scope.StorageId + ".";
            _slotKeys = new[] { prefix + "0", prefix + "1" };
            _keyBytes = Encoding.UTF8.GetByteCount(_slotKeys[0]);
            _codec = new IntegritySerializer(_json, integrityKey, false, false);
        }

        public void Load()
        {
            if (_loaded || _pending != null) throw new InvalidOperationException("A journal loads once; recover pending writes without reloading cached data.");
            try
            {
                var a = ReadSlot(0, out var badA, out var bytesA);
                var b = ReadSlot(1, out var badB, out var bytesB);
                if (a == null && b == null && (badA || badB)) throw new InvalidOperationException("No valid snapshot; recovery is required, not defaults.");
                if (a != null && b != null)
                {
                    if (a.generation == b.generation && _json.Serialize(a) != _json.Serialize(b))
                        throw new InvalidOperationException("Conflicting snapshots at the same generation.");
                    var newer = a.generation >= b.generation ? a : b;
                    var older = ReferenceEquals(newer, a) ? b : a;
                    if (newer.epoch < older.epoch) throw new InvalidOperationException("Snapshot crosses a known reset watermark.");
                }
                _slot = b != null && (a == null || b.generation > a.generation) ? 1 : a != null ? 0 : -1;
                var selected = _slot == 0 ? a : _slot == 1 ? b : null;
                InstallCommitted(selected, AvailableBytes(_store.Capabilities.MaxRecordBytes,
                    _slot == 0 ? bytesA : bytesB, ReservedBytes(selected)));
                RecoveredOlderSlot = badA || badB;
                RecoveryRequired = RecoveredOlderSlot; // Do not silently overwrite evidence or replay paid operations.
                _loaded = true;
            }
            catch { RecoveryRequired = true; throw; }
        }

        public SaveSnapshot CreateCandidate()
        {
            RequireWritable();
            return _committed == null ? new SaveSnapshot { scopeId = _scope.StorageId } : Clone(_committed);
        }

        public SaveCommitResult Commit(SaveSnapshot candidate) => CommitInternal(candidate, false, OperationTiming.Begin());
        internal SaveCommitResult CommitInternal(SaveSnapshot candidate, bool replica, OperationTiming timing)
        {
            RequireWritable();
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            var copy = timing.Stamp();
            var next = Clone(candidate);
            timing.End(copy, TimingStage.Copy);
            if (next.scopeId != _scope.StorageId || next.generation != (_committed?.generation ?? 0) ||
                (_committed == null ? !string.IsNullOrEmpty(next.commitId) : next.commitId != _committed.commitId) || next.epoch < (_committed?.epoch ?? 0) || (!replica && next.epoch > (_committed?.epoch ?? 0) + 1))
                throw new InvalidOperationException("Stale or foreign snapshot candidate.");
            next.generation = checked(next.generation + 1);
            next.commitId = Guid.NewGuid().ToString("N");
            var encode = timing.Stamp();
            var status = TimingResult.Failed;
            try
            {
                next.Seal(_scope);
                var raw = _codec.Serialize(next);
                var bytes = Encoding.UTF8.GetByteCount(raw);
                // Only the unused part of a reservation competes with other writes.
                var reserved = ReservedBytes(next);
                var capacity = _store.Capabilities.MaxRecordBytes;
                if (bytes + reserved + (reserved > 0 ? _keyBytes : 0) > capacity)
                {
                    status = TimingResult.NotCommitted;
                    return new SaveCommitResult(next.commitId);
                }
                // No adapter callbacks or serialization between durable confirmation and installation.
                _pendingRemaining = AvailableBytes(capacity, bytes, reserved);
                _pendingTiming = timing;
                _pending = next;
                _pendingRaw = raw;
                _pendingSlot = _slot == 0 ? 1 : 0;
                status = TimingResult.Ok;
            }
            finally { timing.End(encode, TimingStage.Encode, status); }
            return WritePending();
        }

        /// <summary>Retries the exact bytes and commit ID. Never recomputes an economic increment.</summary>
        public SaveCommitResult RecoverPending()
        {
            if (_pending == null || _writing) throw new InvalidOperationException("No retryable pending candidate.");
            return WritePending(true);
        }

        // Only the signed Prepared format-import record may authorize repair of the first interrupted slot.
        internal SaveCommitResult ResumeInitialImport(SaveSnapshot prepared, bool resuming)
        {
            if (_loaded || _writing || _pending != null) throw new InvalidOperationException("Import recovery requires a fresh journal.");
            prepared.Validate(_scope);
            if (prepared.generation != 1 || prepared.epoch != 0 || string.IsNullOrWhiteSpace(prepared.importId))
                throw new InvalidOperationException("Invalid initial import candidate.");
            var a = ReadSlot(0, out _, out _);
            var b = ReadSlot(1, out var badB, out _);
            if (b != null || badB || (a != null && _json.Serialize(a) != _json.Serialize(prepared)))
                throw new InvalidOperationException("Import candidate conflicts with existing snapshot evidence.");
            var next = Clone(prepared);
            var raw = _codec.Serialize(next);
            _pendingRemaining = AvailableBytes(_store.Capabilities.MaxRecordBytes, Encoding.UTF8.GetByteCount(raw), ReservedBytes(next));
            _pendingTiming = OperationTiming.Begin();
            _pending = next; _pendingRaw = raw; _pendingSlot = 0; _loaded = true;
            // Even a valid cached read cannot acknowledge a prior ambiguous write; repeat the same bytes.
            return WritePending(resuming);
        }

        private SaveCommitResult WritePending(bool recovering = false)
        {
            _writing = true;
            SaveCommitStatus status;
            try
            {
                var start = _pendingTiming.Stamp();
                try { status = _store.Write(Key(_pendingSlot), _pendingRaw); }
                catch { status = SaveCommitStatus.Indeterminate; }
                if (!Enum.IsDefined(typeof(SaveCommitStatus), status)) status = SaveCommitStatus.Indeterminate;
                // A failed retry cannot disprove an earlier ambiguous write.
                if (RecoveryRequired && status == SaveCommitStatus.NotCommitted) status = SaveCommitStatus.Indeterminate;
                _pendingTiming.End(start, recovering ? TimingStage.Recover : TimingStage.Write,
                    status == SaveCommitStatus.Committed ? TimingResult.Committed :
                    status == SaveCommitStatus.NotCommitted ? TimingResult.NotCommitted : TimingResult.Indeterminate);
                var result = new SaveCommitResult(status, _pending.commitId);
                if (status == SaveCommitStatus.Committed)
                {
                    InstallCommitted(_pending, _pendingRemaining);
                    _slot = _pendingSlot;
                    RecoveryRequired = false;
                    _pending = null; _pendingRaw = null;
                }
                else if (status == SaveCommitStatus.NotCommitted && !RecoveryRequired)
                {
                    _pending = null; _pendingRaw = null;
                }
                else RecoveryRequired = true;
                return result;
            }
            finally { _writing = false; }
        }

        private SaveSnapshot ReadSlot(int slot, out bool invalid, out int bytes)
        {
            invalid = false;
            bytes = 0;
            var raw = _store.Read(Key(slot)); // Read failures are not missing slots.
            if (raw == null) return null;
            try
            {
                bytes = Encoding.UTF8.GetByteCount(raw);
                if (bytes > _store.Capabilities.MaxRecordBytes) throw new InvalidOperationException("Oversized snapshot.");
                var value = _codec.Deserialize<SaveSnapshot>(raw) ?? throw new InvalidOperationException("Empty snapshot.");
                value.Validate(_scope);
                return value;
            }
            catch (NotSupportedException) { throw; } // Never overwrite a future format with an older client.
            catch { invalid = true; return null; }
        }
        private long ReservedBytes(SaveSnapshot snapshot)
        {
            if (snapshot == null) return 0;
            long reserved = 0;
            foreach (var record in snapshot.recovery)
            {
                if (record.reservationBytes == 0) continue;
                var used = Encoding.UTF8.GetByteCount(_json.Serialize(record));
                reserved += Math.Max(0, record.reservationBytes - used);
            }
            return reserved;
        }

        private void RequireWritable()
        {
            if (!_loaded || RecoveryRequired || _writing || _pending != null)
                throw new InvalidOperationException("Snapshot journal is not writable; load or recover first.");
        }
        private string Key(int slot) => _slotKeys[slot];
#if UNITY_EDITOR
        internal int CloneCount { get; private set; }
#endif
        private SaveSnapshot Clone(SaveSnapshot value)
        {
#if UNITY_EDITOR
            CloneCount++;
#endif
            return value.Copy();
        }
    }
}
