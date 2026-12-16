using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Purchases;
using HCGF.Save;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;
namespace HCGF.Tests
{
    internal sealed class CompositionPurchaseAdapter : IPurchaseChannel, IPurchaseVerifier, IPurchaseCatalog, IPurchaseFulfillmentPlanner
    {
        public MonetizationModel Model;
        private VerifiedPurchase _verified;
        public string StoreId => "test";
        public string Environment => "test";
        public bool IsReady => true;
        public bool HasRecoverableOwnerBinding => true;
        public int Confirms;
        public PurchaseProduct FindCurrent(string id) => id == "sku.noads" ? new PurchaseProduct(id, id, 1) : null;
        public PurchaseProduct FindHistorical(string id, int version) => version == 1 ? FindCurrent(id) : null;
        public UniTask<PurchaseDispatchResult> DispatchAsync(PurchaseIntent intent, CancellationToken ct)
        {
            _verified = new VerifiedPurchase { intent = intent, transactionId = "tx", verificationId = "test-proof" };
            return UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, new PurchaseObservation { attemptId = intent.attemptId, transactionId = "tx", receipt = "test-only" }));
        }
        public UniTask<PurchaseDispatchResult> QueryAttemptAsync(PurchaseIntent intent, CancellationToken ct) => UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Pending));
        public UniTask<IReadOnlyList<PurchaseObservation>> QueryPendingAsync(SaveScope owner, CancellationToken ct) => UniTask.FromResult<IReadOnlyList<PurchaseObservation>>(Array.Empty<PurchaseObservation>());
        public UniTask ConfirmAsync(string tx, CancellationToken ct) { Assert.IsTrue(Model.HasNoAds.CurrentValue); Confirms++; return UniTask.CompletedTask; }
        public UniTask<VerifiedPurchase> VerifyAsync(PurchaseObservation o, SaveScope owner, CancellationToken ct) => UniTask.FromResult(_verified);
        public bool CanFulfill(PurchaseProduct p) => p.ProductId == "sku.noads";
        public bool PrepareLocal(SaveBatch batch, PurchaseProduct p, VerifiedPurchase verified) { Model.PrepareEntitlement(batch, "remove_ads"); Model.PreparePurchaseCounter(batch); return true; }
        public bool PrepareAuthoritativeMirror(SaveBatch batch, PurchaseAuthorityReceipt r) => false;
    }
    public sealed class IapCompositionTests
    {
        [Test] public void PurchasesAndEntitlementsRunWithoutPlatformAdsUiOrConfig()
        {
            var b = new ContainerBuilder(); new CoreInstaller().Install(b); CompositionSave.Install(b, true); new EntitlementInstaller().Install(b);
            var adapter = new CompositionPurchaseAdapter(); b.RegisterInstance<IPurchaseFulfillmentPlanner>(adapter); new PurchaseInstaller(adapter, adapter, adapter).Install(b);
            using var root = b.Build(); root.Resolve<ISaveService>().LoadAll(); adapter.Model = root.Resolve<MonetizationModel>();
            Assert.IsTrue(root.Resolve<IPurchaseService>().PurchaseAsync("sku.noads").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, adapter.Confirms); Assert.IsTrue(adapter.Model.HasNoAds.CurrentValue);
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
