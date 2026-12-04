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
            var revived = false;
            Assert.IsTrue(monetization.ShowRewardedAsync("revive", () => revived = true).GetAwaiter().GetResult());
            Assert.IsTrue(revived);
            Assert.AreEqual(1, model.RewardedAdsWatched.CurrentValue);

            fakeTime.UtcNowSeconds += 40; // only 40s since rewarded -> still in cooldown
            Assert.AreEqual(AdResult.Cooldown, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            fakeTime.UtcNowSeconds += 25; // 65s since rewarded -> allowed again
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());

            // Generic entitlement + NoAds purchase
            var vipRes = monetization.PurchaseProductAsync("vip_pass", isEntitlement: true).GetAwaiter().GetResult();
            Assert.IsTrue(vipRes.Success);
            Assert.IsTrue(model.HasEntitlement("vip_pass"));
            Assert.IsFalse(model.HasNoAds.CurrentValue);

            Assert.IsTrue(monetization.PurchaseNoAdsAsync().GetAwaiter().GetResult());
            Assert.IsTrue(model.HasNoAds.CurrentValue);
            fakeTime.UtcNowSeconds += 120;
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync("post_level").GetAwaiter().GetResult());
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
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
            new CheckInInstaller(new CheckInSettings
            {
                cycleDays = 2,
                loopAfterComplete = false,
                utcOffsetHours = 8,
                redDotPath = "Home/Newbie7Day",
            }).Install(builder);
            new QuestInstaller(new QuestSettings
            {
                utcOffsetHours = 8,
                redDotPath = "Home/DailyTask",
                dailyQuests = new[] { new QuestDefinition { id = "play_1", target = 1 } },
            }).Install(builder);

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();

            var checkIn = resolver.Resolve<ICheckInService>();
            var checkInModel = resolver.Resolve<DailyCheckInModel>();
            var quests = resolver.Resolve<IQuestService>();
            var redDots = resolver.Resolve<IRedDotService>();

            Assert.AreEqual(1, redDots.GetCount("Home/Newbie7Day"));
            Assert.IsTrue(checkIn.TryClaim(out var day1));
            Assert.AreEqual(1, day1);
            Assert.IsFalse(checkIn.TryClaim(out _));
            Assert.AreEqual(0, redDots.GetCount("Home/Newbie7Day"));

            // Next day in UTC+8 -> Day 2 completes the one-shot cycle permanently
            fakeTime.UtcNowSeconds += 86400L;
            checkIn.Refresh();
            Assert.IsTrue(checkIn.TryClaim(out var day2));
            Assert.AreEqual(2, day2);
            Assert.IsTrue(checkInModel.IsCompleted.CurrentValue);

            fakeTime.UtcNowSeconds += 86400L;
            checkIn.Refresh();
            Assert.IsFalse(checkIn.CanClaim);

            // Quest advances via explicit call & updates custom red-dot path
            quests.Advance("play_1", 1);
            Assert.AreEqual(1, redDots.GetCount("Home/DailyTask"));
            Assert.IsTrue(quests.TryClaim("play_1"));
            Assert.AreEqual(0, redDots.GetCount("Home/DailyTask"));
        }

        [Test]
        public void DebugTools_WorksStandalone_WithoutEconomyOrLiveOps()
        {
            var storage = new MemoryKeyValueStorage();
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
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
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            new MonetizationInstaller(new MonetizationSettings
            {
                interstitialMinIntervalSeconds = 20f,
                resetInterstitialCooldownOnRewarded = false,
            }).Install(builder);

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();
            var monetization = resolver.Resolve<IMonetizationService>();

            // 1. Rewarded ad emits "ad_rewarded" once (AdsService) and "ad_reward_claimed" once (MonetizationService)
            Assert.IsTrue(monetization.ShowRewardedAsync("bonus").GetAwaiter().GetResult());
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
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            builder.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
            new CheckInInstaller(new CheckInSettings { redDotPath = "Lobby/DailyCheckIn" }).Install(builder);
            new QuestInstaller(new QuestSettings { redDotPath = "Lobby/Quests" }).Install(builder); // empty dailyQuests

            using var resolver = builder.Build();
            var save = resolver.Resolve<ISaveService>();
            save.LoadAll();
            save.SaveAll();

            var bus = resolver.Resolve<IEventBus>();
            var checkIn = resolver.Resolve<ICheckInService>();
            var checkInModel = resolver.Resolve<DailyCheckInModel>();
            var questModel = resolver.Resolve<QuestTrackerModel>();
            var redDots = resolver.Resolve<IRedDotService>();

            // Empty dailyQuests must not re-dirty QuestTrackerModel on repeated EnsureDailyReset() calls
            Assert.IsFalse(questModel.IsDirty);
            questModel.EnsureDailyReset();
            Assert.IsFalse(questModel.IsDirty);

            // Claim Day 1 -> CanClaim & red-dot drop to false/0
            Assert.IsTrue(checkIn.TryClaim(out _));
            Assert.IsFalse(checkInModel.CanClaim.CurrentValue);
            Assert.AreEqual(0, redDots.GetCount("Lobby/DailyCheckIn"));

            // Advance 24h while suspended in background, then publish AppPauseEvent(false) (WX.OnShow / TT.OnShow)
            fakeTime.UtcNowSeconds += 86400L;
            bus.Publish(new AppPauseEvent(false));

            Assert.IsTrue(checkInModel.CanClaim.CurrentValue);
            Assert.AreEqual(1, redDots.GetCount("Lobby/DailyCheckIn"));
        }

        private sealed class FakeTransactionalIapService : IIapService
        {
            public readonly List<string> Trace = new List<string>();
            public readonly List<string> ConfirmedTxIds = new List<string>();
            public readonly List<PendingPurchase> Pending = new List<PendingPurchase>();
            public string NextTransactionId = "tx_001";
            public bool SucceedPurchase = true;

            public bool IsSupported => true;
            public Cysharp.Threading.Tasks.UniTask InitializeAsync(System.Threading.CancellationToken cancellationToken)
                => Cysharp.Threading.Tasks.UniTask.CompletedTask;

            public Cysharp.Threading.Tasks.UniTask<PurchaseResult> PurchaseAsync(string productId, System.Threading.CancellationToken cancellationToken = default)
            {
                return Cysharp.Threading.Tasks.UniTask.FromResult(
                    SucceedPurchase
                        ? new PurchaseResult(true, productId, NextTransactionId)
                        : new PurchaseResult(false, productId, error: "declined"));
            }

            public Cysharp.Threading.Tasks.UniTask RestorePurchasesAsync(System.Threading.CancellationToken cancellationToken = default)
                => Cysharp.Threading.Tasks.UniTask.CompletedTask;

            public Cysharp.Threading.Tasks.UniTask ConfirmPurchaseAsync(string transactionId, System.Threading.CancellationToken cancellationToken = default)
            {
                Trace.Add($"confirm:{transactionId}");
                ConfirmedTxIds.Add(transactionId);
                return Cysharp.Threading.Tasks.UniTask.CompletedTask;
            }

            public Cysharp.Threading.Tasks.UniTask<IReadOnlyList<PendingPurchase>> QueryPendingPurchasesAsync(System.Threading.CancellationToken cancellationToken = default)
                => Cysharp.Threading.Tasks.UniTask.FromResult<IReadOnlyList<PendingPurchase>>(Pending);
        }

        private sealed class TracingKeyValueStorage : IKeyValueStorage
        {
            private readonly Dictionary<string, string> _map = new Dictionary<string, string>();
            public readonly List<string> Trace;
            public TracingKeyValueStorage(List<string> trace) => Trace = trace;
            public bool HasKey(string key) => _map.ContainsKey(key);
            public string GetString(string key, string defaultValue = null) => _map.TryGetValue(key, out var v) ? v : defaultValue;
            public void SetString(string key, string value) => _map[key] = value;
            public int GetInt(string key, int defaultValue = 0) => _map.TryGetValue(key, out var v) && int.TryParse(v, out var i) ? i : defaultValue;
            public void SetInt(string key, int value) => _map[key] = value.ToString();
            public void Delete(string key) => _map.Remove(key);
            public void Flush() => Trace.Add("save_flush");
        }

        [Test]
        public void Monetization_Purchase_PersistsBeforeConfirm_DeduplicatesReplays_AndRecoversPendingTransactions()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 5_000L };
            var iap = new FakeTransactionalIapService();
            var storage = new TracingKeyValueStorage(iap.Trace);

            // Session 1: purchase tx_001 -> verify grant -> save_flush -> confirm order, then replay tx_001
            {
                var builder = new ContainerBuilder();
                new CoreInstaller().Install(builder);
                builder.RegisterInstance<ITimeService>(fakeTime);
                new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0f }).Install(builder);
                builder.RegisterInstance<IIapService>(iap);
                builder.RegisterInstance<IKeyValueStorage>(storage);
                new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
                builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
                new MonetizationInstaller().Install(builder);

                using var resolver = builder.Build();
                resolver.Resolve<ISaveService>().LoadAll();

                var monetization = resolver.Resolve<IMonetizationService>();
                var model = resolver.Resolve<MonetizationModel>();

                var grantCount = 0;
                iap.NextTransactionId = "tx_001";
                var r1 = monetization.PurchaseProductAsync("gem_pack_1", isEntitlement: false, onGranted: () =>
                {
                    grantCount++;
                    iap.Trace.Add("grant:tx_001");
                }).GetAwaiter().GetResult();

                Assert.IsTrue(r1.Success);
                Assert.AreEqual(1, grantCount);
                Assert.AreEqual(1, model.TotalPurchases);
                Assert.IsTrue(model.HasProcessedTransaction("tx_001"));
                Assert.AreEqual(new[] { "grant:tx_001", "save_flush", "confirm:tx_001" }, iap.Trace);

                // Replay the same TransactionId -> must NOT grant again, but MUST still confirm idempotently
                iap.Trace.Clear();
                var r2 = monetization.PurchaseProductAsync("gem_pack_1", isEntitlement: false, onGranted: () =>
                {
                    grantCount++;
                    iap.Trace.Add("grant:duplicate");
                }).GetAwaiter().GetResult();

                Assert.IsTrue(r2.Success);
                Assert.AreEqual(1, grantCount, "Duplicate transaction replay must not grant rewards twice.");
                Assert.AreEqual(1, model.TotalPurchases);
                Assert.AreEqual(new[] { "confirm:tx_001" }, iap.Trace);
            }

            // Session 2 (restart): recover pending list containing already-processed tx_001 and new tx_002
            {
                iap.Trace.Clear();
                iap.ConfirmedTxIds.Clear();
                iap.Pending.Add(new PendingPurchase("gem_pack_1", "tx_001", isEntitlement: false));
                iap.Pending.Add(new PendingPurchase("remove_ads", "tx_002", isEntitlement: true));

                var builder = new ContainerBuilder();
                new CoreInstaller().Install(builder);
                builder.RegisterInstance<ITimeService>(fakeTime);
                new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0f }).Install(builder);
                builder.RegisterInstance<IIapService>(iap);
                builder.RegisterInstance<IKeyValueStorage>(storage);
                new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
                builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
                new MonetizationInstaller().Install(builder);

                using var resolver = builder.Build();
                resolver.Resolve<ISaveService>().LoadAll();

                var monetization = resolver.Resolve<IMonetizationService>();
                var model = resolver.Resolve<MonetizationModel>();
                var recoveredProducts = new List<string>();

                var confirmed = monetization.RecoverPendingPurchasesAsync(p =>
                {
                    recoveredProducts.Add(p.ProductId);
                    iap.Trace.Add($"recover:{p.TransactionId}");
                    return Cysharp.Threading.Tasks.UniTask.FromResult(true);
                }).GetAwaiter().GetResult();

                Assert.AreEqual(2, confirmed);
                Assert.AreEqual(new[] { "remove_ads" }, recoveredProducts, "Already-processed tx_001 must not re-grant after restart.");
                Assert.IsTrue(model.HasNoAds.CurrentValue);
                Assert.IsTrue(model.HasProcessedTransaction("tx_002"));
                Assert.AreEqual(2, model.TotalPurchases);
                Assert.AreEqual(new[] { "confirm:tx_001", "recover:tx_002", "save_flush", "confirm:tx_002" }, iap.Trace);
            }
        }

        [Test]
        public void Economy_DeleteAll_ResetsCustomItemsAndLeavesStorageClean()
        {
            var fakeTime = new FakeTimeService { UtcNowSeconds = 1_000L };
            var storage = new MemoryKeyValueStorage();

            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<ITimeService>(fakeTime);
            builder.RegisterInstance<IKeyValueStorage>(storage);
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
                Assert.IsTrue(storage.HasKey(inventory.SaveKey));

                save.DeleteAll();
                Assert.AreEqual(100, inventory.Get(ItemIds.Coin));
                Assert.AreEqual(0, inventory.Get("custom_relic"));
                Assert.IsFalse(inventory.IsDirty);
                Assert.IsFalse(storage.HasKey(inventory.SaveKey));
            }

            Assert.IsFalse(storage.HasKey("tpl.inventory"), "Disposing SaveService after DeleteAll must not re-write deleted inventory.");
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
