using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Storage;
using HCGF.Core.Identity;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Tests")]
// CloudSaveCoordinator still uses OwnedSaveWriter. Purchases also attaches protected records.
// Account switching and guest import use only the public account capability.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Cloud")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Purchases")]

namespace HCGF.Save
{
    /// <summary>Model SPI: prepare detached data, install all models, then publish projections.</summary>
    public interface ISnapshotSaveable : ISaveable
    {
        string ModuleId { get; }
        int SchemaVersion { get; }
        SaveResetPolicy ResetPolicy { get; }
        bool SyncEligible { get; }
        long Revision { get; }
        void Bind(object owner, Action requireMutation, ISerializer serializer);
        ModelCapture Capture(ISerializer serializer);
        object PrepareInstall(string payload, int schema, ISerializer serializer);
        string UpgradePayload(string payload, int schema, ISerializer serializer);
        void Install(object prepared);
        void Publish();
        void Acknowledge(long revision);
        string DefaultPayload(ISerializer serializer);
        string NormalizeLegacy(string payload, ISerializer legacySerializer, ISerializer targetSerializer);
    }

    public readonly struct ModelCapture
    {
        public ISnapshotSaveable Model { get; }
        public long Revision { get; }
        public string Payload { get; }
        public ModelCapture(ISnapshotSaveable model, long revision, string payload)
        { Model = model; Revision = revision; Payload = payload; }
    }

    /// <summary>A synchronous detached draft. Never await or perform external effects while preparing it.</summary>
    public sealed class SaveBatch
    {
        internal readonly OperationTiming Timing = OperationTiming.Begin();
        internal readonly object Owner;
        internal readonly string BaseCommitId;
        internal readonly Dictionary<ISnapshotSaveable, Draft> Drafts = new Dictionary<ISnapshotSaveable, Draft>();
        internal bool Consumed;
        internal readonly List<Action> Notifications = new List<Action>();
        /// <summary>Best-effort presentation/telemetry only. Durable business effects must be in the draft.</summary>
        public void NotifyAfterCommit(Action notification)
        {
            if (Consumed) throw new InvalidOperationException("Batch has already been submitted.");
            Notifications.Add(notification ?? throw new ArgumentNullException(nameof(notification)));
        }
        internal ProtectedSaveRecord RecoveryRecord;
        internal readonly List<ProtectedSaveRecord> RecoveryRecords = new List<ProtectedSaveRecord>();
        internal SnapshotSyncMetadata Sync;
        internal List<SnapshotEntry> RemoteEntries;
        internal long RemoteEpoch;
        /// <summary>Coordination SPI: metadata changes commit atomically with ordinary dirty data.</summary>
        public void SetSyncMetadata(SnapshotSyncMetadata metadata)
        {
            if (Consumed || metadata == null) throw new InvalidOperationException("Invalid or consumed sync batch.");
            var json = new JsonUtilitySerializer();
            Sync = json.Deserialize<SnapshotSyncMetadata>(json.Serialize(metadata));
        }
        /// <summary>Explicit remote-conflict resolution. Missing entries are retained, never treated as deletions.</summary>
        public void ApplyRemoteEntries(IEnumerable<SnapshotEntry> entries, long epoch)
        {
            if (Consumed || entries == null || epoch < 0) throw new InvalidOperationException("Invalid remote batch.");
            var json = new JsonUtilitySerializer(); var copy = new List<SnapshotEntry>(); var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry == null || !entry.syncEligible || !keys.Add(entry.saveKey)) throw new InvalidOperationException("Invalid remote entry.");
                copy.Add(json.Deserialize<SnapshotEntry>(json.Serialize(entry)));
            }
            RemoteEntries = copy; RemoteEpoch = epoch;
        }
        private readonly ISerializer _serializer;
        private readonly Func<ISnapshotSaveable, bool> _isRegistered;
        internal SaveBatch(object owner, string commitId, ISerializer serializer, Func<ISnapshotSaveable, bool> isRegistered)
        { Owner = owner; BaseCommitId = commitId; _serializer = serializer; _isRegistered = isRegistered; }
        public T Edit<T>(SaveableModel<T> model) where T : class, new()
        {
            if (Consumed) throw new InvalidOperationException("Batch has already been submitted.");
            if (model == null || !_isRegistered(model)) throw new InvalidOperationException("Batch model is not registered in this save session.");
            if (Drafts.TryGetValue(model, out var existing)) return (T)existing.Value;
            var start = Timing.Stamp();
            var status = TimingResult.Failed;
            try
            {
                var capture = ((ISnapshotSaveable)model).Capture(_serializer);
                if (capture.Revision != model.Revision) throw new InvalidOperationException("Model changed during capture.");
                var value = _serializer.Deserialize<T>(capture.Payload) ?? throw new InvalidOperationException("Serializer produced an empty draft.");
                if (capture.Revision != model.Revision) throw new InvalidOperationException("Model changed during draft decoding.");
                Drafts.Add(model, new Draft(capture.Revision, value, () => _serializer.Serialize(value)));
                status = TimingResult.Ok;
                return value;
            }
            finally { Timing.End(start, TimingStage.Edit, status); }
        }
        internal sealed class Draft
        {
            internal readonly long Revision;
            internal readonly object Value;
            internal readonly Func<string> Serialize;
            internal Draft(long revision, object value, Func<string> serialize) { Revision = revision; Value = value; Serialize = serialize; }
        }
    }

    /// <summary>One per coordinator. Never recover another producer's candidate, even for the same player.</summary>
    internal sealed class OwnedSaveWriter
    {
        private readonly ISaveService _save;
        private readonly IPlayerSession _session;
        private PlayerSessionSnapshot _owner;
        private string _pending;
        internal OwnedSaveWriter(ISaveService save, IPlayerSession session) { _save = save; _session = session; }

        internal SaveCommitResult Commit(SaveBatch batch)
        {
            var owner = _session.Current;
            var result = _save.Commit(batch);
            if (result.Status == SaveCommitStatus.Indeterminate)
            {
                _owner = owner;
                _pending = result.CommitId;
            }
            return result;
        }

        // Null means no matching candidate. The caller still checks readiness after notifications.
        internal SaveCommitResult? RetryPending()
        {
            if (_pending == null || !(_save is SaveService local) || local.PendingCommitId != _pending ||
                !_session.IsCurrent(_owner)) return null;
            var id = _pending;
            var retry = local.RecoverPending();
            if (retry.Status == SaveCommitStatus.Committed && _pending == id) _pending = null;
            return retry;
        }
    }

    /// <summary>Owns the synchronous model/commit critical section. No game reward policy lives here.</summary>
    internal sealed class SaveCommitCoordinator
    {
        private readonly SnapshotJournal _journal;
        private readonly ISerializer _serializer;
        private readonly List<ISnapshotSaveable> _models;
        private List<ModelCapture> _pendingCaptures;
        private Dictionary<ISnapshotSaveable, object> _pendingInstalls;
        private bool _busy;
        private bool _installFailed;
        private List<Action> _pendingNotifications;
        private List<Action> _completedNotifications;
        private OperationTiming _timing;
        internal bool RecoveryRequired => _installFailed || _journal.RecoveryRequired;
        internal bool IsBusy => _busy;
        internal SaveCommitCoordinator(SnapshotJournal journal, ISerializer serializer, List<ISnapshotSaveable> models)
        { _journal = journal; _serializer = serializer; _models = models; }
        internal SaveBatch BeginBatch()
        {
            EnsureWritable();
            return new SaveBatch(this, _journal.CommittedId, _serializer, _models.Contains);
        }
        internal SaveCommitResult Commit(SaveBatch batch, bool all = false, bool resetProgress = false)
        {
            EnsureWritable();
            if (batch != null && (batch.Owner != this || batch.Consumed || batch.BaseCommitId != _journal.CommittedId))
                throw new InvalidOperationException("Stale, foreign or already consumed save batch.");
            _busy = true;
            long prepare = 0;
            try
            {
                _timing = batch?.Timing ?? OperationTiming.Begin();
                var copy = _timing.Stamp();
                var candidate = _journal.CreateCandidate();
                _timing.End(copy, TimingStage.Copy);
                prepare = _timing.Stamp();
                if (batch?.RecoveryRecord != null)
                {
                    candidate.recovery.RemoveAll(r => r.kind == batch.RecoveryRecord.kind && r.id == batch.RecoveryRecord.id);
                    candidate.recovery.Add(batch.RecoveryRecord);
                }
                if (batch != null) foreach (var record in batch.RecoveryRecords)
                {
                    candidate.recovery.RemoveAll(r => r.kind == record.kind && r.id == record.id);
                    candidate.recovery.Add(record);
                }
                if (batch?.Sync != null) candidate.sync = batch.Sync;
                if (batch?.RemoteEntries != null)
                {
                    if (resetProgress || batch.Drafts.Count > 0 || batch.RemoteEpoch < candidate.epoch || candidate.recovery.Exists(r => r.blocksReset))
                        throw new InvalidOperationException("Remote application cannot mix drafts/reset or cross a newer reset epoch.");
                    candidate.epoch = batch.RemoteEpoch;
                    foreach (var remote in batch.RemoteEntries)
                    {
                        var existing = candidate.entries.Find(e => e.saveKey == remote.saveKey);
                        if (existing != null && (!existing.syncEligible || existing.moduleId != remote.moduleId || existing.resetPolicy != remote.resetPolicy))
                            throw new InvalidOperationException("Remote entry conflicts with local-only data or module ownership.");
                        if (existing != null) candidate.entries.Remove(existing);
                        candidate.entries.Add(remote);
                    }
                }
                if (resetProgress)
                {
                    if (candidate.recovery.Exists(r => r.blocksReset)) throw new InvalidOperationException("Unresolved protected records block progress reset.");
                    candidate.epoch = checked(candidate.epoch + 1);
                }
                var captures = new List<ModelCapture>();
                var installs = new Dictionary<ISnapshotSaveable, object>();
                foreach (var model in _models)
                {
                    var remoteEntry = batch?.RemoteEntries?.Find(e => e.saveKey == model.SaveKey);
                    if (remoteEntry != null)
                    {
                        if (!model.SyncEligible || remoteEntry.moduleId != model.ModuleId || remoteEntry.resetPolicy != model.ResetPolicy) throw new InvalidOperationException("Remote model ownership/policy mismatch.");
                        var prepared = model.PrepareInstall(remoteEntry.payload, remoteEntry.schemaVersion, _serializer);
                        if (remoteEntry.schemaVersion < model.SchemaVersion)
                        {
                            remoteEntry.payload = model.UpgradePayload(remoteEntry.payload, remoteEntry.schemaVersion, _serializer);
                            remoteEntry.schemaVersion = model.SchemaVersion;
                        }
                        installs.Add(model, prepared); captures.Add(new ModelCapture(model, model.Revision, remoteEntry.payload));
                        continue;
                    }
                    var drafted = batch != null && batch.Drafts.ContainsKey(model);
                    var reset = resetProgress && model.ResetPolicy == SaveResetPolicy.ResetProgress;
                    if (!all && !model.IsDirty && !drafted && !reset && candidate.entries.Exists(e => e.saveKey == model.SaveKey)) continue;
                    // Edit already captured a detached projection. Serializing the superseded live
                    // payload again would repeat OnBeforeSave and discard its entire result.
                    ModelCapture capture;
                    if (drafted)
                    {
                        var draft = batch.Drafts[model];
                        if (draft.Revision != model.Revision) throw new InvalidOperationException("Model changed after batch preparation: " + model.SaveKey);
                        capture = new ModelCapture(model, draft.Revision, draft.Serialize());
                    }
                    else if (reset) capture = new ModelCapture(model, model.Revision, model.DefaultPayload(_serializer));
                    else capture = model.Capture(_serializer);
                    var payload = capture.Payload;
                    var validated = model.PrepareInstall(payload, model.SchemaVersion, _serializer);
                    if (drafted || reset) installs.Add(model, validated);
                    captures.Add(capture);
                    var entry = candidate.entries.Find(e => e.saveKey == model.SaveKey);
                    if (entry == null) { entry = new SnapshotEntry { saveKey = model.SaveKey }; candidate.entries.Add(entry); }
                    entry.moduleId = model.ModuleId; entry.schemaVersion = model.SchemaVersion;
                    entry.resetPolicy = model.ResetPolicy; entry.syncEligible = model.SyncEligible; entry.payload = payload;
                }
                // Serializers and custom model hooks must not silently change another captured model.
                foreach (var capture in captures)
                    if (capture.Model.Revision != capture.Revision) throw new InvalidOperationException("Model changed during save capture.");
                if (batch != null) batch.Consumed = true;
                _timing.End(prepare, TimingStage.Prepare);
                prepare = 0;
                var result = _journal.CommitInternal(candidate, batch?.RemoteEntries != null, _timing);
                _pendingCaptures = captures; _pendingInstalls = installs;
                _pendingNotifications = batch?.Notifications;
                Complete(result);
                return result;
            }
            finally
            {
                if (prepare != 0) _timing.End(prepare, TimingStage.Prepare, TimingResult.Failed);
                _busy = false;
                NotifyCompleted();
            }
        }
        internal SaveCommitResult Recover()
        {
            if (_busy || _installFailed) throw new InvalidOperationException("Reload the committed snapshot after an installation failure.");
            _busy = true;
            try { var result = _journal.RecoverPending(); Complete(result); return result; }
            finally { _busy = false; NotifyCompleted(); }
        }
        private void Complete(SaveCommitResult result)
        {
            if (result.Status == SaveCommitStatus.Indeterminate) return;
            if (result.Status == SaveCommitStatus.Committed)
            {
                try
                {
                    foreach (var capture in _pendingCaptures)
                        if (_pendingInstalls.ContainsKey(capture.Model) && capture.Model.Revision != capture.Revision)
                            throw new InvalidOperationException("A drafted model changed during persistence; reload the committed snapshot.");
                    foreach (var pair in _pendingInstalls) pair.Key.Install(pair.Value);
                    foreach (var capture in _pendingCaptures)
                        if (!_pendingInstalls.ContainsKey(capture.Model)) capture.Model.Acknowledge(capture.Revision);
                }
                catch { _installFailed = true; throw; }
                // Notifications cannot turn durable success into a retryable business failure.
                foreach (var pair in _pendingInstalls)
                    try { pair.Key.Publish(); } catch (Exception) { WarnNotificationFailure(); }
                _completedNotifications = _pendingNotifications;
            }
            _pendingCaptures = null; _pendingInstalls = null;
            _pendingNotifications = null;
        }
        private void NotifyCompleted()
        {
            var notifications = _completedNotifications;
            _completedNotifications = null;
            if (notifications == null) return;
            // A callback can synchronously submit another batch.
            var timing = _timing;
            var start = timing.Stamp();
            var status = TimingResult.Ok;
            foreach (var notify in notifications)
                try { notify(); }
                catch (Exception)
                {
                    status = TimingResult.Failed;
                    WarnNotificationFailure();
                }
            timing.End(start, TimingStage.Notify, status);
        }
        private static void WarnNotificationFailure()
        {
            // Exception messages are application data. A custom logger can also throw.
            try { Log.Warning("Save", "Post-commit notification failed. The snapshot is committed."); }
            catch (Exception) { }
        }
        private void EnsureWritable()
        {
            if (_busy || RecoveryRequired) throw new InvalidOperationException("Save session is committing or requires recovery.");
        }
    }
}
