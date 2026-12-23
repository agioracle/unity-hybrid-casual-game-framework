using System;
using System.Collections.Generic;
using System.Linq;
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
    internal sealed class PurchaseRecord
    {
        public int version = 1;
        public string state;
        public int reservationBytes;
        public PurchaseIntent intent;
        public PurchaseObservation observation;
        public VerifiedPurchase verified;
        public PurchaseAuthorityReceipt authority;
    }
    [Serializable]
    internal sealed class OwnerBinding { public string transactionKey; public string ownerScope; }
    [Serializable]
    internal sealed class AuthorityWatermark { public long revision; }

    /// <summary>Single-owner purchase processor. Durable dispatch intent precedes the channel; reward and dedup share one save batch.</summary>
    public sealed class PurchaseService : IPurchaseService, IPurchaseReadiness
    {
        private const int DefaultReservationBytes = 64 * 1024;
        private readonly OwnedSaveWriter _writer;
        private const string IntentKind = "hcgf.purchase.intent";
        private const string TransactionKind = "hcgf.purchase.transaction";
        private readonly ISaveService _save;
        private readonly IPlayerSession _session;
        private readonly ISaveSnapshotStore _store;
        private readonly IPurchaseCatalog _catalog;
        private readonly IPurchaseChannel _channel;
        private readonly IPurchaseVerifier _verifier;
        private readonly IPurchaseFulfillmentPlanner _planner;
        private readonly IPurchaseAuthority _authority;
        private readonly string _integrityKey;
        private readonly IPurchaseHistoryGuard[] _historyGuards;
        private readonly Dictionary<string, SnapshotJournal> _reservations = new Dictionary<string, SnapshotJournal>();
        private bool _busy;
        // Channel, catalog and budget probes can synchronously call back before an intent exists.
        private bool _checking;
        private bool _stopping;
        private UniTask<OperationResult> _owned;
        private PlayerSessionSnapshot _ownedOwner;
        private string _ownedAttempt;
        public bool AcceptNewPurchases { get; set; } = true;
        [UnityEngine.Scripting.Preserve]
        public PurchaseService(ISaveService save, IPlayerSession session, ISaveSnapshotStore store, IPurchaseCatalog catalog,
            IPurchaseChannel channel, IPurchaseVerifier verifier, IPurchaseFulfillmentPlanner planner, SaveSettings settings, IPurchaseAuthority authority = null)
            : this(save, session, store, catalog, channel, verifier, planner, settings, authority, null) { }
        [UnityEngine.Scripting.Preserve]
        internal PurchaseService(ISaveService save, IPlayerSession session, ISaveSnapshotStore store, IPurchaseCatalog catalog,
            IPurchaseChannel channel, IPurchaseVerifier verifier, IPurchaseFulfillmentPlanner planner, SaveSettings settings, IPurchaseAuthority authority, IEnumerable<IPurchaseHistoryGuard> historyGuards)
        {
            _historyGuards = (historyGuards ?? Array.Empty<IPurchaseHistoryGuard>()).ToArray();
            _save = save ?? throw new ArgumentNullException(nameof(save)); _session = session ?? throw new ArgumentNullException(nameof(session));
            _writer = new OwnedSaveWriter(save, session);
            _store = store ?? throw new ArgumentNullException(nameof(store)); _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _channel = channel ?? throw new ArgumentNullException(nameof(channel)); _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
            _planner = planner ?? throw new ArgumentNullException(nameof(planner)); _authority = authority;
            _integrityKey = settings?.integritySalt ?? throw new ArgumentNullException(nameof(settings));
        }
        public UniTask<OperationResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (_busy || _checking) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            _checking = true;
            try { return StartPurchase(productId, cancellationToken); }
            finally { _checking = false; }
        }
        private UniTask<OperationResult> StartPurchase(string productId, CancellationToken cancellationToken)
        {
            var owner = _session.Current;
            var initial = _save.IsLoaded ? _save.CommittedSnapshot : null;
            if (initial == null || !CheckRecovery().IsReady || !AcceptNewPurchases || !_session.IsCurrent(owner))
                return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            var unresolved = initial.recovery.Find(r => r.kind == IntentKind && r.blocksReset);
            if (unresolved != null) return UniTask.FromResult(Pending(unresolved.id, "recover_existing_purchase"));
            var product = _catalog.FindCurrent(productId);
            if (product == null || product.ProductId != productId) return UniTask.FromResult(new OperationResult(OperationStatus.Rejected, "unknown_product"));
            if (!_planner.CanFulfill(product) || (product.Mode == PurchaseFulfillmentMode.Authoritative && _authority == null))
                return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "authority_required"));
            var intent = new PurchaseIntent { attemptId = Guid.NewGuid().ToString("N"), ownerScope = owner.Scope.StorageId,
                gameId = owner.Scope.GameId, platformId = owner.Scope.PlatformId, storeId = _channel.StoreId, environment = _channel.Environment,
                productId = product.ProductId, storeSku = product.StoreSku, catalogVersion = product.CatalogVersion };
            var budget = (_catalog as IPurchaseStorageBudget)?.GetReservationBytes(product) ?? DefaultReservationBytes;
            if (budget <= 0) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "invalid_purchase_budget"));
            // Catalog and planner callbacks can change the session or stop new sales.
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (!CheckRecovery().IsReady || !MatchesChannel(intent, owner.Scope) || !AcceptNewPurchases ||
                !_session.IsCurrent(owner) || _save.RecoveryRequired || _save.CommittedSnapshot?.epoch != initial.epoch)
                return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            var record = new PurchaseRecord { state = "Dispatching", intent = intent, reservationBytes = budget };
            var batch = _save.BeginBatch(); PutIntent(batch, record);
            var commit = _writer.Commit(batch);
            if (commit.CapacityExceeded) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchase_capacity"));
            if (commit.Status != SaveCommitStatus.Committed) return UniTask.FromResult(commit.ToOperationResult());
            _busy = true; _ownedOwner = owner; _ownedAttempt = intent.attemptId;
            var completion = new UniTaskCompletionSource<OperationResult>(); _owned = completion.Task.Preserve();
            CompleteOwnedAsync(completion, DispatchOwnedAsync(owner, record)).Forget();
            return WaitOwnedAsync(intent.attemptId, cancellationToken);
        }
        public UniTask<OperationResult> RecoverAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (_busy) return _session.IsCurrent(_ownedOwner) ? WaitOwnedAsync(_ownedAttempt, cancellationToken)
                : UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "owner_changed"));
            if (_checking) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            _checking = true;
            try { return StartRecovery(cancellationToken); }
            finally { _checking = false; }
        }
        private UniTask<OperationResult> StartRecovery(CancellationToken cancellationToken)
        {
            var owner = _session.Current;
            if (!_stopping && owner.IsAuthenticated && _writer.RetryPending() is SaveCommitResult retry &&
                retry.Status != SaveCommitStatus.Committed)
                return UniTask.FromResult(Pending(retry.CommitId, "save_recovery_required"));
            if (!_session.IsCurrent(owner)) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "owner_changed"));
            if (!CheckRecovery().IsReady || !_session.IsCurrent(owner))
                return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            _busy = true; _ownedOwner = owner; _ownedAttempt = null;
            var completion = new UniTaskCompletionSource<OperationResult>(); _owned = completion.Task.Preserve();
            CompleteOwnedAsync(completion, RecoverOwnedAsync(_ownedOwner)).Forget();
            return WaitOwnedAsync(null, cancellationToken);
        }
        private static async UniTask CompleteOwnedAsync(UniTaskCompletionSource<OperationResult> completion, UniTask<OperationResult> operation)
        {
            try { completion.TrySetResult(await operation); }
            catch (Exception error) { completion.TrySetException(error); }
        }
        private async UniTask<OperationResult> WaitOwnedAsync(string id, CancellationToken cancellationToken)
        {
            try { return await _owned.AttachExternalCancellation(cancellationToken); }
            catch (OperationCanceledException) { return Pending(id, "ui_wait_cancelled"); }
        }
        private async UniTask<OperationResult> DispatchOwnedAsync(PlayerSessionSnapshot owner, PurchaseRecord record)
        {
            try
            {
                if (!MatchesChannel(record.intent, owner.Scope) || !Current(owner) || !AcceptNewPurchases)
                    return Pending(record.intent.attemptId);
                var response = await _channel.DispatchAsync(Clone(record.intent), CancellationToken.None);
                return await ProcessDispatchResultAsync(owner, record, response);
            }
            catch (Exception) { return Pending(record.intent.attemptId); }
            finally { _busy = false; }
        }
        private async UniTask<OperationResult> ProcessDispatchResultAsync(PlayerSessionSnapshot owner, PurchaseRecord record, PurchaseDispatchResult response,
            Dictionary<string, OperationResult> confirmations = null)
        {
                if (!Current(owner)) return Pending(record.intent.attemptId, "owner_changed");
                if (!MatchesChannel(record.intent, owner.Scope)) return Pending(record.intent.attemptId, "ownership_unresolved");
                if (!Current(owner)) return Pending(record.intent.attemptId, "owner_changed");
                if (response.Status == PurchaseDispatchStatus.Cancelled || response.Status == PurchaseDispatchStatus.Rejected)
                {
                    record.state = "Rejected"; var batch = _save.BeginBatch(); PutIntent(batch, record);
                    var stored = _writer.Commit(batch);
                    // Until the rejection is durable the original attempt is still outstanding.
                    if (stored.Status == SaveCommitStatus.NotCommitted)
                        return Pending(record.intent.attemptId, "rejection_not_persisted");
                    return stored.Status == SaveCommitStatus.Committed
                        ? new OperationResult(OperationStatus.Rejected, "store_rejected", record.intent.attemptId)
                        : stored.ToOperationResult();
                }
                if (response.Status != PurchaseDispatchStatus.Observed || response.Observation == null) return Pending(record.intent.attemptId);
                if (response.Observation.attemptId != record.intent.attemptId) return Pending(record.intent.attemptId, "ownership_unresolved");
                return await ProcessAsync(owner, Clone(response.Observation), record, confirmations);
        }
        private async UniTask<OperationResult> RecoverOwnedAsync(PlayerSessionSnapshot owner)
        {
            try
            {
                // A transaction may appear both in the ledger and in a stale pending list.
                // Remember failures too. Only the next recovery pass should retry confirmation.
                var confirmations = new Dictionary<string, OperationResult>(StringComparer.Ordinal);
                OperationResult? unresolved = null;
                OperationResult? rejected = null;
                // One order with incomplete proof must not starve unrelated purchases.
                // A failed write, changed owner or inconsistent ledger fences the whole pass.
                bool CanContinue(OperationResult result)
                {
                    if (result.Succeeded) return true;
                    if (!Current(owner)) return false;
                    if (result.Status == OperationStatus.Rejected && result.Reason == "store_rejected")
                    {
                        rejected ??= result;
                        return true;
                    }
                    if (result.Status != OperationStatus.PendingRecovery) return false;
                    if (result.Reason != "ownership_unresolved" &&
                        result.Reason != "unknown_historical_product" && result.Reason != "fulfillment_unavailable" &&
                        result.Reason != "purchase_pending" && result.Reason != "verification_unavailable" &&
                        result.Reason != "confirmation_unavailable" && result.Reason != "query_unavailable")
                        return false;
                    unresolved ??= result;
                    return true;
                }
                // Local fulfilled records remain actionable even when the store no longer lists a confirmed transaction.
                foreach (var saved in _save.CommittedSnapshot.recovery)
                {
                    if (!Current(owner)) return Pending(null, "owner_changed");
                    if (saved.kind == TransactionKind)
                    {
                        var record = Read(saved);
                        if (record.state == "Fulfilled")
                        {
                            var result = await ConfirmAsync(owner, record, saved.id, confirmations);
                            if (!CanContinue(result)) return result;
                        }
                    }
                    else if (saved.kind == IntentKind)
                    {
                        var record = Read(saved);
                        if (record.state != "Dispatching" && record.state != "Observed") continue;
                        if (!MatchesChannel(record.intent, owner.Scope))
                        {
                            unresolved ??= Pending(saved.id, "ownership_unresolved");
                            continue;
                        }
                        if (record.state == "Dispatching")
                        {
                            PurchaseDispatchResult response;
                            try { response = await _channel.QueryAttemptAsync(Clone(record.intent), CancellationToken.None); }
                            catch (Exception)
                            {
                                if (!Current(owner)) return Pending(record.intent.attemptId, "owner_changed");
                                unresolved ??= Pending(record.intent.attemptId, "query_unavailable");
                                continue;
                            }
                            var result = await ProcessDispatchResultAsync(owner, record, response, confirmations);
                            if (!CanContinue(result)) return result;
                        }
                        else if (record.state == "Observed" && record.observation != null)
                        {
                            var result = await ProcessAsync(owner, record.observation, record, confirmations);
                            if (!CanContinue(result)) return result;
                        }
                    }
                }
                if (!Current(owner)) return Pending(null, "owner_changed");
                var pending = await _channel.QueryPendingAsync(owner.Scope, CancellationToken.None);
                if (!Current(owner) || pending == null) return Pending(null);
                foreach (var observation in pending)
                {
                    if (!Current(owner)) return Pending(null, "owner_changed");
                    var saved = _save.CommittedSnapshot.recovery.Find(r => r.kind == IntentKind && r.id == observation?.attemptId);
                    var result = await ProcessAsync(owner, Clone(observation), saved == null ? null : Read(saved), confirmations);
                    if (!CanContinue(result)) return result;
                }
                if (unresolved.HasValue) return unresolved.Value;
                return _save.CommittedSnapshot.recovery.Exists(r => r.kind == IntentKind && r.blocksReset)
                    ? Pending(null, "dispatch_unresolved") : rejected ?? new OperationResult(OperationStatus.Completed);
            }
            catch (Exception) { return Pending(null); }
            finally { _busy = false; }
        }
        private async UniTask<OperationResult> ProcessAsync(PlayerSessionSnapshot owner, PurchaseObservation observation, PurchaseRecord record,
            Dictionary<string, OperationResult> confirmations)
        {
            if (observation == null || string.IsNullOrWhiteSpace(observation.transactionId) || string.IsNullOrWhiteSpace(observation.attemptId))
                return Pending(record?.intent?.attemptId, "ownership_unresolved");
            if (record?.verified != null && (record.state == "Fulfilled" || record.state == "Confirmed"))
            {
                if (record.verified.transactionId != observation.transactionId || record.intent.attemptId != observation.attemptId)
                    return Pending(observation.attemptId, "transaction_mapping_changed");
                var transactionKey = TransactionKey(record.verified);
                var proof = _save.CommittedSnapshot.recovery.Find(r => r.kind == TransactionKind && r.id == transactionKey);
                if (proof == null) return Pending(observation.attemptId, "transaction_missing");
                var ledger = Read(proof);
                if (ledger.verified?.transactionId != observation.transactionId || ledger.intent.attemptId != observation.attemptId)
                    return Pending(observation.attemptId, "transaction_mapping_changed");
                return await ConfirmAsync(owner, ledger, transactionKey, confirmations);
            }
            if (record != null)
            {
                if (!MatchesChannel(record.intent, owner.Scope) || record.intent.attemptId != observation.attemptId)
                    return Pending(observation.attemptId, "ownership_unresolved");
                if (!Current(owner)) return Pending(observation.attemptId, "owner_changed");
                if (record.state == "Observed" && record.observation?.transactionId != observation.transactionId)
                    return Pending(observation.attemptId, "transaction_mapping_changed");
                // Replays must not replace durable evidence with an unverified pending-list item.
                if (record.state != "Observed")
                {
                    record.state = "Observed"; record.observation = observation;
                    var observed = _save.BeginBatch(); PutIntent(observed, record);
                    if (_writer.Commit(observed).Status != SaveCommitStatus.Committed)
                        return Pending(observation.attemptId, "observation_not_persisted");
                }
            }
            VerifiedPurchase verified;
            try { verified = Clone(await _verifier.VerifyAsync(Clone(observation), owner.Scope, CancellationToken.None)); }
            catch (Exception) { return Pending(observation.attemptId, "verification_unavailable"); }
            if (!Current(owner)) return Pending(observation.attemptId, "owner_changed");
            if (!Valid(verified, observation, owner.Scope, record?.intent)) return Pending(observation.attemptId, "ownership_unresolved");
            var product = _catalog.FindHistorical(verified.intent.productId, verified.intent.catalogVersion);
            if (product == null || product.ProductId != verified.intent.productId || product.CatalogVersion != verified.intent.catalogVersion ||
                product.StoreSku != verified.intent.storeSku) return Pending(observation.attemptId, "unknown_historical_product");
            // A synchronous catalog or channel callback may have rebound the same save service.
            if (!MatchesChannel(verified.intent, owner.Scope)) return Pending(observation.attemptId, "ownership_unresolved");
            if (!Current(owner)) return Pending(observation.attemptId, "owner_changed");
            var key = TransactionKey(verified);
            var existing = _save.CommittedSnapshot.recovery.Find(r => r.kind == TransactionKind && r.id == key);
            if (existing != null)
            {
                var fulfilled = Read(existing);
                if (JsonUtility.ToJson(fulfilled.verified.intent) != JsonUtility.ToJson(verified.intent)) return Pending(observation.attemptId, "transaction_mapping_changed");
                return await ConfirmAsync(owner, fulfilled, key, confirmations);
            }
            record ??= new PurchaseRecord { intent = Clone(verified.intent) };
            record.observation = observation;
            record.verified = verified;
            if (product.Mode == PurchaseFulfillmentMode.Local)
            {
                if (!ReserveOwner(owner.Scope, key)) return Pending(observation.attemptId, "ownership_unresolved");
            }
            else
            {
                if (_authority == null) return Pending(observation.attemptId, "authority_required");
                record.authority = Clone(await _authority.FulfillAsync(Clone(verified), CancellationToken.None));
                if (!Current(owner)) return Pending(observation.attemptId, "owner_changed");
                if (record.authority == null || record.authority.ownerScope != owner.Scope.StorageId || record.authority.transactionKey != key ||
                    record.authority.revision < 1 || string.IsNullOrWhiteSpace(record.authority.receiptId) || record.authority.snapshot == null)
                    return Pending(observation.attemptId, "authority_unresolved");
            }
            if (!Current(owner)) return Pending(observation.attemptId, "owner_changed");
            var batch = _save.BeginBatch();
            if (product.Mode == PurchaseFulfillmentMode.Local)
            {
                if (!_planner.PrepareLocal(batch, product, Clone(verified))) return Pending(observation.attemptId, "fulfillment_unavailable");
            }
            else
            {
                if (!AuthorityMirror.Prepare(_save, batch, record.authority, _planner)) return Pending(observation.attemptId, "mirror_unavailable");
            }
            record.state = "Fulfilled"; PutIntent(batch, record); PutTransaction(batch, key, record);
            var committed = _writer.Commit(batch);
            if (committed.Status != SaveCommitStatus.Committed) return Pending(observation.attemptId, "fulfillment_not_persisted");
            return await ConfirmAsync(owner, record, key, confirmations);
        }
        private async UniTask<OperationResult> ConfirmAsync(PlayerSessionSnapshot owner, PurchaseRecord record, string key,
            Dictionary<string, OperationResult> confirmations)
        {
            if (confirmations != null && confirmations.TryGetValue(key, out var prior)) return prior;
            var result = await ConfirmTransactionAsync(owner, record, key);
            confirmations?.Add(key, result);
            return result;
        }

        private async UniTask<OperationResult> ConfirmTransactionAsync(PlayerSessionSnapshot owner, PurchaseRecord record, string key)
        {
            if (record.state != "Fulfilled" && record.state != "Confirmed") return Pending(record.intent.attemptId);
            if (!Current(owner)) return Pending(record.intent.attemptId, "owner_changed");
            if (!MatchesChannel(record.intent, owner.Scope))
                return Pending(record.intent.attemptId, "ownership_unresolved");
            if (!Current(owner)) return Pending(record.intent.attemptId, "owner_changed");
            try { await _channel.ConfirmAsync(record.verified.transactionId, CancellationToken.None); }
            catch (Exception) { return Pending(record.intent.attemptId, "confirmation_unavailable"); }
            if (!Current(owner)) return Pending(record.intent.attemptId, "owner_changed");
            if (record.state == "Confirmed") return new OperationResult(OperationStatus.Completed, receipt: key);
            record.state = "Confirmed"; var batch = _save.BeginBatch(); PutIntent(batch, record); PutTransaction(batch, key, record);
            var committed = _writer.Commit(batch);
            return committed.Status == SaveCommitStatus.Committed ? new OperationResult(OperationStatus.Completed, receipt: key) : Pending(key, "confirmation_not_persisted");
        }
        private bool ReserveOwner(SaveScope owner, string key)
        {
            if (!_reservations.TryGetValue(key, out var journal))
            {
                journal = new SnapshotJournal(_store, new SaveScope(owner.GameId, owner.PlatformId, "purchase-owner:" + key), _integrityKey);
                journal.Load(); _reservations.Add(key, journal);
            }
            if (journal.RecoveryRequired)
            {
                if (journal.PendingCommitId == null || journal.RecoverPending().Status != SaveCommitStatus.Committed) return false;
            }
            var existing = journal.Committed?.recovery.Find(r => r.kind == TransactionKind && r.id == key);
            if (existing != null)
            {
                var binding = JsonUtility.FromJson<OwnerBinding>(existing.payload);
                _reservations.Remove(key);
                return binding.transactionKey == key && binding.ownerScope == owner.StorageId;
            }
            var candidate = journal.CreateCandidate();
            candidate.recovery.Add(new ProtectedSaveRecord { kind = TransactionKind, id = key,
                payload = JsonUtility.ToJson(new OwnerBinding { transactionKey = key, ownerScope = owner.StorageId }) });
            var stored = journal.Commit(candidate).Status;
            if (stored != SaveCommitStatus.Indeterminate) _reservations.Remove(key);
            return stored == SaveCommitStatus.Committed;
        }
        public static string TransactionKey(VerifiedPurchase purchase)
        {
            if (purchase?.intent == null || string.IsNullOrWhiteSpace(purchase.transactionId)) throw new ArgumentException("A verified transaction is required.");
            var i = purchase.intent;
            return new SaveScope(i.gameId, i.platformId, new SaveScope(i.storeId, i.environment, purchase.transactionId).StorageId).StorageId;
        }
        private bool MatchesChannel(PurchaseIntent intent, SaveScope owner) =>
            intent.ownerScope == owner.StorageId && intent.gameId == owner.GameId && intent.platformId == owner.PlatformId &&
            intent.storeId == _channel.StoreId && intent.environment == _channel.Environment;
        private bool Valid(VerifiedPurchase p, PurchaseObservation observation, SaveScope scope, PurchaseIntent expected)
        {
            var i = p?.intent;
            return i != null && !string.IsNullOrWhiteSpace(p.verificationId) && p.transactionId == observation.transactionId && i.attemptId == observation.attemptId &&
                MatchesChannel(i, scope) &&
                !string.IsNullOrWhiteSpace(i.storeId) && !string.IsNullOrWhiteSpace(i.environment) && !string.IsNullOrWhiteSpace(i.productId) && !string.IsNullOrWhiteSpace(i.storeSku) && i.catalogVersion > 0 &&
                (expected == null || JsonUtility.ToJson(expected) == JsonUtility.ToJson(i));
        }
        public CapabilityReadiness RecoveryReadiness => Inspect(false);
        public CapabilityReadiness NewPurchaseReadiness => Inspect(true);

        private CapabilityReadiness Inspect(bool newPurchase)
        {
            if (_checking) return new CapabilityReadiness(CapabilityState.Busy, "purchase_in_progress");
            _checking = true;
            try
            {
                var readiness = CheckRecovery();
                if (!newPurchase || !readiness.IsReady) return readiness;
                if (!AcceptNewPurchases) return new CapabilityReadiness(CapabilityState.Disabled, "new_purchases_disabled");
                if (_save.CommittedSnapshot.recovery.Exists(r => r.kind == IntentKind && r.blocksReset))
                    return new CapabilityReadiness(CapabilityState.RecoveryRequired, "recover_existing_purchase");
                if (!(_catalog is IPurchaseStorageBudget) && _save is ISaveCapacity capacity && capacity.RemainingBytes < DefaultReservationBytes)
                    return new CapabilityReadiness(CapabilityState.Unavailable, "purchase_capacity");
                return readiness;
            }
            finally { _checking = false; }
        }

        private CapabilityReadiness CheckRecovery()
        {
            if (_stopping) return new CapabilityReadiness(CapabilityState.Disabled, "shutdown");
            if (_busy) return new CapabilityReadiness(CapabilityState.Busy, "purchase_in_progress");
            var owner = _session.Current;
            if (!owner.IsReady || !owner.IsAuthenticated) return new CapabilityReadiness(CapabilityState.Unavailable, "authentication_required");
            if (!_save.IsLoaded) return new CapabilityReadiness(CapabilityState.Initializing, "save_not_loaded");
            if (_save.RecoveryRequired) return new CapabilityReadiness(CapabilityState.RecoveryRequired, "save_recovery_required");
            var snapshot = _save.CommittedSnapshot;
            if (snapshot.scopeId != owner.Scope.StorageId) return new CapabilityReadiness(CapabilityState.Unavailable, "owner_mismatch");
            if (snapshot.recovery.Exists(r => r.blocksWrites)) return new CapabilityReadiness(CapabilityState.RecoveryRequired, "owner_frozen");
            foreach (var guard in _historyGuards)
            {
                var history = guard.HistoryReadiness;
                if (!history.IsReady) return history;
            }
            if (!_channel.HasRecoverableOwnerBinding || string.IsNullOrWhiteSpace(_channel.StoreId) || string.IsNullOrWhiteSpace(_channel.Environment))
                return new CapabilityReadiness(CapabilityState.Unavailable, "channel_owner_binding_required");
            var ready = _channel.IsReady;
            if (_stopping || !_session.IsCurrent(owner)) return new CapabilityReadiness(CapabilityState.Unavailable, "owner_changed");
            return ready ? new CapabilityReadiness(CapabilityState.Ready) :
                new CapabilityReadiness(CapabilityState.Unavailable, "channel_unavailable");
        }
        private bool Current(PlayerSessionSnapshot owner) => !_stopping && _session.IsCurrent(owner) && !_save.RecoveryRequired;
        public void StopAccepting() { _stopping = true; AcceptNewPurchases = false; }
        public async UniTask DrainAsync()
        {
            if (!_busy) return;
            var result = await _owned;
            if (result.Status == OperationStatus.PendingRecovery) Log.Warning("Purchases", "Shutdown retained a durable pending operation for the original owner.");
        }
        private static OperationResult Pending(string id, string reason = "purchase_pending") => new OperationResult(OperationStatus.PendingRecovery, reason, id);
        private static void PutIntent(SaveBatch batch, PurchaseRecord record)
        {
            var granted = record.state == "Fulfilled" || record.state == "Confirmed";
            var unresolved = !granted && record.state != "Rejected";
            // The transaction stores the complete original evidence. The attempt index only needs
            // the verified mapping for replay. Never duplicate the receipt or authority snapshot.
            var index = granted ? new PurchaseRecord { state = record.state, intent = record.intent, verified = record.verified } : record;
            batch.RecoveryRecords.Add(new ProtectedSaveRecord
            {
                kind = IntentKind, id = record.intent.attemptId, payload = JsonUtility.ToJson(index),
                blocksReset = unresolved, reservationBytes = unresolved ? record.reservationBytes : 0
            });
        }
        private static void PutTransaction(SaveBatch batch, string key, PurchaseRecord record) => batch.RecoveryRecords.Add(new ProtectedSaveRecord {
            kind = TransactionKind, id = key, payload = JsonUtility.ToJson(record) });
        private static PurchaseRecord Read(ProtectedSaveRecord value)
        {
            var record = JsonUtility.FromJson<PurchaseRecord>(value.payload);
            if (record?.version != 1 || record.intent == null) throw new InvalidOperationException("Invalid protected purchase record.");
            return record;
        }
        private static T Clone<T>(T value) where T : class => value == null ? null : JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
    }
}
