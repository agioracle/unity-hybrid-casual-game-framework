using System;
using System.Collections.Generic;
using System.Linq;
using HCGF.Core;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using UnityEngine;

namespace HCGF.Cloud
{
    public enum AccountMigrationStatus { Unavailable, PendingRecovery, Conflict, AccountReady, GuestReady, Cancelled }
    public readonly struct AccountMigrationResult
    {
        public AccountMigrationStatus Status { get; }
        public string MigrationId { get; }
        public AccountMigrationResult(AccountMigrationStatus status, string migrationId = null) { Status = status; MigrationId = migrationId; }
    }
    [Serializable]
    internal sealed class AccountMigrationRecord
    {
        public int version = 1;
        public string migrationId;
        public string sourceOwner;
        public string sourceScope;
        public string sourceCommitId;
        public string contentId;
        public string targetOwner;
        public string targetScope;
        public string phase;
        public string resolution;
        public AccountMigrationReceipt receipt;
    }
    [Serializable]
    internal sealed class ActiveAccountRecord
    {
        public int version = 1;
        public string owner;
        public string migrationId;
    }

    /// <summary>Optional guest binding coordinator. Source stays frozen until a durable mutually exclusive terminal receipt.</summary>
    public sealed class AccountMigrationCoordinator
    {
        private const string Kind = "hcgf.account-migration";
        private const string RecordId = "binding";
        private readonly IAccountSaveService _save;
        private readonly IPlayerSessionController _session;
        private readonly IAccountMigrationTransport _transport;
        private readonly ActiveAccountBinding _binding;
        private readonly IPurchaseHistoryGuard[] _historyGuards;
        private PlayerSessionSnapshot _transition;
        private string _pendingTarget;
        private bool _busy;
        private bool _stopping;
        [UnityEngine.Scripting.Preserve]
        public AccountMigrationCoordinator(SaveService save, IPlayerSessionController session, ISaveSnapshotStore store,
            IAccountMigrationTransport transport, SaveSettings settings, ActiveAccountBinding binding = null)
            : this(save, session, store, transport, settings, binding, null) { }
        [UnityEngine.Scripting.Preserve]
        public AccountMigrationCoordinator(SaveService save, IPlayerSessionController session, ISaveSnapshotStore store,
            IAccountMigrationTransport transport, SaveSettings settings, ActiveAccountBinding binding, IEnumerable<IPurchaseHistoryGuard> historyGuards)
            : this((IAccountSaveService)save, session, store, transport, settings, binding, historyGuards) { }
        internal AccountMigrationCoordinator(IAccountSaveService save, IPlayerSessionController session, ISaveSnapshotStore store,
            IAccountMigrationTransport transport, SaveSettings settings, ActiveAccountBinding binding, IEnumerable<IPurchaseHistoryGuard> historyGuards)
        {
            _historyGuards = (historyGuards ?? Array.Empty<IPurchaseHistoryGuard>()).ToArray();
            _save = save ?? throw new ArgumentNullException(nameof(save)); _session = session ?? throw new ArgumentNullException(nameof(session));
            if (store == null) throw new ArgumentNullException(nameof(store));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            if (settings?.integritySalt == null) throw new ArgumentNullException(nameof(settings));
            _binding = binding ?? new ActiveAccountBinding(store, settings);
        }
        /// <summary>Call after local identity boot, before Save.LoadAll. The source freeze also prevents unsafe writes if Cloud is later removed.</summary>
        public void RestoreActiveSession() => _binding.Restore(_session, _save);
        public async UniTask<AccountMigrationResult> BeginAsync(CloudRequestContext source, CloudRequestContext target,
            CancellationToken cancellationToken = default)
        {
            if (_busy || _stopping || !_save.IsLoaded || _save.RecoveryRequired || !_session.IsCurrent(new PlayerSessionSnapshot(source.Scope, source.SessionGeneration, false, PlayerSessionState.Ready)) ||
                _session.Current.IsAuthenticated || !source.Scope.OwnerId.StartsWith("guest:", StringComparison.Ordinal) || source.Scope == target.Scope || source.Scope.GameId != target.Scope.GameId || source.Scope.PlatformId != target.Scope.PlatformId)
                return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            if (cancellationToken.IsCancellationRequested) return new AccountMigrationResult(AccountMigrationStatus.Cancelled);
            foreach (var guard in _historyGuards)
                if (!guard.HistoryReadiness.IsReady) return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            var old = ReadRecord();
            if (old != null && old.phase != "Aborted") return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, old.migrationId);
            try { _save.SaveDirty(); }
            catch (Exception) { return new AccountMigrationResult(_save.RecoveryRequired ?
                AccountMigrationStatus.PendingRecovery : AccountMigrationStatus.Unavailable); }
            var snapshot = _save.CommittedSnapshot;
            if (snapshot.recovery.Exists(r => r.blocksReset) || !string.IsNullOrEmpty(snapshot.sync.pendingOperationId))
                return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery);
            if (source.Epoch != snapshot.epoch || snapshot.scopeId != source.Scope.StorageId ||
                _session.Current.Generation != source.SessionGeneration ||
                !target.Scope.IsValid || !target.Scope.OwnerId.StartsWith("account:", StringComparison.Ordinal) || target.Scope.OwnerId.Length <= 8)
                return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            try
            {
                _save.PrepareAccountScope(target.Scope, true);
                _binding.Open(source.Scope);
            }
            catch (Exception) { return new AccountMigrationResult(AccountMigrationStatus.Unavailable); }
            var record = new AccountMigrationRecord { migrationId = Guid.NewGuid().ToString("N"), sourceOwner = source.Scope.OwnerId,
                sourceScope = source.Scope.StorageId, sourceCommitId = snapshot.commitId, contentId = snapshot.syncContentId,
                targetOwner = target.Scope.OwnerId, targetScope = target.Scope.StorageId, phase = "Prepared" };
            var prepared = Persist(record);
            if (prepared == SaveCommitStatus.NotCommitted) return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            if (prepared != SaveCommitStatus.Committed) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
            _transition = _session.BeginTransition();
            return await ContinueAsync(source, target, AccountMigrationAction.Import, false, cancellationToken);
        }
        /// <summary>Resume the same ID after timeout/restart. Query NotFound and local cancellation never unfreeze source writes.</summary>
        public async UniTask<AccountMigrationResult> ContinueAsync(CloudRequestContext sourceProof, CloudRequestContext target,
            AccountMigrationAction action = AccountMigrationAction.Query, bool keepRemote = false, CancellationToken cancellationToken = default)
        {
            if (_busy || _stopping || !_save.IsLoaded) return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            if (_session.Current.Scope != sourceProof.Scope || _save.CommittedSnapshot?.epoch != sourceProof.Epoch)
                return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            // A prior migration must never finish an unrelated login or logout transition.
            if (_session.Current.State == PlayerSessionState.Transitioning &&
                (_transition.Generation != _session.Current.Generation || _transition.Scope != sourceProof.Scope))
                return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            if (_save.RecoveryRequired)
            {
                if (_pendingTarget != null && _pendingTarget != target.Scope.StorageId)
                    throw new InvalidOperationException("Migration retry targets a different account.");
                try { if (_save.RecoverMigration(sourceProof.Scope).Status != SaveCommitStatus.Committed) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery); }
                catch (Exception) { return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery); }
                _pendingTarget = null;
            }
            var record = ReadRecord();
            if (record == null) return new AccountMigrationResult(AccountMigrationStatus.Unavailable);
            var source = new SaveScope(sourceProof.Scope.GameId, sourceProof.Scope.PlatformId, record.sourceOwner);
            if (sourceProof.Scope != source || target.Scope.StorageId != record.targetScope || target.Scope.OwnerId != record.targetOwner ||
                _session.Current.Scope != source || source.StorageId != record.sourceScope)
                throw new InvalidOperationException("Migration proofs do not belong to the captured source and target.");
            if (!Enum.IsDefined(typeof(AccountMigrationAction), action)) throw new ArgumentOutOfRangeException(nameof(action));
            if (record.phase == "Aborted" && _session.Current.IsReady)
                return new AccountMigrationResult(AccountMigrationStatus.GuestReady, record.migrationId);
            if (_session.Current.IsReady) _transition = _session.BeginTransition();
            else if (_session.Current.State != PlayerSessionState.Transitioning) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
            _binding.Open(source);
            _busy = true;
            try
            {
                if (record.phase == "Applied" || record.phase == "Aborted") return TryFinish(record, source, target.Scope);
                if (cancellationToken.IsCancellationRequested) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
                // Once Abort is durably requested, never submit Import under this ID again.
                if (action == AccountMigrationAction.Abort || record.phase == "AbortRequested")
                {
                    record.phase = "AbortRequested";
                    if (Persist(record) != SaveCommitStatus.Committed) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
                    action = AccountMigrationAction.Abort;
                }
                if (keepRemote && action == AccountMigrationAction.Import)
                {
                    if (record.phase != "Conflict") throw new InvalidOperationException("KeepRemote requires an observed conflict.");
                    record.resolution = "keep_remote";
                    if (Persist(record) != SaveCommitStatus.Committed) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
                }
                var snapshot = _save.CommittedSnapshot;
                if (snapshot.syncContentId != record.contentId) throw new InvalidOperationException("Frozen migration source content changed.");
                var request = new AccountMigrationRequest { migrationId = record.migrationId, contentId = record.contentId,
                    resolution = record.resolution, sourceToken = sourceProof.AccessToken,
                    content = new CloudContent { epoch = snapshot.epoch, entries = snapshot.entries.FindAll(e => e.syncEligible) } };
                AccountMigrationReceipt receipt;
                try { receipt = await _transport.SendAsync(target, action, request, cancellationToken); }
                catch (Exception) { return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId); }
                if (_stopping || _session.Current.Scope != _transition.Scope || _session.Current.Generation != _transition.Generation ||
                    _session.Current.State != PlayerSessionState.Transitioning)
                    return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
                if (receipt?.status == "NotFound" && receipt.migrationId == record.migrationId)
                    return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
                try { ValidateReceipt(record, receipt); }
                catch (InvalidOperationException) { return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId); }
                if (receipt.status == "Conflict") record.resolution = null;
                record.receipt = receipt; record.phase = receipt.status;
                if (Persist(record) != SaveCommitStatus.Committed) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
                return record.phase == "Conflict" ? new AccountMigrationResult(AccountMigrationStatus.Conflict, record.migrationId) : TryFinish(record, source, target.Scope);
            }
            finally { _busy = false; }
        }
        public void StopAccepting() => _stopping = true;
        public async UniTask DrainAsync() { while (_busy) await UniTask.Yield(); }
        private AccountMigrationResult TryFinish(AccountMigrationRecord record, SaveScope source, SaveScope target)
        {
            try { return Finish(record, source, target); }
            catch (Exception) { return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId); }
        }
        private AccountMigrationResult Finish(AccountMigrationRecord record, SaveScope source, SaveScope target)
        {
            ValidateReceipt(record, record.receipt);
            if (record.phase == "Aborted")
            {
                _session.CompleteTransition(_transition, source, false); _save.RebindCurrentSession();
                return new AccountMigrationResult(AccountMigrationStatus.GuestReady, record.migrationId);
            }
            if (record.phase != "Applied") throw new InvalidOperationException("Only a persisted terminal migration receipt may finish the transition.");
            var remote = record.receipt.remote;
            _save.StageMigratedScope(target, remote.content.entries, remote.content.epoch, new SnapshotSyncMetadata {
                remoteVersion = remote.version.ToString(CultureInfo.InvariantCulture), baseContentId = remote.contentId, acknowledgedContentId = remote.contentId },
                new ProtectedSaveRecord { kind = Kind, id = record.migrationId, payload = JsonUtility.ToJson(record.receipt) });
            var saved = _binding.CommitOwner(target, record.migrationId);
            if (saved.Status != SaveCommitStatus.Committed) return new AccountMigrationResult(AccountMigrationStatus.PendingRecovery, record.migrationId);
            _session.CompleteTransition(_transition, target, true); _save.RebindCurrentSession();
            return new AccountMigrationResult(AccountMigrationStatus.AccountReady, record.migrationId);
        }
        private SaveCommitStatus Persist(AccountMigrationRecord record)
        {
            var scope = _session.Current.Scope;
            var status = _save.CommitMigration(scope, new ProtectedSaveRecord { kind = Kind, id = RecordId,
                payload = JsonUtility.ToJson(record), blocksReset = record.phase != "Aborted", blocksWrites = record.phase != "Aborted" }).Status;
            _pendingTarget = status == SaveCommitStatus.Indeterminate ? record.targetScope : null;
            return status;
        }
        private AccountMigrationRecord ReadRecord()
        {
            var saved = _save.CommittedSnapshot?.recovery.Find(r => r.kind == Kind && r.id == RecordId);
            if (saved == null) return null;
            var record = JsonUtility.FromJson<AccountMigrationRecord>(saved.payload);
            if (record == null || record.version != 1 || !Guid.TryParseExact(record.migrationId, "N", out _) ||
                record.sourceScope != _save.CommittedSnapshot.scopeId || string.IsNullOrWhiteSpace(record.contentId))
                throw new InvalidOperationException("Invalid migration recovery record.");
            return record;
        }
        private static void ValidateReceipt(AccountMigrationRecord record, AccountMigrationReceipt receipt)
        {
            if (receipt == null || receipt.migrationId != record.migrationId || receipt.sourceScope != record.sourceScope ||
                receipt.targetScope != record.targetScope || receipt.contentId != record.contentId ||
                (receipt.status != "Applied" && receipt.status != "Aborted" && receipt.status != "Conflict"))
                throw new InvalidOperationException("Migration receipt identity or terminal state mismatch.");
            if (receipt.status != "Aborted" && (receipt.remote == null || receipt.remote.scopeId != record.targetScope ||
                !receipt.remote.exists || receipt.remote.version < 1 || receipt.remote.contentId != HttpCloudSaveTransport.Hash(receipt.remote.content)))
                throw new InvalidOperationException("Migration target receipt is malformed.");
            if (receipt.status == "Applied" && record.resolution != "keep_remote" && receipt.remote.contentId != record.contentId)
                throw new InvalidOperationException("Import did not apply the frozen guest content.");
        }
    }
}
