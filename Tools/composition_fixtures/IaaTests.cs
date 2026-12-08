using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.Config;
using HCGF.Save;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;
namespace HCGF.Tests
{
    public sealed class IaaCompositionTests
    {
        [Test] public void AnonymousAdsAndEntitlementsWorkWithoutPurchaseOrCloudImplementation()
        {
            var b = new ContainerBuilder(); new CoreInstaller().Install(b); new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0 }).Install(b);
            CompositionSave.Install(b); b.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>(); new MonetizationInstaller().Install(b);
            using var root = b.Build(); root.Resolve<ISaveService>().LoadAll();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>()) if (step.Order == BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var service = root.Resolve<IMonetizationService>(); var model = root.Resolve<MonetizationModel>();
            Assert.IsTrue(service.ShowRewardedAsync("bonus", "reward-1", batch => { model.PrepareEntitlement(batch, "earned"); return true; }).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, model.RewardedAdsWatched.CurrentValue); Assert.IsTrue(model.HasEntitlement("earned"));
            Assert.IsFalse(root.TryResolve<IPurchaseService>(out _)); Assert.IsFalse(root.TryResolve<IIapService>(out _));
            Assert.AreEqual(OperationStatus.Unavailable, service.PurchaseNoAdsAsync().GetAwaiter().GetResult().Status);
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
