using System.Collections.Generic;
using HCGF.Assets;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.UI;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace HCGF.Template.Tests
{
    /// <summary>
    /// Unit &amp; independence tests for policy-free Tier 2 Template kernels
    /// (Economy, Monetization, LiveOps CheckIn/Quest, Debug, and Tier 1 RedDotViewBase).
    /// </summary>
    public sealed class TemplateEditModeTests
    {
        private sealed class TestPlayerSession : HCGF.Core.Identity.IPlayerSession
        {
            public HCGF.Core.Identity.PlayerSessionSnapshot Current => new HCGF.Core.Identity.PlayerSessionSnapshot(
                new HCGF.Core.Identity.SaveScope("test-game", "test-platform", "test-owner"), 1, false, HCGF.Core.Identity.PlayerSessionState.Ready);
            public bool IsCurrent(HCGF.Core.Identity.PlayerSessionSnapshot captured) => captured.Scope == Current.Scope && captured.Generation == Current.Generation;
        }

        private static bool ClaimCheckInForTest(ISaveService save, ICheckInService service, out int day)
        {
            var batch = save.BeginBatch();
            if (!service.PrepareClaim(batch, out day)) return false;
            return save.Commit(batch).Status == SaveCommitStatus.Committed;
        }
        private static bool ClaimQuestForTest(ISaveService save, IQuestService service, string id)
        {
            var batch = save.BeginBatch();
            if (!service.PrepareClaim(batch, id)) return false;
            return save.Commit(batch).Status == SaveCommitStatus.Committed;
        }
        [Test]
        public void Economy_AtomicBundleSpend_AndMultiResourceDynamicRegen()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 10_000L };
            var storage = new MemoryKeyValueStorage();
            var dynamicEnergyCap = 20L;

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new EconomyInstaller(new EconomySettings
            {
                initialItems = new[]
                {
                    new ItemStack(ItemIds.Coin, 100),
                    new ItemStack(ItemIds.Gem, 5),
                    new ItemStack(ItemIds.Energy, 20),
                    new ItemStack(ItemIds.Ticket, 3),
                },
                regenRules = new[]
                {
                    new RegenRule { itemId = ItemIds.Energy, defaultMax = 20, regenSeconds = 60 },
                    new RegenRule { itemId = ItemIds.Ticket, defaultMax = 3, regenSeconds = 120 },
                },
                maxCapacityProvider = id => id == ItemIds.Energy ? dynamicEnergyCap : 0,
            }).Install(builder);

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();

            var economy = resolver.Resolve<IEconomyService>();
            var inventory = resolver.Resolve<InventoryModel>();

            // Atomic bundle fails without deducting anything when one item is insufficient
            Assert.IsFalse(economy.TrySpendBundle(new[]
            {
                new ItemStack(ItemIds.Coin, 50),
                new ItemStack(ItemIds.Gem, 10),
            }, "craft"));
            Assert.AreEqual(100, inventory.Get(ItemIds.Coin));
            Assert.AreEqual(5, inventory.Get(ItemIds.Gem));

            // Duplicate itemIds in the same bundle are summed before affordability check
            Assert.IsFalse(economy.TrySpendBundle(new[]
            {
                new ItemStack(ItemIds.Coin, 60),
                new ItemStack(ItemIds.Coin, 60),
            }, "double"));
            Assert.AreEqual(100, inventory.Get(ItemIds.Coin));

            // Valid atomic bundle succeeds
            Assert.IsTrue(economy.TrySpendBundle(new[]
            {
                new ItemStack(ItemIds.Coin, 40),
                new ItemStack(ItemIds.Gem, 2),
            }, "craft"));
            Assert.AreEqual(60, inventory.Get(ItemIds.Coin));
            Assert.AreEqual(3, inventory.Get(ItemIds.Gem));

            // Multi-resource regeneration + dynamic capacity override
            Assert.IsTrue(economy.TrySpend(ItemIds.Energy, 5, "play"));
            Assert.IsTrue(economy.TrySpend(ItemIds.Ticket, 2, "arena"));
            Assert.AreEqual(15, inventory.Get(ItemIds.Energy));
            Assert.AreEqual(1, inventory.Get(ItemIds.Ticket));

            // Advance 180s -> +3 Energy (18), +1 Ticket (2)
            fakeTime.UtcNowSeconds += 180;
            inventory.TickAllRegens();
            Assert.AreEqual(18, inventory.Get(ItemIds.Energy));
            Assert.AreEqual(2, inventory.Get(ItemIds.Ticket));

            // VIP raises Energy max to 25 -> advancing 600s caps at 25, Ticket caps at 3
            dynamicEnergyCap = 25L;
            fakeTime.UtcNowSeconds += 600;
            inventory.TickAllRegens();
            Assert.AreEqual(25, inventory.Get(ItemIds.Energy));
            Assert.AreEqual(3, inventory.Get(ItemIds.Ticket));
        }

        [Test]
        public void Monetization_Standalone_RewardedCallback_InterstitialCooldown_AndEntitlements()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 1_000L };
            var storage = new MemoryKeyValueStorage();
            var allowInterstitial = false;

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0f, interstitialCooldownSeconds = 0f }).Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            new MonetizationInstaller(new MonetizationSettings
            {
                interstitialMinIntervalSeconds = 60f,
                resetInterstitialCooldownOnRewarded = true,
                interstitialGate = _ => allowInterstitial,
            }).Install(builder);

            // Notice: EconomyInstaller is NOT installed -> Monetization works standalone.
            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();

            foreach (var step in resolver.Resolve<IEnumerable<HCGF.Core.Lifecycle.IBootStep>>())
                if (step.Order == HCGF.Core.Lifecycle.BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var monetization = resolver.Resolve<IMonetizationService>();
            var model = resolver.Resolve<MonetizationModel>();

            // Tutorial gate blocks interstitial
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            // Gate opens -> interstitial shows
            allowInterstitial = true;
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            // Within 60s cooldown -> suppressed with Cooldown
            fakeTime.UtcNowSeconds += 30;
            Assert.AreEqual(AdResult.Cooldown, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            // Watching rewarded ad executes arbitrary callback (e.g., revive) and resets interstitial cooldown
            Assert.IsTrue(monetization.ShowRewardedAsync("revive", "revive-1", _ => true).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, model.RewardedAdsWatched.CurrentValue);

            fakeTime.UtcNowSeconds += 40; // only 40s since rewarded -> still in cooldown
            Assert.AreEqual(AdResult.Cooldown, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            fakeTime.UtcNowSeconds += 25; // 65s since rewarded -> allowed again
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            // IAA does not install a purchase processor and must never grant Mock IAP entitlements.
            Assert.AreEqual(OperationStatus.Unavailable, monetization.PurchaseProductAsync("vip_pass").GetAwaiter().GetResult().Status);
            Assert.IsFalse(model.HasEntitlement("vip_pass"));
            Assert.AreEqual(OperationStatus.Unavailable, monetization.PurchaseNoAdsAsync().GetAwaiter().GetResult().Status);
            Assert.IsFalse(model.HasNoAds.CurrentValue);

        }

        [Test]
        public void LiveOps_CheckInAndQuest_WorkIndependently_WithTimezoneAndOneShotCycle()
        {
            // UTC 2026-01-01 16:30 -> UTC+8 2026-01-02 00:30
            var fakeTime = new FakeTimeService { UtcNowSeconds = 86400L * 20 + 16 * 3600 + 1800 };
            var storage = new MemoryKeyValueStorage();

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new CheckInInstaller(new CheckInSettings
            {
                cycleDays = 2,
                loopAfterComplete = false,
                utcOffsetHours = 8,

            }).Install(builder);
            new QuestInstaller(new QuestSettings
            {
                utcOffsetHours = 8,

                dailyQuests = new[] { new QuestDefinition { id = "play_1", target = 1 } },
            }).Install(builder);

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();

            var checkIn = resolver.Resolve<ICheckInService>();
            var checkInModel = resolver.Resolve<DailyCheckInModel>();
            var quests = resolver.Resolve<IQuestService>();

            Assert.IsTrue(checkInModel.CanClaim.CurrentValue);
            Assert.IsTrue(ClaimCheckInForTest(resolver.Resolve<ISaveService>(), checkIn, out var day1));
            Assert.AreEqual(1, day1);
            Assert.IsFalse(ClaimCheckInForTest(resolver.Resolve<ISaveService>(), checkIn, out _));
            Assert.IsFalse(checkInModel.CanClaim.CurrentValue);

            // Next day in UTC+8 -> Day 2 completes the one-shot cycle permanently
            fakeTime.UtcNowSeconds += 86400L;
            checkIn.Refresh();
            Assert.IsTrue(ClaimCheckInForTest(resolver.Resolve<ISaveService>(), checkIn, out var day2));
            Assert.AreEqual(2, day2);
            Assert.IsTrue(checkInModel.IsCompleted.CurrentValue);

            fakeTime.UtcNowSeconds += 86400L;
            checkIn.Refresh();
            Assert.IsFalse(checkIn.CanClaim);

            // Quest advances without UI installation and publishes its reactive claimable count
            quests.Advance("play_1", 1);
            Assert.AreEqual(1, resolver.Resolve<QuestTrackerModel>().ClaimableCount.CurrentValue);
            Assert.IsTrue(ClaimQuestForTest(resolver.Resolve<ISaveService>(), quests, "play_1"));
            Assert.AreEqual(0, resolver.Resolve<QuestTrackerModel>().ClaimableCount.CurrentValue);
        }

        [Test]
        public void DebugTools_WorksStandalone_WithoutEconomyOrLiveOps()
        {
            var storage = new MemoryKeyValueStorage();
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.RegisterInstance<IMemoryPressureService>(new StubMemoryPressureService());
            new DebugToolsInstaller().Install(builder);

            using var resolver = builder.Build();
            var registry = resolver.Resolve<IDebugCommandRegistry>();
            Assert.IsNotNull(registry);

            var invoked = false;
            using (registry.Register("Test", "Ping", () => invoked = true))
            {
                Assert.IsFalse(invoked);
            }
        }

        [Test]
        public void RedDotViewBase_SupportsCustomStyleSubclasses()
        {
            var redDots = new RedDotService();
            var go = new GameObject("CustomArrowRedDot");
            try
            {
                var custom = go.AddComponent<CustomArrowRedDotView>();
                custom.Bind(redDots, "Lobby/Hero");
                Assert.AreEqual(0, custom.LastCount);

                redDots.SetLeafCount("Lobby/Hero", 3);
                Assert.AreEqual(3, custom.LastCount);
                Assert.IsTrue(custom.ArrowVisible);

                redDots.SetLeafCount("Lobby/Hero", 0);
                Assert.AreEqual(0, custom.LastCount);
                Assert.IsFalse(custom.ArrowVisible);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private sealed class CustomArrowRedDotView : RedDotViewBase
        {
            public int LastCount { get; private set; } = -1;
            public bool ArrowVisible { get; private set; }

            protected override void OnRedDotChanged(int count)
            {
                LastCount = count;
                ArrowVisible = count > 0;
            }
        }

        [Test]
        public void Monetization_HonorsOwnCooldownOverPlatformDefault_HandlesClockRollback_AndAvoidsDuplicateAnalytics()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 10_000L };
            var storage = new MemoryKeyValueStorage();
            var analytics = new RecordingAnalyticsService();

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            // Keep default PlatformSettings.interstitialCooldownSeconds = 45f while MonetizationSettings uses 20f & resetOnRewarded = false
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0f, interstitialCooldownSeconds = 45f }).Install(builder);
            builder.RegisterInstance<IAnalyticsService>(analytics);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            new MonetizationInstaller(new MonetizationSettings
            {
                interstitialMinIntervalSeconds = 20f,
                resetInterstitialCooldownOnRewarded = false,
            }).Install(builder);

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();
            foreach (var step in resolver.Resolve<IEnumerable<HCGF.Core.Lifecycle.IBootStep>>())
                if (step.Order == HCGF.Core.Lifecycle.BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var monetization = resolver.Resolve<IMonetizationService>();

            // 1. Rewarded ad emits "ad_rewarded" once (AdsService) and "ad_reward_claimed" once (MonetizationService)
            Assert.IsTrue(monetization.ShowRewardedAsync("bonus", "bonus-1", _ => true).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, analytics.CountEvent("ad_rewarded"));
            Assert.AreEqual(1, analytics.CountEvent("ad_reward_claimed"));

            // 2. Because resetInterstitialCooldownOnRewarded == false, interstitial is immediately allowed despite PlatformSettings 45f
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            // 3. Simulate backward clock rollback (-3600s): anchor clamps to nowUtc instead of freezing interstitials for 1h
            fakeTime.UtcNowSeconds -= 3600L;
            Assert.AreEqual(AdResult.Cooldown, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());
            fakeTime.UtcNowSeconds += 25L; // 25s >= 20s MonetizationSettings interval (and < 45s PlatformSettings default)
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());
        }

        [Test]
        public void LiveOps_RefreshesOnAppResumeAcrossMidnight_AndEmptyQuestsDoNotDirtyRepeatedly()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 86400L * 10 };
            var storage = new MemoryKeyValueStorage();

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new CheckInInstaller(new CheckInSettings()).Install(builder);
            new QuestInstaller(new QuestSettings()).Install(builder); // empty dailyQuests

            using var resolver = builder.Build();
            var save = resolver.Resolve<ISaveService>();
            save.LoadAll();
            save.SaveAll();

            var bus = resolver.Resolve<IEventBus>();
            var checkIn = resolver.Resolve<ICheckInService>();
            var checkInModel = resolver.Resolve<DailyCheckInModel>();
            var questModel = resolver.Resolve<QuestTrackerModel>();

            // Empty dailyQuests must not re-dirty QuestTrackerModel on repeated EnsureDailyReset() calls
            Assert.IsFalse(questModel.IsDirty);
            questModel.EnsureDailyReset();
            Assert.IsFalse(questModel.IsDirty);

            // Claim Day 1 -> CanClaim becomes false
            Assert.IsTrue(ClaimCheckInForTest(resolver.Resolve<ISaveService>(), checkIn, out _));
            Assert.IsFalse(checkInModel.CanClaim.CurrentValue);

            // Advance 24h while suspended in background, then publish AppPauseEvent(false) (WX.OnShow / TT.OnShow)
            fakeTime.UtcNowSeconds += 86400L;
            bus.Publish(new AppPauseEvent(false));

            Assert.IsTrue(checkInModel.CanClaim.CurrentValue);
        }

        [Test]
        public void Economy_ProgressReset_PreservesMixedWalletAndCustomItems()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 1_000L };
            var storage = new MemoryKeyValueStorage();

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new EconomyInstaller(new EconomySettings
            {
                initialItems = new[] { new ItemStack(ItemIds.Coin, 100) },
            }).Install(builder);

            using (var resolver = builder.Build())
            {
                var save = resolver.Resolve<ISaveService>();
                save.LoadAll();

                var economy = resolver.Resolve<IEconomyService>();
                var inventory = resolver.Resolve<InventoryModel>();
                economy.Grant(ItemIds.Coin, 500, "reward");
                economy.Grant("custom_relic", 3, "drop");
                save.SaveDirty();
                Assert.IsNotNull(save.CommittedSnapshot);

                var scope = resolver.Resolve<HCGF.Core.Identity.IPlayerSession>().Current.Scope;
                Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(scope, save.CommittedSnapshot.epoch).Status);
                Assert.AreEqual(600, inventory.Get(ItemIds.Coin));
                Assert.AreEqual(3, inventory.Get("custom_relic"));
                Assert.IsFalse(inventory.IsDirty);
                Assert.IsFalse(storage.HasKey(inventory.SaveKey));
            }

            Assert.IsFalse(storage.HasKey("tpl.inventory"), "Progress reset must not write inventory to unscoped storage.");
        }

        private sealed class RecordingAnalyticsService : IAnalyticsService
        {
            private readonly List<string> _events = new List<string>();
            public void Track(string eventName) => _events.Add(eventName);
            public void Track(string eventName, IReadOnlyDictionary<string, object> properties) => _events.Add(eventName);
            public void SetUserProperty(string key, object value) { }
            public int CountEvent(string eventName)
            {
                var n = 0;
                for (var i = 0; i < _events.Count; i++)
                {
                    if (_events[i] == eventName) n++;
                }
                return n;
            }
        }

        private sealed class StubMemoryPressureService : IMemoryPressureService
        {
            public void Register(IMemoryReleasable releasable) { }
            public void Unregister(IMemoryReleasable releasable) { }
            public void SetGarbageCollector(System.Action gcCallback) { }
            public Cysharp.Threading.Tasks.UniTask TrimMemoryAsync(int level = 0) =>
                Cysharp.Threading.Tasks.UniTask.CompletedTask;
        }

        private sealed class FakeTimeService : ITimeService
        {
            public long UtcNowSeconds { get; set; }
            public long UtcDayIndex => UtcNowSeconds / 86400L;
            public bool IsServerSynced { get; private set; }
            public void SyncServerTime(long serverUtcSeconds) { UtcNowSeconds = serverUtcSeconds; IsServerSynced = true; }
        }

        private sealed class MemoryKeyValueStorage : IKeyValueStorage, ISaveSnapshotStore
        {
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
            public string Read(string key) => HasKey(key) ? GetString(key) : null;
            public SaveCommitStatus Write(string key, string value) { SetString(key, value); Flush(); return SaveCommitStatus.Committed; }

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
