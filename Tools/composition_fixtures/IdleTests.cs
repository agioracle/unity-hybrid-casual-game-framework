using System.Collections.Generic;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.Purchases;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class IdleTests
    {
        [Test]
        public void OfflineProductionRewardedBonusAndPermanentNoAds()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0 }).Install(builder);
            CompositionSave.Install(builder, true);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            var channel = new CompositionPurchaseAdapter();
            builder.RegisterInstance<IPurchaseFulfillmentPlanner>(channel);
            new PurchaseInstaller(channel, channel, channel).Install(builder);
            new MonetizationInstaller().Install(builder);
            new EconomyInstaller(new EconomySettings {
                initialItems = new[] { new ItemStack("ore", 0) },
                regenRules = new[] { new RegenRule { itemId = "ore", regenSeconds = 60, defaultMax = 100 } }
            }).Install(builder);
            using var root = builder.Build();
            var save = root.Resolve<ISaveService>();
            save.LoadAll();
            channel.Model = root.Resolve<MonetizationModel>();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step.Order == BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var clock = root.Resolve<ITimeService>();
            var ore = root.Resolve<InventoryModel>();
            clock.SyncServerTime(10000);
            ore.TickAllRegens();
            clock.SyncServerTime(10600);
            ore.TickAllRegens();
            Assert.AreEqual(10, ore.Get("ore"));
            var monetization = root.Resolve<IMonetizationService>();
            var economy = root.Resolve<IEconomyService>();
            bool Double(SaveBatch batch)
            {
                economy.PrepareGrant(batch, new[] { new ItemStack("ore", 10) });
                return true;
            }
            for (var i = 0; i < 2; i++)
                Assert.IsTrue(monetization.ShowRewardedAsync("double", "ore:10000", Double).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(20, ore.Get("ore"));
            Assert.IsTrue(monetization.PurchaseNoAdsAsync("sku.noads").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, channel.Confirms);
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync().GetAwaiter().GetResult());
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
