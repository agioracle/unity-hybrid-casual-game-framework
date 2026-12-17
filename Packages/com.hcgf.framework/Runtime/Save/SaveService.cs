using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;

namespace HCGF.Save
{
    [Serializable]
    public sealed class SaveSettings
    {
        public const string DefaultIntegritySalt = "hcgf-change-me-per-game";

        [UnityEngine.Tooltip("Seconds between automatic saves of dirty models. 0 disables autosave.")]
        public float autoSaveInterval = 10f;

        // Legacy serialized field. Snapshot integrity is mandatory in all builds.
        [UnityEngine.HideInInspector]
        public bool enableIntegrityInRelease = true;

        [UnityEngine.Tooltip("Project-specific HMAC salt. Override per game in FrameworkSettings.")]
        public string integritySalt = DefaultIntegritySalt;

        /// <summary>Explicit one-time migration only. Unscoped keys have no verified player identity.</summary>
        [NonSerialized] public bool importUnscopedGuestSaves;
    }

    /// <summary>Local snapshot confirmed after an ambiguous write. No remote settlement is implied.</summary>
    public readonly struct LocalSaveRecoveredEvent
    {
        public readonly string CommitId;
        public LocalSaveRecoveredEvent(string commitId) => CommitId = commitId;

        /// <summary>Subscribe immediately on PendingRecovery for a local commit. Cancellation only stops this observer.</summary>
        public static async UniTask WaitAsync(IEventBus bus, string commitId, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(commitId)) throw new ArgumentException("Missing commit ID.", nameof(commitId));
            var signal = new UniTaskCompletionSource();
            using var subscription = bus.Subscribe<LocalSaveRecoveredEvent>(e =>
            {
                if (e.CommitId == commitId) signal.TrySetResult();
            });
            await signal.Task.AttachExternalCancellation(ct);
        }
    }

    public interface ISaveService
    {
        bool IsLoaded { get; }
        bool RecoveryRequired { get; }
        SaveSnapshot CommittedSnapshot { get; }
        void Register(ISaveable saveable);
        void LoadAll();
        void SaveDirty();
        void SaveAll();
        SaveBatch BeginBatch();
        SaveCommitResult Commit(SaveBatch batch);
        SaveCommitResult RecoverPending();
        SaveCommitResult ResetProgress(SaveScope scope, long epoch);
        [Obsolete("Use ResetProgress with captured scope/epoch. This does not delete accounts, orders or paid assets.")]
        void DeleteAll();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SaveService : ISaveService, IDisposable
    {
        private readonly IEventBus _bus;
        private readonly IKeyValueStorage _legacy;
        private readonly ISerializer _serializer;
        private readonly SaveSettings _settings;
        private readonly ISaveSnapshotStore _store;
        private readonly IPlayerSession _session;
        private readonly List<ISnapshotSaveable> _models = new List<ISnapshotSaveable>();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly IDisposable _pauseSubscription;
        private readonly IDisposable _quitSubscription;
        private SnapshotJournal _journal;
        private SaveCommitCoordinator _commits;
        private PlayerSessionSnapshot _owner;
        private bool _loading;
        private bool _stopping;
        private bool _drained;
        private string _pendingLocal;
        private bool _disposed;
        private bool _loadFailed;
        private bool _autoSaveStarted;
        private SnapshotJournal _stagedJournal;
        private SaveScope _stagedScope;
        public bool IsLoaded { get; private set; }
        public bool RecoveryRequired => _loadFailed || (_commits?.RecoveryRequired ?? false);
        public SaveSnapshot CommittedSnapshot => _journal?.Committed;
#if UNITY_EDITOR
        internal int SnapshotCloneCount => _journal.CloneCount;
#endif
        internal string PendingCommitId => _journal?.PendingCommitId;
        internal int RemainingBytes => _journal?.RemainingBytes ?? 0;
        internal bool CanWrite => IsLoaded && !_loading && !_stopping && !RecoveryRequired &&
            !_journal.BlocksWrites && !_commits.IsBusy && _session.IsCurrent(_owner);

        [UnityEngine.Scripting.Preserve]
        public SaveService(IKeyValueStorage storage, ISerializer serializer, IEventBus bus, SaveSettings settings,
            ISaveSnapshotStore snapshotStore, IPlayerSession session, ICloudSaveSync cloudSync = null)
        {
            _legacy = storage ?? throw new ArgumentNullException(nameof(storage));
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _store = snapshotStore ?? throw new ArgumentNullException(nameof(snapshotStore));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            if (cloudSync != null && !(cloudSync is NullCloudSaveSync))
                throw new NotSupportedException("Legacy ICloudSaveSync writes raw KV and cannot run with snapshot saves. Upgrade the cloud adapter.");
            _bus = bus;
            _pauseSubscription = bus.Subscribe<AppPauseEvent>(e => { if (e.IsPaused) TryAutoSave(); });
            _quitSubscription = bus.Subscribe<AppQuitEvent>(_ => TryAutoSave());
        }
        public void Register(ISaveable saveable)
        {
            EnsureAlive();
            if (_loading || _stopping || RecoveryRequired) throw new InvalidOperationException("Cannot register during save loading/shutdown/recovery.");
            if (saveable == null) throw new ArgumentNullException(nameof(saveable));
            if (!(saveable is ISnapshotSaveable model)) throw new NotSupportedException("Implement the snapshot model SPI: " + saveable.GetType().FullName);
            if (_models.Contains(model)) return;
            if (string.IsNullOrWhiteSpace(model.SaveKey) || string.IsNullOrWhiteSpace(model.ModuleId) || model.SchemaVersion < 1)
                throw new ArgumentException("SaveKey, ModuleId and schema must be valid.", nameof(saveable));
            if (_models.Exists(m => m.SaveKey == model.SaveKey)) throw new InvalidOperationException("Duplicate SaveKey '" + model.SaveKey + "'.");
            if (IsLoaded) RequireCurrent();
            model.Bind(this, RequireModelMutation, _serializer);
            if (IsLoaded)
            {
                RequireCurrent();
                var entry = _journal.Committed.entries.Find(e => e.saveKey == model.SaveKey);
                if (entry != null)
                {
                    if (entry.moduleId != model.ModuleId) throw new InvalidOperationException("SaveKey changed module ownership.");
                    var prepared = model.PrepareInstall(entry.payload, entry.schemaVersion, _serializer);
                    if (entry.schemaVersion < model.SchemaVersion)
                    {
                        var payload = model.UpgradePayload(entry.payload, entry.schemaVersion, _serializer);
                        _models.Add(model);
                        try
                        {
                            var batch = _commits.BeginBatch();
                            batch.Drafts.Add(model, new SaveBatch.Draft(model.Revision, prepared, () => payload));
                            RequireCommitted(_commits.Commit(batch));
                        }
                        catch { _loadFailed = true; throw; }
                        return;
                    }
                    ValidateModelPolicy(entry, model);
                    try { model.Install(prepared); }
                    catch { _loadFailed = true; throw; }
                    Publish(model);
                }
                else
                {
                    // Persist the initialized entry before making it available; no legacy import after the watermark.
                    var payload = model.DefaultPayload(_serializer);
                    var prepared = model.PrepareInstall(payload, model.SchemaVersion, _serializer);
                    _models.Add(model);
                    try
                    {
                        var batch = _commits.BeginBatch();
                        batch.Drafts.Add(model, new SaveBatch.Draft(model.Revision, prepared, () => payload));
                        RequireCommitted(_commits.Commit(batch));
                    }
                    catch { _loadFailed = true; throw; }
                    return;
                }
            }
            _models.Add(model);
        }
        public void LoadAll()
        {
            EnsureAlive();
            if (IsLoaded) { RequireCurrent(); return; }
            if (_loading || _stopping || _loadFailed) throw new InvalidOperationException("Save load already started or failed; create a new scope for recovery.");
            _owner = _session.Current;
            if (!_owner.IsReady) throw new InvalidOperationException("Player identity must be ready before loading saves.");
            _loading = true;
            try
            {
                var importGuest = _settings.importUnscopedGuestSaves && !_owner.IsAuthenticated &&
                    !_owner.Scope.OwnerId.StartsWith("account:", StringComparison.Ordinal);
                var legacyCodec = importGuest ? new IntegritySerializer(_serializer, _settings.integritySalt, true, true) : null;
                _journal = new FormatImport(_store, _owner.Scope, _legacy, legacyCodec, _serializer, _settings.integritySalt).Open(_models);
                if (_journal.RecoveryRequired) throw new InvalidOperationException("A snapshot slot is damaged; reconcile before opening gameplay writes.");
                var snapshot = _journal.Committed;
                var prepared = new Dictionary<ISnapshotSaveable, object>();
                var missing = false;
                foreach (var model in _models)
                {
                    var entry = snapshot.entries.Find(e => e.saveKey == model.SaveKey);
                    if (entry != null && entry.moduleId != model.ModuleId) throw new InvalidOperationException("SaveKey changed module ownership.");
                    if (entry == null)
                    {
                        entry = new SnapshotEntry { moduleId = model.ModuleId, saveKey = model.SaveKey, schemaVersion = model.SchemaVersion,
                            resetPolicy = model.ResetPolicy, syncEligible = model.SyncEligible, payload = model.DefaultPayload(_serializer) };
                        snapshot.entries.Add(entry); missing = true;
                    }
                    else if (entry.schemaVersion < model.SchemaVersion)
                    {
                        entry.payload = model.UpgradePayload(entry.payload, entry.schemaVersion, _serializer);
                        entry.schemaVersion = model.SchemaVersion;
                        entry.syncEligible = model.SyncEligible; entry.resetPolicy = model.ResetPolicy;
                        missing = true;
                    }
                    ValidateModelPolicy(entry, model);
                    prepared.Add(model, model.PrepareInstall(entry.payload, entry.schemaVersion, _serializer));
                }
                if (missing) RequireCommitted(_journal.Commit(snapshot));
                foreach (var pair in prepared) pair.Key.Install(pair.Value);
                _commits = new SaveCommitCoordinator(_journal, _serializer, _models);
                IsLoaded = true;
                foreach (var pair in prepared) Publish(pair.Key);
                if (!_autoSaveStarted && _settings.autoSaveInterval > 0)
                { _autoSaveStarted = true; AutoSaveLoopAsync(_cts.Token).Forget(); }
                Log.Info("Save", $"Loaded {_models.Count} snapshot models");
            }
            catch { IsLoaded = false; _loadFailed = true; throw; }
            finally { _loading = false; }
        }
        public SaveBatch BeginBatch() { RequireCurrent(); return _commits.BeginBatch(); }

        /// <summary>
        /// Capture one local operation before an asynchronous provider call. The returned function
        /// prepares a fresh draft only at settlement, including during an orderly shutdown drain.
        /// A definite rejection is retryable. An ambiguous write can only replay its original bytes.
        /// </summary>
        public Func<OperationResult> DeferLocalCommit(Func<SaveBatch, bool> prepare)
        {
            RequireCurrent();
            if (prepare == null) throw new ArgumentNullException(nameof(prepare));
            var journal = _journal;
            var epoch = journal.CommittedEpoch;
            var owner = _owner;
            string submitted = null;
            var busy = false;
            return () =>
            {
                EnsureAlive();
                if (_drained || journal != _journal || !_session.IsCurrent(owner) || epoch != journal.CommittedEpoch)
                    return new OperationResult(OperationStatus.Cancelled, "owner_changed");
                if (busy || journal.BlocksWrites) return new OperationResult(OperationStatus.Unavailable);
                if (_stopping && RecoveryRequired) RecoverLocalForShutdown();
                if (RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery, receipt: submitted);
                if (submitted != null) return new OperationResult(OperationStatus.Completed, receipt: submitted);
                busy = true;
                try
                {
                    var batch = _commits.BeginBatch();
                    if (!prepare(batch)) return new OperationResult(OperationStatus.Rejected, "plan_rejected");
                    if (batch.Sync != null || batch.RemoteEntries != null || batch.RecoveryRecord != null || batch.RecoveryRecords.Count > 0)
                        throw new InvalidOperationException("Deferred commits only support local model edits.");
                    if (_drained || journal != _journal || !_session.IsCurrent(owner) || epoch != journal.CommittedEpoch)
                        return new OperationResult(OperationStatus.Cancelled, "owner_changed");
                    var result = CommitLocal(batch);
                    if (result.Status != SaveCommitStatus.NotCommitted) submitted = result.CommitId;
                    return result.ToOperationResult();
                }
                finally { busy = false; }
            };
        }

        public SaveCommitResult Commit(SaveBatch batch)
        {
            RequireCurrent();
            if (batch == null) throw new ArgumentNullException(nameof(batch));
            if (batch.RecoveryRecord != null || batch.RecoveryRecords.Count != 0 ||
                batch.Sync != null || batch.RemoteEntries != null)
                return _commits.Commit(batch); // Coordinators own their recovery and reconciliation.
            return CommitLocal(batch);
        }

        private SaveCommitResult CommitLocal(SaveBatch batch, bool all = false, bool reset = false)
        {
            var result = _commits.Commit(batch, all, reset);
            if (result.Status == SaveCommitStatus.Indeterminate)
            {
                _pendingLocal = result.CommitId;
                if (!_stopping) RetryLocalAsync(_journal, result.CommitId, _cts.Token).Forget();
            }
            return result;
        }

        private async UniTask RetryLocalAsync(SnapshotJournal journal, string id, CancellationToken ct)
        {
            for (var seconds = 1; ; seconds = Math.Min(30, seconds * 2))
            {
                if (await UniTask.Delay(TimeSpan.FromSeconds(seconds), ignoreTimeScale: true,
                    cancellationToken: ct).SuppressCancellationThrow()) return;
                if (!CanRetryLocal(journal, id)) return;
                SaveCommitResult result;
                try { result = RecoverPending(); }
                catch (Exception ex)
                {
                    Log.Exception(ex);
                    return; // An installation failure needs reload, never a new transaction.
                }
                if (result.Status == SaveCommitStatus.Committed) return;
            }
        }

        private bool CanRetryLocal(SnapshotJournal journal, string id)
            => !_stopping && !_disposed && !_loadFailed && IsLoaded && journal == _journal &&
               id != null && journal.PendingCommitId == id && _session.IsCurrent(_owner);

        public SaveCommitResult RecoverPending()
        {
            RequireCurrent(allowRecovery: true);
            return RecoverCandidate();
        }
        private SaveCommitResult RecoverCandidate()
        {
            var result = _commits.Recover();
            if (result.Status == SaveCommitStatus.Committed)
            {
                if (_pendingLocal == result.CommitId) _pendingLocal = null;
                _bus.Publish(new LocalSaveRecoveredEvent(result.CommitId));
            }
            return result;
        }
        public void SaveDirty()
        {
            RequireCurrent();
            foreach (var model in _models)
            {
                if (!model.IsDirty && _journal.ContainsEntry(model.SaveKey)) continue;
                RequireCommitted(CommitLocal(null));
                break;
            }
        }
        public void SaveAll() { RequireCurrent(); RequireCommitted(CommitLocal(null, all: true)); }
        public SaveCommitResult ResetProgress(SaveScope scope, long epoch)
        {
            RequireCurrent();
            if (scope != _owner.Scope || epoch != _journal.CommittedEpoch) throw new InvalidOperationException("Stale or foreign reset request.");
            return CommitLocal(null, reset: true);
        }
        [Obsolete("Use ResetProgress with captured scope/epoch. Protected and paid records are preserved.")]
        public void DeleteAll() { RequireCurrent(); RequireCommitted(ResetProgress(_owner.Scope, _journal.CommittedEpoch)); }
        // Narrow friend-assembly SPI for the account coordinator; never exposed on ISaveService.
        internal SaveCommitResult CommitRecoveryRecord(SaveScope scope, ProtectedSaveRecord record)
        {
            EnsureAlive();
            if (!IsLoaded || _stopping || RecoveryRequired || _owner.Scope != scope || _session.Current.Scope != scope)
                throw new InvalidOperationException("Recovery record belongs to an unavailable scope.");
            var batch = _commits.BeginBatch(); batch.RecoveryRecord = record;
            return _commits.Commit(batch);
        }
        internal void StageMigratedScope(SaveScope target, IEnumerable<SnapshotEntry> entries, long epoch,
            SnapshotSyncMetadata metadata, ProtectedSaveRecord receipt)
        {
            EnsureAlive();
            // Upgrade the target's schema and ownership/sync policy before considering any remote payload.
            PrepareAccountScope(target);
            var journal = _stagedJournal;
            var existing = journal.Committed.recovery.Find(r => r.kind == receipt.kind && r.id == receipt.id);
            if (existing != null)
            {
                if (existing.payload != receipt.payload) throw new InvalidOperationException("Migration receipt changed.");
                return; // Already staged: do not replay over newer target progress.
            }
            if (journal.Committed.recovery.Exists(r => r.blocksReset || r.blocksWrites))
                throw new InvalidOperationException("Resolve target recovery records before migration application.");
            foreach (var entry in entries)
            {
                var model = _models.Find(m => m.SaveKey == entry.saveKey);
                if (model != null) model.PrepareInstall(entry.payload, entry.schemaVersion, _serializer);
            }
            var commits = new SaveCommitCoordinator(journal, _serializer, new List<ISnapshotSaveable>());
            var batch = commits.BeginBatch(); batch.ApplyRemoteEntries(entries, epoch);
            batch.SetSyncMetadata(metadata); batch.RecoveryRecord = receipt;
            RequireCommitted(commits.Commit(batch));
        }
        /// <summary>Validate and initialize the target without importing installation-wide legacy keys or changing live models.</summary>
        internal void PrepareAccountScope(SaveScope target)
        {
            EnsureAlive();
            if (_stagedJournal == null || _stagedScope != target)
            {
                _stagedJournal = new FormatImport(_store, target, _legacy, null, _serializer, _settings.integritySalt).Open(_models);
                _stagedScope = target;
            }
            var journal = _stagedJournal;
            if (journal.RecoveryRequired && journal.PendingCommitId != null) RequireCommitted(journal.RecoverPending());
            if (journal.RecoveryRequired) throw new InvalidOperationException("Target save requires recovery.");
            var candidate = journal.Committed; var changed = false;
            if (candidate.recovery.Exists(r => r.blocksWrites)) throw new InvalidOperationException("Target owner is frozen by a migration.");
            foreach (var model in _models)
            {
                var entry = candidate.entries.Find(e => e.saveKey == model.SaveKey);
                if (entry == null)
                {
                    entry = new SnapshotEntry { moduleId = model.ModuleId, saveKey = model.SaveKey, schemaVersion = model.SchemaVersion,
                        resetPolicy = model.ResetPolicy, syncEligible = model.SyncEligible, payload = model.DefaultPayload(_serializer) };
                    candidate.entries.Add(entry); changed = true;
                }
                if (entry.moduleId != model.ModuleId) throw new InvalidOperationException("Target save module mismatch.");
                if (entry.schemaVersion < model.SchemaVersion)
                { entry.payload = model.UpgradePayload(entry.payload, entry.schemaVersion, _serializer); entry.schemaVersion = model.SchemaVersion; entry.syncEligible = model.SyncEligible; entry.resetPolicy = model.ResetPolicy; changed = true; }
                ValidateModelPolicy(entry, model);
                model.PrepareInstall(entry.payload, entry.schemaVersion, _serializer);
            }
            if (changed) RequireCommitted(journal.Commit(candidate));
        }
        internal SaveCommitResult RecoverCoordination(SaveScope source)
        {
            EnsureAlive();
            if (_loadFailed || _stopping || !IsLoaded || _owner.Scope != source || _session.Current.Scope != source ||
                (_session.Current.State != PlayerSessionState.Ready && _session.Current.State != PlayerSessionState.Transitioning))
                throw new InvalidOperationException("Cannot recover this account transition.");
            return _commits.Recover();
        }
        internal void RebindCurrentSession()
        {
            EnsureAlive();
            if (RecoveryRequired || _stopping || !_session.Current.IsReady || _models.Exists(m => m.IsDirty))
                throw new InvalidOperationException("Drain the old scope before rebinding.");
            _stagedJournal = null;
            IsLoaded = false;
            LoadAll(); // Same model instances; install every DTO before publishing refreshed projections.
        }
        public void StopAccepting() { _stopping = true; _cts.Cancel(); }
        public UniTask DrainAsync()
        {
            RecoverLocalForShutdown();
            FlushForShutdown();
            _drained = true;
            return UniTask.CompletedTask;
        }
        private void RecoverLocalForShutdown()
        {
            if (_pendingLocal != null && _pendingLocal == PendingCommitId && _session.IsCurrent(_owner))
                RequireCommitted(RecoverCandidate());
        }
        private void FlushForShutdown()
        {
            if (IsLoaded && !RecoveryRequired && _models.Exists(m => m.IsDirty)) RequireCommitted(_commits.Commit(null));
            if (RecoveryRequired) throw new InvalidOperationException("Save shutdown requires persistence recovery.");
        }
        public void Dispose()
        {
            if (_disposed) return;
            try { StopAccepting(); FlushForShutdown(); }
            finally { _disposed = true; _cts.Dispose(); _pauseSubscription.Dispose(); _quitSubscription.Dispose(); }
        }
        private void RequireCurrent(bool allowRecovery = false)
        {
            EnsureAlive();
            if (!IsLoaded || _loading || _stopping || !_session.IsCurrent(_owner) || (!allowRecovery && (RecoveryRequired || (_journal?.BlocksWrites ?? false))))
                throw new InvalidOperationException("Save scope is not ready/current or requires recovery.");
        }
        private static void ValidateModelPolicy(SnapshotEntry entry, ISnapshotSaveable model)
        {
            if (entry.syncEligible != model.SyncEligible || entry.resetPolicy != model.ResetPolicy)
                throw new InvalidOperationException("Save model policy changed without a schema migration: " + model.SaveKey);
        }
        private static void Publish(ISnapshotSaveable model)
        {
            try { model.Publish(); } catch (Exception ex) { Log.Warning("Save", "Loaded model projection failed: " + ex.Message); }
        }
        private void EnsureAlive() { MainThreadGuard.Require(); if (_disposed) throw new ObjectDisposedException(nameof(SaveService)); }
        private void RequireModelMutation()
        {
            RequireCurrent();
            if (_commits.IsBusy) throw new InvalidOperationException("Model mutation during save commit is forbidden.");
        }
        private static void RequireCommitted(SaveCommitResult result)
        {
            if (result.Status != SaveCommitStatus.Committed) throw new InvalidOperationException("Save persistence is " + result.Status + "; commitId=" + result.CommitId);
        }
        private void TryAutoSave()
        {
            if (!IsLoaded || _stopping || RecoveryRequired || (_journal?.BlocksWrites ?? false)) return;
            try { SaveDirty(); } catch (Exception ex) { Log.Warning("Save", "Autosave deferred: " + ex.Message); }
        }
        private async UniTaskVoid AutoSaveLoopAsync(CancellationToken ct)
        {
            var interval = TimeSpan.FromSeconds(_settings.autoSaveInterval);
            while (!ct.IsCancellationRequested)
            {
                if (await UniTask.Delay(interval, ignoreTimeScale: true, cancellationToken: ct).SuppressCancellationThrow()) return;
                TryAutoSave();
            }
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SaveBootStep : IBootStep
    {
        private readonly ISaveService _save;
        [UnityEngine.Scripting.Preserve]
        public SaveBootStep(ISaveService save) { _save = save; }
        public int Order => BootOrder.Save;
        public string Description => "Loading progress";
        public float Weight => 0.5f;
        public bool Retryable => false;
        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); _save.LoadAll(); return UniTask.CompletedTask;
        }
    }
}
