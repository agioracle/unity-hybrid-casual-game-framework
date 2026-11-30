using System.Collections.Generic;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.UI;
using NUnit.Framework;
using VContainer;

namespace HCGF.Template.Tests
{
    /// <summary>Integration &amp; unit tests for modular Game Template feature kits (Economy, Monetization, LiveOps).</summary>
    public sealed class TemplateEditModeTests
    {
        [Test]
        public void EconomyAndLiveOps_QuestsAdvanceViaEventsAndBubbleRedDots()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 86400L * 20 }; // Day 20
            var storage = new MemoryKeyValueStorage();
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0f }).Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
            new EconomyInstaller(new EconomySettings { initialCoins = 100, maxEnergy = 20 }).Install(builder);
            new MonetizationInstaller().Install(builder);
            new LiveOpsInstaller().Install(builder);

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();
            resolver.Resolve<QuestModel>(); // constructor automatically subscribes to EventBus

            var economy = resolver.Resolve<IEconomyService>();
            var liveOps = resolver.Resolve<ILiveOpsService>();
            var monetization = resolver.Resolve<IMonetizationService>();
            var inventory = resolver.Resolve<InventoryModel>();
            var redDots = resolver.Resolve<IRedDotService>();

            // Day 20 -> DailyCheckIn red dot is active (1)
            Assert.AreEqual(1, redDots.GetCount(LiveOpsRedDots.DailyCheckIn));
            Assert.AreEqual(1, redDots.GetCount(LiveOpsRedDots.LobbyRoot));

            // Spending 40 coins via EconomyService automatically completes the "spend_coins" quest via ItemChangedEvent!
            Assert.IsTrue(economy.TrySpend(ItemIds.Coin, 40, "test"));
            Assert.AreEqual(1, redDots.GetCount(LiveOpsRedDots.Quests));
            Assert.AreEqual(2, redDots.GetCount(LiveOpsRedDots.LobbyRoot));

            // Claiming the quest grants 80 coins and clears quest red dot
            Assert.IsTrue(liveOps.TryClaimQuest("spend_coins"));
            Assert.AreEqual(140, inventory.Get(ItemIds.Coin));
            Assert.AreEqual(0, redDots.GetCount(LiveOpsRedDots.Quests));

            // Purchasing NoAds suppresses interstitials via MonetizationService
            Assert.IsTrue(monetization.PurchaseNoAdsAsync("remove_ads").GetAwaiter().GetResult());
            Assert.IsTrue(resolver.Resolve<MonetizationModel>().HasNoAds.CurrentValue);
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync().GetAwaiter().GetResult());
        }

        [Test]
        public void OfflineEarnings_AccumulatesAndCapsCleanly()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 10_000L };
            var storage = new MemoryKeyValueStorage();

            void BuildAndRun(long nowSec, System.Action<IObjectResolver> act)
            {
                fakeTime.UtcNowSeconds = nowSec;
                var b = new ContainerBuilder();
                new CoreInstaller().Install(b);
                b.RegisterInstance<ITimeService>(fakeTime);
                new PlatformInstaller(new PlatformSettings()).Install(b);
                b.RegisterInstance<IKeyValueStorage>(storage);
                new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(b);
                b.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
                new EconomyInstaller(new EconomySettings { initialCoins = 0 }).Install(b);
                new LiveOpsInstaller(new LiveOpsSettings { offlineCoinsPerMinute = 10, offlineMinClaimMinutes = 5, offlineMaxMinutes = 60 }).Install(b);
                using var r = b.Build();
                r.Resolve<ISaveService>().LoadAll();
                act(r);
                r.Resolve<ISaveService>().SaveDirty();
            }

            // First session anchors offline timestamp at 10,000s
            BuildAndRun(10_000L, r => Assert.AreEqual(0, r.Resolve<ProgressionModel>().GetPendingOfflineCoins()));

            // 2 hours later -> capped at 60 min * 10 = 600 coins; claiming x2 grants 1200 coins
            BuildAndRun(10_000L + 7200L, r =>
            {
                var prog = r.Resolve<ProgressionModel>();
                Assert.AreEqual(600, prog.GetPendingOfflineCoins());
                var claimed = r.Resolve<ILiveOpsService>().ClaimOfflineEarnings(multiplier: 2);
                Assert.AreEqual(1200, claimed);
                Assert.AreEqual(1200, r.Resolve<InventoryModel>().Get(ItemIds.Coin));
            });
        }

        private sealed class FakeTimeService : ITimeService
        {
            public long UtcNowSeconds { get; set; }
            public long UtcDayIndex => UtcNowSeconds / 86400L;
            public bool IsServerSynced { get; private set; }
            public void SyncServerTime(long serverUtcSeconds) { UtcNowSeconds = serverUtcSeconds; IsServerSynced = true; }
        }

        private sealed class MemoryKeyValueStorage : IKeyValueStorage
        {
            private readonly Dictionary<string, string> _map = new Dictionary<string, string>();
            public bool HasKey(string key) => _map.ContainsKey(key);
            public string GetString(string key, string defaultValue = null) => _map.TryGetValue(key, out var v) ? v : defaultValue;
            public void SetString(string key, string value) => _map[key] = value;
            public int GetInt(string key, int defaultValue = 0) => _map.TryGetValue(key, out var v) && int.TryParse(v, out var i) ? i : defaultValue;
            public void SetInt(string key, int value) => _map[key] = value.ToString();
            public void Delete(string key) => _map.Remove(key);
            public void Flush() { }
        }
    }
}
