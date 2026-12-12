using System;
using System.Collections.Generic;
using HCGF.Core.Storage;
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

        private void InstallCommitted(SaveSnapshot snapshot, int bytes)
        {
            _committed = snapshot;
            RemainingBytes = (int)Math.Max(0L, _store.Capabilities.MaxRecordBytes - _keyBytes - bytes - ReservedBytes(snapshot));
            _keys.Clear();
            BlocksWrites = false;
            if (snapshot == null) return;
            foreach (var entry in snapshot.entries) _keys.Add(entry.saveKey);
            BlocksWrites = snapshot.recovery.Exists(record => record.blocksWrites);
        }

        private SaveSnapshot _pending;
        private string _pendingRaw;
        private int _pendingBytes;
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
                InstallCommitted(_slot == 0 ? a : _slot == 1 ? b : null, _slot == 0 ? bytesA : bytesB);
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

        public SaveCommitResult Commit(SaveSnapshot candidate) => CommitInternal(candidate, false);
        internal SaveCommitResult CommitReplica(SaveSnapshot candidate) => CommitInternal(candidate, true);
        private SaveCommitResult CommitInternal(SaveSnapshot candidate, bool replica)
        {
            RequireWritable();
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            var next = Clone(candidate);
            if (next.scopeId != _scope.StorageId || next.generation != (_committed?.generation ?? 0) ||
                (_committed == null ? !string.IsNullOrEmpty(next.commitId) : next.commitId != _committed.commitId) || next.epoch < (_committed?.epoch ?? 0) || (!replica && next.epoch > (_committed?.epoch ?? 0) + 1))
                throw new InvalidOperationException("Stale or foreign snapshot candidate.");
            next.generation = checked(next.generation + 1);
            next.commitId = Guid.NewGuid().ToString("N");
            next.Seal(_scope);
            var raw = _codec.Serialize(next);
            // A reservation survives restart and competes with every writer, including cloud metadata.
            // Charge only the unused part as a receipt grows. Include key bytes for host KV quotas.
            var bytes = Encoding.UTF8.GetByteCount(raw);
            var reserved = ReservedBytes(next);
            if (bytes + reserved + (reserved > 0 ? _keyBytes : 0) > _store.Capabilities.MaxRecordBytes)
                return new SaveCommitResult(next.commitId);
            _pending = next;
            _pendingRaw = raw;
            _pendingBytes = bytes;
            _pendingSlot = _slot == 0 ? 1 : 0;
            return WritePending();
        }

        /// <summary>Retries the exact bytes and commit ID. Never recomputes an economic increment.</summary>
        public SaveCommitResult RecoverPending()
        {
            if (_pending == null || _writing) throw new InvalidOperationException("No retryable pending candidate.");
            return WritePending();
        }

        // Only the signed Prepared format-import record may authorize repair of the first interrupted slot.
        internal SaveCommitResult ResumeInitialImport(SaveSnapshot prepared)
        {
            if (_loaded || _writing || _pending != null) throw new InvalidOperationException("Import recovery requires a fresh journal.");
            prepared.Validate(_scope);
            if (prepared.generation != 1 || prepared.epoch != 0 || string.IsNullOrWhiteSpace(prepared.importId))
                throw new InvalidOperationException("Invalid initial import candidate.");
            var a = ReadSlot(0, out _, out _);
            var b = ReadSlot(1, out var badB, out _);
            if (b != null || badB || (a != null && _json.Serialize(a) != _json.Serialize(prepared)))
                throw new InvalidOperationException("Import candidate conflicts with existing snapshot evidence.");
            _pending = Clone(prepared); _pendingRaw = _codec.Serialize(_pending); _pendingSlot = 0; _loaded = true;
            _pendingBytes = Encoding.UTF8.GetByteCount(_pendingRaw);
            // Even a valid cached read cannot acknowledge a prior ambiguous write; repeat the same bytes.
            return WritePending();
        }

        private SaveCommitResult WritePending()
        {
            _writing = true;
            SaveCommitStatus status;
            try
            {
                try { status = _store.Write(Key(_pendingSlot), _pendingRaw); }
                catch { status = SaveCommitStatus.Indeterminate; }
                if (!Enum.IsDefined(typeof(SaveCommitStatus), status)) status = SaveCommitStatus.Indeterminate;
                // A failed retry cannot disprove an earlier ambiguous write.
                if (RecoveryRequired && status == SaveCommitStatus.NotCommitted) status = SaveCommitStatus.Indeterminate;
                var result = new SaveCommitResult(status, _pending.commitId);
                if (status == SaveCommitStatus.Committed)
                {
                    InstallCommitted(_pending, _pendingBytes);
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
