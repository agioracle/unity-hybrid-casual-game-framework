using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
using HCGF.Platform;
using HCGF.Config;
using HCGF.Cloud;
using HCGF.Network;
using HCGF.Purchases;
using HCGF.Save;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;
namespace HCGF.Tests
{
    public sealed class HybridCompositionTests
    {
        [Test] public void AdsPurchasesAndCloudComposeWithoutImplicitOnlineRequests()
        {
            var b = new ContainerBuilder(); new CoreInstaller().Install(b); new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0 }).Install(b); CompositionSave.Install(b, true);
            b.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            var adapter = new CompositionPurchaseAdapter(); b.RegisterInstance<IPurchaseFulfillmentPlanner>(adapter); new PurchaseInstaller(adapter, adapter, adapter).Install(b);
            new CloudSaveInstaller(new HttpCloudSaveTransport(new UnityWebRequestHttpService(new NetworkSettings { baseUrl = "https://example.invalid" }), "https://example.invalid")).Install(b);
            new MonetizationInstaller().Install(b);
            using var root = b.Build(); root.Resolve<ISaveService>().LoadAll(); adapter.Model = root.Resolve<MonetizationModel>();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>()) if (step.Order == BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var facade = root.Resolve<IMonetizationService>();
            Assert.IsTrue(facade.ShowRewardedAsync("bonus", "reward-1", _ => true).GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(facade.PurchaseNoAdsAsync("sku.noads").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual("hcgf.cloud", root.Resolve<IModuleCatalog>().ProviderOf(typeof(ICloudSaveCoordinator)));
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
