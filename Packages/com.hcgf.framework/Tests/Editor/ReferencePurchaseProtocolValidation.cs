using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Session;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Network;
using HCGF.Purchases;
using HCGF.Save;
using UnityEngine;

namespace HCGF.Tests
{
    public static partial class ReferenceProtocolValidation
    {
        [Serializable] private sealed class IntentBody { public PurchaseIntent intent; }
        [Serializable] private sealed class ObservationBody { public PurchaseObservation observation; }
        [Serializable] private sealed class DispatchResponse { public string status; public PurchaseObservation observation; }
        [Serializable] private sealed class PendingResponse { public List<PurchaseObservation> observations; }
        [Serializable] private sealed class ConfirmBody { public string transactionId; }
        [Serializable] private sealed class StatusResponse { public string status; }
        [Serializable] private sealed class SpendBody { public string operationId; public long baseRevision; public string action = "buy_life"; }
        [Serializable] private sealed class SpendResponse { public string status; public string operationId; public string ownerScope; public long revision; public string snapshot; }
        [Serializable] private sealed class AuthorityData { public long coins; public long lives; public List<string> entitlements = new List<string>(); }
        private sealed class AuthorityModel : SaveableModel<AuthorityData>
        {
            public override string SaveKey => "reference.authority";
            public override bool SyncEligible => false;
            public long Coins => Data.coins;
            public bool HasNoAds => Data.entitlements.Contains("remove_ads");
        }
        // Test adapter deliberately lives in the Editor test assembly, never in a published runtime package.
        private sealed class ReferenceStore : IPurchaseCatalog, IPurchaseChannel, IPurchaseVerifier, IPurchaseAuthority, IAuthoritativeTransport
        {
            private readonly IHttpService _http;
            private readonly Dictionary<string, string> _headers;
            private readonly Dictionary<string, PurchaseObservation> _observations = new Dictionary<string, PurchaseObservation>();
            private PurchaseObservation _lastObservation;
            public Func<UniTask<OperationResult>> SwitchDuringVerification;
            public bool LoseFulfillmentResponse;
            public bool LoseSpendResponse;
            public AuthoritativeReceipt ReadOverride;
            public ReferenceStore(IHttpService http, string token) { _http = http; _headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token }; }
            public string StoreId => "reference";
            public string Environment => "test";
            public bool IsReady => true;
            public bool HasRecoverableOwnerBinding => true;
            public PurchaseProduct FindCurrent(string id) => id == "coins" || id == "no_ads" ? new PurchaseProduct(id, id == "coins" ? "test.coins.v1" : "test.noads.v1", 1, PurchaseFulfillmentMode.Authoritative) : null;
            public PurchaseProduct FindHistorical(string id, int version) => version == 1 ? FindCurrent(id) : null;
            public async UniTask<PurchaseDispatchResult> DispatchAsync(PurchaseIntent intent, CancellationToken ct)
                => Convert(await _http.PostJsonAsync<IntentBody, DispatchResponse>("v1/test/purchases/dispatch", new IntentBody { intent = intent }, headers: _headers, cancellationToken: ct));
            public async UniTask<PurchaseDispatchResult> QueryAttemptAsync(PurchaseIntent intent, CancellationToken ct)
                => Convert(await _http.PostJsonAsync<IntentBody, DispatchResponse>("v1/test/purchases/query", new IntentBody { intent = intent }, headers: _headers, cancellationToken: ct));
            private static PurchaseDispatchResult Convert(DispatchResponse r) => new PurchaseDispatchResult(r.status == "Observed" ? PurchaseDispatchStatus.Observed : PurchaseDispatchStatus.Rejected, r.observation);
            public async UniTask<IReadOnlyList<PurchaseObservation>> QueryPendingAsync(SaveScope owner, CancellationToken ct)
                => (await ReadJsonAsync<PendingResponse>("v1/purchases/pending", ct)).observations;
            public async UniTask<VerifiedPurchase> VerifyAsync(PurchaseObservation observation, SaveScope owner, CancellationToken ct)
            {
                var proof = await _http.PostJsonAsync<ObservationBody, VerifiedPurchase>("v1/purchases/verify", new ObservationBody { observation = observation }, headers: _headers, cancellationToken: ct);
                if (SwitchDuringVerification != null)
                {
                    var login = SwitchDuringVerification;
                    SwitchDuringVerification = null;
                    Check((await login()).Succeeded, "switch while recovery verification is in flight");
                }
                _observations[proof.transactionId] = observation; _lastObservation = observation; return proof;
            }
            public async UniTask<PurchaseAuthorityReceipt> FulfillAsync(VerifiedPurchase purchase, CancellationToken ct)
            {
                var lose = LoseFulfillmentResponse; LoseFulfillmentResponse = false;
                return await _http.PostJsonAsync<ObservationBody, PurchaseAuthorityReceipt>("v1/purchases/fulfill", new ObservationBody { observation = _observations[purchase.transactionId] }, headers: FaultHeaders(lose), cancellationToken: ct);
            }
            public async UniTask ConfirmAsync(string tx, CancellationToken ct)
            {
                var response = await _http.PostJsonAsync<ConfirmBody, StatusResponse>("v1/purchases/confirm", new ConfirmBody { transactionId = tx }, headers: _headers, cancellationToken: ct);
                if (response.status != "Confirmed") throw new InvalidOperationException("confirmation required");
            }
            private async UniTask<T> ReadJsonAsync<T>(string path, CancellationToken ct)
            {
                var response = await _http.GetAsync(path, headers: _headers, cancellationToken: ct);
                if (!response.IsSuccess) throw new InvalidOperationException("reference read failed");
                return JsonUtility.FromJson<T>(response.Body);
            }
            public async UniTask<AuthoritativeReceipt> ExecuteAsync(PlayerSessionSnapshot owner, AuthoritativeRequest request, CancellationToken ct)
            {
                var lose = LoseSpendResponse; LoseSpendResponse = false;
                return await _http.PostJsonAsync<AuthoritativeRequest, AuthoritativeReceipt>("v1/authority/spend", request, headers: FaultHeaders(lose), cancellationToken: ct);
            }
            private Dictionary<string, string> FaultHeaders(bool lose) => !lose ? _headers : new Dictionary<string, string>(_headers) {
                ["X-HCGF-Test-Fault"] = "drop-after-commit", ["X-HCGF-Test-Fault-Id"] = Guid.NewGuid().ToString("N") };
            public UniTask<AuthoritativeReceipt> ReadAsync(PlayerSessionSnapshot owner, CancellationToken ct)
                => ReadOverride == null ? ReadJsonAsync<AuthoritativeReceipt>("v1/authority", ct) : UniTask.FromResult(ReadOverride);
            public UniTask<AuthoritativeReceipt> RevokeAsync() => _http.PostJsonAsync<ObservationBody, AuthoritativeReceipt>("v1/test/purchases/refund", new ObservationBody { observation = _lastObservation }, headers: _headers);
            public UniTask<SpendResponse> SpendAsync(SpendBody body) => _http.PostJsonAsync<SpendBody, SpendResponse>("v1/authority/spend", body, headers: _headers);
            public UniTask<PurchaseAuthorityReceipt> ReadAsync() => ReadJsonAsync<PurchaseAuthorityReceipt>("v1/authority", default);
        }
        private sealed class AuthorityPlanner : IPurchaseFulfillmentPlanner
        {
            private readonly AuthorityModel _model;
            public AuthorityPlanner(AuthorityModel model) => _model = model;
            public bool CanFulfill(PurchaseProduct product) => product.Mode == PurchaseFulfillmentMode.Authoritative;
            public bool PrepareLocal(SaveBatch batch, PurchaseProduct product, VerifiedPurchase purchase) => throw new InvalidOperationException("must never grant local deltas");
            public bool PrepareAuthoritativeMirror(SaveBatch batch, PurchaseAuthorityReceipt receipt)
            {
                var remote = JsonUtility.FromJson<AuthorityData>(receipt.snapshot); var draft = batch.Edit(_model);
                draft.coins = remote.coins; draft.lives = remote.lives; draft.entitlements = remote.entitlements; return true;
            }
        }
        private static async UniTask ValidatePurchasesAsync(IHttpService http, SaveScope owner, SessionSettings sessionSettings)
        {
            var settings = new SaveSettings { autoSaveInterval = 0 }; var store = new Store();
            var session = new PlayerSession(store, sessionSettings, store);
            session.InitializeLocal();
            var auth = new ReferenceAuthenticator(http, owner);
            ReferenceStore channel;
            using (var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session))
            {
                var binding = new ActiveAccountBinding(store, settings);
                binding.Restore(session, save);
                var model = new AuthorityModel(); save.Register(model); save.LoadAll();
                var accounts = new AccountSessionCoordinator(save, session, binding, auth);
                Check((await accounts.LoginAsync()).Succeeded, "login as purchase owner");
                channel = new ReferenceStore(http, auth.AccessToken);
                var purchases = new PurchaseService(save, session, store, channel, channel, channel, new AuthorityPlanner(model), settings, channel);
                channel.LoseFulfillmentResponse = true;
                Check((await purchases.PurchaseAsync("coins")).Status == OperationStatus.PendingRecovery && model.Coins == 0, "lost authority response leaves local mirror unchanged");
                var pending = await channel.QueryPendingAsync(owner, default);
                Check((await channel.ReadAsync()).revision == 1 && pending.Count == 1, "server committed grant despite response loss");
                var attempt = pending[0].attemptId;
                purchases.AcceptNewPurchases = false;
                auth.Scope = new SaveScope(owner.GameId, owner.PlatformId, "account:other");
                channel.SwitchDuringVerification = () => accounts.LoginAsync();
                Check((await purchases.RecoverAsync()).Status == OperationStatus.PendingRecovery && session.Current.Scope == auth.Scope,
                    "late proof fenced after account switch");
                var other = new ReferenceStore(http, auth.AccessToken);
                Check(model.Coins == 0 && !save.CommittedSnapshot.recovery.Exists(r => r.id == attempt) &&
                    (await other.ReadAsync()).revision == 0 && (await other.QueryPendingAsync(auth.Scope, default)).Count == 0,
                    "second owner has neither grant nor pending order");
                auth.Scope = owner;
                Check((await accounts.LoginAsync()).Succeeded && save.CommittedSnapshot.recovery.Exists(r => r.id == attempt && r.blocksReset) &&
                    (await channel.QueryPendingAsync(owner, default))[0].attemptId == attempt, "original order remains unconfirmed for first owner");
                channel = new ReferenceStore(http, auth.AccessToken);
            }
            using (var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session))
            {
                var model = new AuthorityModel(); save.Register(model); save.LoadAll();
                var purchases = new PurchaseService(save, session, store, channel, channel, channel, new AuthorityPlanner(model), settings, channel) { AcceptNewPurchases = false };
                Check((await purchases.RecoverAsync()).Succeeded && model.Coins == 100, "restart recovers original verified purchase once");
                Check((await channel.QueryPendingAsync(owner, default)).Count == 0, "store confirmation follows durable mirror");
                var replay = await purchases.RecoverAsync();
                var remote = await channel.ReadAsync();
                Check(replay.Succeeded && model.Coins == 100 && remote.revision == 1 &&
                    JsonUtility.FromJson<AuthorityData>(remote.snapshot).coins == model.Coins, "recovery replay does not grant again");
                var spend = new SpendBody { operationId = Guid.NewGuid().ToString("N"), baseRevision = 1 };
                var first = await channel.SpendAsync(spend); var second = await channel.SpendAsync(spend);
                Check(first.status == "Applied" && first.ownerScope == owner.StorageId && JsonUtility.ToJson(first) == JsonUtility.ToJson(second), "authority spend exact retry");
                var data = JsonUtility.FromJson<AuthorityData>(first.snapshot);
                Check(data.coins == 90 && data.lives == 1 && first.revision == 2, "spend and business effect atomic");
                var stale = await channel.SpendAsync(new SpendBody { operationId = Guid.NewGuid().ToString("N"), baseRevision = 1 });
                Check(stale.status == "Conflict" && stale.revision == 2, "second-device stale spend rejected");
                var operations = new AuthoritativeOperations(save, session, channel, new AuthorityPlanner(model));
                Check((await operations.RefreshAsync()).Succeeded && model.Coins == 90, "refresh authoritative spend mirror");
                channel.LoseSpendResponse = true;
                Check((await operations.ExecuteAsync("buy_life")).Status == OperationStatus.PendingRecovery && model.Coins == 90, "unknown spend response never optimistically debits");
                Check((await operations.ExecuteAsync("buy_life")).Status == OperationStatus.PendingRecovery, "pending spend blocks fresh operation");
            }
            using (var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session))
            {
                var model = new AuthorityModel(); save.Register(model); save.LoadAll();
                var planner = new AuthorityPlanner(model);
                var operations = new AuthoritativeOperations(save, session, channel, planner);
                Check((await operations.RecoverAsync()).Succeeded && model.Coins == 80, "restart recovers exact spend and business effect");
                var beforeRefund = await channel.ReadAsync(session.Current, default);
                var purchases = new PurchaseService(save, session, store, channel, channel, channel, planner, settings, channel);
                Check((await purchases.PurchaseAsync("no_ads")).Succeeded && model.HasNoAds, "authoritative no-ads purchase");
                await channel.RevokeAsync();
                Check((await operations.RefreshAsync()).Succeeded && !model.HasNoAds, "authoritative revocation replaces entitlement state");
                channel.ReadOverride = beforeRefund;
                Check((await operations.RefreshAsync()).Succeeded && model.Coins == 80 && !model.HasNoAds, "out-of-order authority refresh cannot roll back latest mirror");
                channel.ReadOverride = null;
                Check((await purchases.RecoverAsync()).Succeeded && model.Coins == 80 && !model.HasNoAds, "replayed purchase cannot restore revoked entitlement");
            }
        }
    }
}
