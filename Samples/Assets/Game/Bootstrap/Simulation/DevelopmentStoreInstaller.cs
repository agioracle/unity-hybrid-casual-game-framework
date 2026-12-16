#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Purchases;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Monetization;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    internal sealed class DevelopmentStoreInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            var testStore = new DevelopmentStore();
            builder.RegisterInstance<IPurchaseFulfillmentPlanner>(testStore);
            new PurchaseInstaller(testStore, testStore, testStore).Install(builder);
            builder.RegisterBuildCallback(r => testStore.Bind(r.Resolve<ISaveSnapshotStore>(), r.Resolve<MonetizationModel>()));
            builder.Register<StoreRecovery>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    internal sealed class StoreRecovery : IBootStep
    {
        private readonly PurchaseService _service;
        private readonly IDebugCommandRegistry _debug;
        private readonly MonetizationModel _model;

        [UnityEngine.Scripting.Preserve]
        public StoreRecovery(PurchaseService service, IDebugCommandRegistry debug, MonetizationModel model)
        { _service = service; _debug = debug; _model = model; }

        public int Order => BootOrder.Services + 1;
        public float Weight => 1;
        public string Description => "Recovering local test orders";
        public bool Retryable => false;
        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken ct)
        {
            _debug.Register("Simulation", "Test Remove Ads", () => RunAsync(true, default).Forget());
            _debug.Register("Simulation", "Restore test orders", () => RunAsync(false, default).Forget());
            _debug.Register("Simulation", "Toggle test sales", () => _service.AcceptNewPurchases = !_service.AcceptNewPurchases);
            await RunAsync(false, ct);
            progress?.Report(1);
        }

        private async UniTask RunAsync(bool buy, CancellationToken ct)
        {
            if (buy && _model.HasNoAds.CurrentValue) return;
            var result = buy ? await _service.PurchaseAsync("remove_ads", ct) : await _service.RecoverAsync(ct);
            Log.Info("Simulation", $"Test order {result.Status} {result.Reason}. Remove Ads: {_model.HasNoAds.CurrentValue}");
        }
    }

    // Local-only channel. The persisted test intent is the source of ownership on redelivery.
    internal sealed class DevelopmentStore : IPurchaseChannel, IPurchaseVerifier, IPurchaseCatalog, IPurchaseFulfillmentPlanner
    {
        private ISaveSnapshotStore _store;
        private MonetizationModel _model;
        public void Bind(ISaveSnapshotStore store, MonetizationModel model) { _store = store; _model = model; }
        public string StoreId => "simulation";
        public string Environment => "development";
        public bool IsReady => _store != null;
        public bool HasRecoverableOwnerBinding => true;
        public PurchaseProduct FindCurrent(string id) => id == "remove_ads" ? new PurchaseProduct(id, "test.noads", 1) : null;
        public PurchaseProduct FindHistorical(string id, int version) => version == 1 ? FindCurrent(id) : null;
        private static string Key(string tx) => "test-order-" + tx;
        private static PurchaseObservation Observation(PurchaseIntent intent) =>
            new PurchaseObservation { attemptId = intent.attemptId, transactionId = intent.attemptId, receipt = "simulation" };

        public UniTask<PurchaseDispatchResult> DispatchAsync(PurchaseIntent intent, CancellationToken ct)
        {
            var key = Key(intent.attemptId);
            if (string.IsNullOrEmpty(_store.Read(key)) && _store.Write(key, JsonUtility.ToJson(intent)) != SaveCommitStatus.Committed)
                return UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Pending));
            return QueryAttemptAsync(intent, ct);
        }
        public UniTask<PurchaseDispatchResult> QueryAttemptAsync(PurchaseIntent intent, CancellationToken ct)
            => UniTask.FromResult(string.IsNullOrEmpty(_store.Read(Key(intent.attemptId)))
                ? new PurchaseDispatchResult(PurchaseDispatchStatus.Rejected)
                : new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, Observation(intent)));
        public UniTask<IReadOnlyList<PurchaseObservation>> QueryPendingAsync(SaveScope owner, CancellationToken ct)
            => UniTask.FromResult<IReadOnlyList<PurchaseObservation>>(Array.Empty<PurchaseObservation>());
        public UniTask ConfirmAsync(string tx, CancellationToken ct) => UniTask.CompletedTask;
        public UniTask<VerifiedPurchase> VerifyAsync(PurchaseObservation observation, SaveScope expectedOwner, CancellationToken ct)
        {
            var raw = _store.Read(Key(observation.transactionId));
            var intent = string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<PurchaseIntent>(raw);
            return UniTask.FromResult(intent?.ownerScope != expectedOwner.StorageId || intent.attemptId != observation.attemptId
                ? null : new VerifiedPurchase { intent = intent, transactionId = intent.attemptId, verificationId = "simulation" });
        }
        public bool CanFulfill(PurchaseProduct product) => product.ProductId == "remove_ads";
        public bool PrepareLocal(SaveBatch batch, PurchaseProduct product, VerifiedPurchase verified)
        {
            if (!CanFulfill(product)) return false;
            _model.PrepareEntitlement(batch, product.ProductId);
            _model.PreparePurchaseCounter(batch);
            return true;
        }
        public bool PrepareAuthoritativeMirror(SaveBatch batch, PurchaseAuthorityReceipt receipt) => false;
    }
}
#endif
