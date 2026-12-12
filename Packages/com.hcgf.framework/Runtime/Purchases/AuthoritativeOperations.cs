using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using UnityEngine;

namespace HCGF.Purchases
{
    [Serializable]
    public sealed class AuthoritativeRequest
    {
        public string operationId;
        public string ownerScope;
        public long baseRevision;
        public string action;
        public string payload;
    }
    [Serializable]
    public sealed class AuthoritativeReceipt
    {
        public string status;
        public string operationId;
        public string ownerScope;
        public long revision;
        public string snapshot;
    }
    /// <summary>Bind credentials to the captured owner. Execute must atomically commit cost and business effect, and remember exact requests/results.</summary>
    public interface IAuthoritativeTransport
    {
        UniTask<AuthoritativeReceipt> ExecuteAsync(PlayerSessionSnapshot owner, AuthoritativeRequest request, CancellationToken cancellationToken);
        UniTask<AuthoritativeReceipt> ReadAsync(PlayerSessionSnapshot owner, CancellationToken cancellationToken);
    }
    [Serializable]
    internal sealed class AuthoritativeOperationRecord
    {
        public int version = 1;
        public AuthoritativeRequest request;
        public AuthoritativeReceipt receipt;
    }
    // One watermark for purchase grants, business effects and entitlement reconciliation: no path can roll back another.
    internal static class AuthorityMirror
    {
        private const string Kind = "hcgf.purchase.authority";
        internal static long Revision(ISaveService save)
        {
            var record = save.CommittedSnapshot.recovery.Find(r => r.kind == Kind && r.id == "revision");
            return record == null ? 0 : JsonUtility.FromJson<AuthorityWatermark>(record.payload).revision;
        }
        internal static bool Prepare(ISaveService save, SaveBatch batch, PurchaseAuthorityReceipt receipt, IPurchaseFulfillmentPlanner planner)
        {
            if (receipt.revision <= Revision(save)) return true;
            if (!planner.PrepareAuthoritativeMirror(batch, receipt)) return false;
            batch.RecoveryRecords.Add(new ProtectedSaveRecord { kind = Kind, id = "revision", payload = JsonUtility.ToJson(new AuthorityWatermark { revision = receipt.revision }) });
            return true;
        }
    }
    /// <summary>Optional server-authoritative business actions. No local paid-balance debit or optimistic reward is performed.</summary>
    public sealed class AuthoritativeOperations
    {
        private const string Kind = "hcgf.authority.operation";
        private readonly ISaveService _save;
        private readonly OwnedSaveWriter _writer;
        private readonly IPlayerSession _session;
        private readonly IAuthoritativeTransport _transport;
        private readonly IPurchaseFulfillmentPlanner _planner;
        private bool _busy, _stopping;
        private UniTask<OperationResult> _owned;
        [UnityEngine.Scripting.Preserve]
        public AuthoritativeOperations(ISaveService save, IPlayerSession session, IAuthoritativeTransport transport, IPurchaseFulfillmentPlanner planner)
        { _save = save ?? throw new ArgumentNullException(nameof(save)); _session = session ?? throw new ArgumentNullException(nameof(session));
            _writer = new OwnedSaveWriter(save, session);
            _transport = transport ?? throw new ArgumentNullException(nameof(transport)); _planner = planner ?? throw new ArgumentNullException(nameof(planner)); }
        public UniTask<OperationResult> ExecuteAsync(string action, string payload = "", CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (!Ready()) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            if (string.IsNullOrWhiteSpace(action) || action.Length > 128 || payload == null || payload.Length > 65536)
                return UniTask.FromResult(new OperationResult(OperationStatus.Rejected, "invalid_authoritative_action"));
            var pending = _save.CommittedSnapshot.recovery.Find(r => r.kind == Kind && r.blocksReset);
            if (pending != null) return UniTask.FromResult(Pending(pending.id));
            var request = new AuthoritativeRequest { operationId = Guid.NewGuid().ToString("N"), ownerScope = _session.Current.Scope.StorageId,
                baseRevision = AuthorityMirror.Revision(_save), action = action, payload = payload };
            var record = new AuthoritativeOperationRecord { request = request };
            var batch = _save.BeginBatch(); Put(batch, record); var committed = _writer.Commit(batch);
            if (committed.Status == SaveCommitStatus.Indeterminate) return UniTask.FromResult(Pending(request.operationId));
            if (committed.Status != SaveCommitStatus.Committed) return UniTask.FromResult(committed.ToOperationResult());
            return Start(record, false, cancellationToken);
        }
        /// <summary>Read the durable result under the current owner. An unknown ID is not proof that a remote request was cancelled.</summary>
        public OperationResult GetResult(string operationId)
        {
            if (string.IsNullOrWhiteSpace(operationId) || !_save.IsLoaded || !_session.Current.IsReady || _save.CommittedSnapshot.scopeId != _session.Current.Scope.StorageId)
                return new OperationResult(OperationStatus.Unavailable);
            var saved = _save.CommittedSnapshot.recovery.Find(r => r.kind == Kind && r.id == operationId);
            if (saved == null) return new OperationResult(OperationStatus.Unavailable, "operation_not_found", operationId);
            var record = JsonUtility.FromJson<AuthoritativeOperationRecord>(saved.payload);
            if (record?.version != 1 || record.request?.ownerScope != _session.Current.Scope.StorageId)
                throw new InvalidOperationException("Invalid authoritative operation journal.");
            return record.receipt == null ? Pending(operationId) : new OperationResult(record.receipt.status == "Applied" ? OperationStatus.Completed : OperationStatus.Rejected, record.receipt.status, operationId);
        }
        public UniTask<OperationResult> RecoverAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            var owner = _session.Current;
            if (!_busy && !_stopping && owner.IsAuthenticated && _writer.RetryPending() is SaveCommitResult retry &&
                retry.Status != SaveCommitStatus.Committed) return UniTask.FromResult(Pending(null));
            if (!_session.IsCurrent(owner)) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            if (!Ready()) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            var pending = _save.CommittedSnapshot.recovery.Find(r => r.kind == Kind && r.blocksReset);
            if (pending == null) return UniTask.FromResult(new OperationResult(OperationStatus.Completed));
            var record = JsonUtility.FromJson<AuthoritativeOperationRecord>(pending.payload);
            if (record?.version != 1 || record.request == null || record.request.operationId != pending.id || record.request.ownerScope != _session.Current.Scope.StorageId)
                throw new InvalidOperationException("Invalid authoritative operation journal; preserve for recovery.");
            return Start(record, false, cancellationToken);
        }
        /// <summary>Read-only remote reconciliation, including refunds/revocations. A complete newer mirror replaces previous entitlements.</summary>
        public UniTask<OperationResult> RefreshAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (!Ready()) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            return Start(null, true, cancellationToken);
        }
        private UniTask<OperationResult> Start(AuthoritativeOperationRecord record, bool readOnly, CancellationToken ct)
        { _busy = true; _owned = RunAsync(_session.Current, record, readOnly).Preserve(); return WaitAsync(record?.request.operationId, ct); }
        private async UniTask<OperationResult> WaitAsync(string id, CancellationToken ct)
        { try { return await _owned.AttachExternalCancellation(ct); } catch (OperationCanceledException) { return Pending(id); } }
        private async UniTask<OperationResult> RunAsync(PlayerSessionSnapshot owner, AuthoritativeOperationRecord record, bool readOnly)
        {
            var id = record?.request.operationId;
            try
            {
                var receipt = Clone(readOnly ? await _transport.ReadAsync(owner, CancellationToken.None) :
                    await _transport.ExecuteAsync(owner, Clone(record.request), CancellationToken.None));
                if (_stopping || !_session.IsCurrent(owner) || _save.RecoveryRequired) return Pending(id);
                if (receipt == null || receipt.ownerScope != owner.Scope.StorageId || receipt.revision < 0 || receipt.snapshot == null ||
                    (!readOnly && (receipt.operationId != id || (receipt.status == "Applied" && receipt.revision <= record.request.baseRevision) || (receipt.status != "Applied" && receipt.status != "Rejected" && receipt.status != "Conflict")))) return Pending(id);
                var batch = _save.BeginBatch();
                var mirror = new PurchaseAuthorityReceipt { ownerScope = receipt.ownerScope, revision = receipt.revision, snapshot = receipt.snapshot, receiptId = id };
                if (!AuthorityMirror.Prepare(_save, batch, mirror, _planner)) return Pending(id);
                if (!readOnly) { record.receipt = receipt; Put(batch, record); }
                var committed = _writer.Commit(batch);
                if (committed.Status != SaveCommitStatus.Committed) return Pending(id);
                return new OperationResult(readOnly || receipt.status == "Applied" ? OperationStatus.Completed : OperationStatus.Rejected,
                    readOnly ? null : receipt.status, id);
            }
            catch (Exception) { return Pending(id); }
            finally { _busy = false; }
        }
        private bool Ready() => !_stopping && !_busy && _session.Current.IsReady && _session.Current.IsAuthenticated && _save.IsLoaded && !_save.RecoveryRequired &&
            _save.CommittedSnapshot.scopeId == _session.Current.Scope.StorageId && !_save.CommittedSnapshot.recovery.Exists(r => r.blocksWrites);
        private static void Put(SaveBatch batch, AuthoritativeOperationRecord record) => batch.RecoveryRecords.Add(new ProtectedSaveRecord
            { kind = Kind, id = record.request.operationId, payload = JsonUtility.ToJson(record), blocksReset = record.receipt == null });
        private static OperationResult Pending(string id) => new OperationResult(OperationStatus.PendingRecovery, "recover_authoritative_operation", id);
        private static T Clone<T>(T value) where T : class => value == null ? null : JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
        public void StopAccepting() => _stopping = true;
        public async UniTask DrainAsync()
        {
            if (!_busy) return;
            var result = await _owned;
            if (result.Status == OperationStatus.PendingRecovery) Log.Warning("Purchases", "Shutdown retained a durable pending operation for the original owner.");
        }
    }
}
