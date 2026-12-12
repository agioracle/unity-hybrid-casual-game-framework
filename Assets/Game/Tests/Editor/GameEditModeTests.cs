using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Bootstrap;
using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Progression;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.UI;
using NUnit.Framework;
using UnityEditor;
using VContainer;

namespace Game.Tests
{
    /// <summary>EditMode unit tests for Tier 3 concrete game slices (<c>Game.Core</c>, <c>Game.Gameplay</c>, <c>Game.Features</c>).</summary>
    public sealed partial class GameEditModeTests
    {
        private sealed class TestPlayerSession : HCGF.Core.Identity.IPlayerSession
        {
            public HCGF.Core.Identity.PlayerSessionSnapshot Current => new HCGF.Core.Identity.PlayerSessionSnapshot(
                new HCGF.Core.Identity.SaveScope("test-game", "test-platform", "test-owner"), 1, false, HCGF.Core.Identity.PlayerSessionState.Ready);
            public bool IsCurrent(HCGF.Core.Identity.PlayerSessionSnapshot captured) => captured.Scope == Current.Scope && captured.Generation == Current.Generation;
        }

        [Test]
        public void DefaultAssetBackend_ComposesWithStarterConfigWithoutProceduralAssets()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(new InMemoryKeyValueStorage());
            new AssetsInstaller(new AssetSettings()).Install(builder);
            new ConfigInstaller().Install(builder);
            GameConfigBootStep.Register(builder, AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/Game/Data/ConfigManifest.asset"));
            using var root = builder.Build();
            Assert.IsInstanceOf<YooAssetService>(root.Resolve<IAssetService>());
            Assert.IsInstanceOf<YooSceneService>(root.Resolve<ISceneService>());
            foreach (var step in root.Resolve<IEnumerable<HCGF.Core.Lifecycle.IBootStep>>())
            {
                if (!(step is GameConfigBootStep config)) continue;
                config.ExecuteAsync(null, default).GetAwaiter().GetResult();
                Assert.AreNotEqual("result.victory", root.Resolve<ILocalizationService>().Get("result.victory"));
                return;
            }
            Assert.Fail("Missing game config registration.");
        }

        [Test]
        public void HeroUpgradeModel_UpgradesAndPersistsAcrossReload()
        {
            var storage = new InMemoryKeyValueStorage();

            void RunSession(Action<IEconomyService, HeroUpgradeModel, ISaveService> action)
            {
                var builder = new ContainerBuilder();
                new CoreInstaller().Install(builder);
                new PlatformInstaller(new PlatformSettings()).Install(builder);
                builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
                new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
                new EconomyInstaller(new EconomySettings
                {
                    initialItems = new[] { new ItemStack(ItemIds.Coin, 100) },
                }).Install(builder);
                builder.RegisterSaveable<HeroUpgradeModel>();

                using var resolver = builder.Build();
                var save = resolver.Resolve<ISaveService>();
                save.LoadAll();
                action(resolver.Resolve<IEconomyService>(), resolver.Resolve<HeroUpgradeModel>(), save);
            }

            RunSession((economy, hero, save) =>
            {
                Assert.AreEqual(1, hero.PowerLevel.CurrentValue);
                Assert.AreEqual(12, hero.AttackDamage);
                Assert.AreEqual(40L, hero.UpgradeCost);

                Assert.IsTrue(new HeroUpgradeService(hero, economy, save).TryUpgrade());
                Assert.AreEqual(2, hero.PowerLevel.CurrentValue);
                Assert.AreEqual(16, hero.AttackDamage);
                save.SaveAll();
            });

            RunSession((_, hero, _) =>
            {
                Assert.AreEqual(2, hero.PowerLevel.CurrentValue);
                Assert.AreEqual(16, hero.AttackDamage);
            });
        }

        [Test]
        public void CombatSession_StrikeAndUndoRestoreBossHp()
        {
            var session = new CombatSession();
            session.StartLevel(1);
            var initialHp = session.BossHp.CurrentValue;
            Assert.AreEqual(85, initialHp);

            session.History.Execute(new StrikeBossUndoableCommand(session, 20));
            Assert.AreEqual(65, session.BossHp.CurrentValue);
            Assert.IsTrue(session.History.CanUndo);

            session.History.Undo();
            Assert.AreEqual(initialHp, session.BossHp.CurrentValue);
            Assert.IsFalse(session.History.CanUndo);
        }

        [Test]
        public void HeroUpgradeModel_ImplementsIHeroCombatStatsContract()
        {
            IHeroCombatStats stats = new HeroUpgradeModel();
            Assert.AreEqual(12, stats.AttackDamage);
        }

        [Test]
        public void ConfigManifest_LoadsTablesAndLocalizationViaFrameworkServices()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/Game/Data/ConfigManifest.asset");
            Assert.IsNotNull(manifest, "ConfigManifest.asset should exist at Assets/Game/Data/ConfigManifest.asset");
            Assert.IsNotNull(manifest.levelsJson);
            Assert.IsNotNull(manifest.shopJson);
            Assert.IsNotNull(manifest.locEnJson);
            Assert.IsNotNull(manifest.locZhJson);

            var storage = new InMemoryKeyValueStorage();
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            builder.RegisterInstance(manifest);
            builder.Register<ProceduralSampleAssetService>(Lifetime.Singleton).As<IAssetService>();
            new ConfigInstaller().Install(builder);
            builder.Register<GameConfigBootStep>(Lifetime.Singleton);

            using var resolver = builder.Build();
            var bootStep = resolver.Resolve<GameConfigBootStep>();
            var configs = resolver.Resolve<IConfigService>();
            var loc = resolver.Resolve<ILocalizationService>();

            bootStep.ExecuteAsync(null, default).GetAwaiter().GetResult();
            configs.LoadAllAsync(null, default).GetAwaiter().GetResult();

            var levels = configs.Get<LevelConfigTable>();
            Assert.AreEqual(5, levels.levels.Length);
            levels.levels[0].bossHp = 999; levels.GetLevel(1).bossHp = 888;
            Assert.AreEqual(85, configs.Get<LevelConfigTable>().GetLevel(1).bossHp);
            Assert.AreEqual(85, levels.GetLevel(1).bossHp);
            Assert.AreEqual("boss.titan", levels.GetLevel(5).bossNameKey);
            Assert.Greater(levels.GetLevel(10).bossHp, levels.GetLevel(5).bossHp);

            var shop = configs.Get<ShopConfigTable>();
            Assert.AreEqual(3, shop.offers.Length);
            shop.offers[0].costAmount = -1; shop.FindById("coin_pack_small").costAmount = -2;
            Assert.AreEqual(10, shop.FindById("coin_pack_small").costAmount);
            Assert.IsNotNull(shop.FindById("coin_pack_small"));

            loc.SetLanguage("en");
            Assert.AreEqual("King Slime", loc.Get("boss.slime"));
            loc.SetLanguage("zh");
            Assert.AreEqual("史莱姆王", loc.Get("boss.slime"));
        }

        [Test]
        public void ShopService_PurchasesCoinPackAndNoAdsViaEconomyAndMonetization()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/Game/Data/ConfigManifest.asset");
            Assert.IsNotNull(manifest);

            var storage = new InMemoryKeyValueStorage();
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0f }).Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            builder.RegisterInstance(manifest);
            builder.Register<ProceduralSampleAssetService>(Lifetime.Singleton).As<IAssetService>();
            new ConfigInstaller().Install(builder);
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new EconomyInstaller(new EconomySettings
            {
                initialItems = new[] { new ItemStack(ItemIds.Gem, 20) },
            }).Install(builder);
            new MonetizationInstaller().Install(builder);
            builder.Register<GameConfigBootStep>(Lifetime.Singleton);
            builder.Register<ShopService>(Lifetime.Singleton).As<IShopService>();

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();
            resolver.Resolve<GameConfigBootStep>().ExecuteAsync(null, default).GetAwaiter().GetResult();
            resolver.Resolve<IConfigService>().LoadAllAsync(null, default).GetAwaiter().GetResult();

            var shop = resolver.Resolve<IShopService>();
            var inv = resolver.Resolve<InventoryModel>();
            var monetization = resolver.Resolve<MonetizationModel>();

            Assert.IsTrue(shop.TryPurchaseOfferAsync("coin_pack_small").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, inv.Get(ItemIds.Gem));
            Assert.AreEqual(200, inv.Get(ItemIds.Coin));

            Assert.IsFalse(monetization.HasNoAds.CurrentValue);
            Assert.AreEqual(OperationStatus.Unavailable, shop.TryPurchaseOfferAsync("remove_ads").GetAwaiter().GetResult().Status);
            Assert.IsFalse(monetization.HasNoAds.CurrentValue);
        }

        [Test]
        public void HeroUpgradeModel_BreakthroughSpendsBundleAtomically()
        {
            var storage = new InMemoryKeyValueStorage();
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings()).Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            builder.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new EconomyInstaller(new EconomySettings
            {
                initialItems = new[] { new ItemStack(ItemIds.Coin, 100), new ItemStack(ItemIds.Gem, 2) },
            }).Install(builder);
            builder.RegisterSaveable<HeroUpgradeModel>();

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();
            var economy = resolver.Resolve<IEconomyService>();
            var inv = resolver.Resolve<InventoryModel>();
            var hero = resolver.Resolve<HeroUpgradeModel>();

            // Not enough gems (needs 3): atomic rollback must leave Coins untouched.
            Assert.IsFalse(new HeroUpgradeService(hero, economy, resolver.Resolve<ISaveService>()).TryBreakthrough());
            Assert.AreEqual(100, inv.Get(ItemIds.Coin));
            Assert.AreEqual(2, inv.Get(ItemIds.Gem));
            Assert.AreEqual(1, hero.PowerLevel.CurrentValue);

            // Grant 1 more gem -> succeeds and advances +2 levels.
            economy.Grant(ItemIds.Gem, 1, "test");
            Assert.IsTrue(new HeroUpgradeService(hero, economy, resolver.Resolve<ISaveService>()).TryBreakthrough());
            Assert.AreEqual(40, inv.Get(ItemIds.Coin));
            Assert.AreEqual(0, inv.Get(ItemIds.Gem));
            Assert.AreEqual(3, hero.PowerLevel.CurrentValue);
        }

        [Test]
        public void ProgressionModel_MigratesVersion1SaveToVersion2BestWinStreak()
        {
            var storage = new InMemoryKeyValueStorage();
            var serializer = new JsonUtilitySerializer();
            storage.SetString("game.progression", "{\"version\":1,\"currentLevel\":4,\"highestUnlockedLevel\":4,\"winStreak\":3}");

            var model = new ProgressionModel();
            model.Load(storage, serializer);

            Assert.AreEqual(4, model.CurrentLevel.CurrentValue);
            Assert.AreEqual(3, model.WinStreak.CurrentValue);
            Assert.AreEqual(3, model.BestWinStreak);
        }

        [Test]
        public void CombatSession_UndoRedoPauseAndSkillCooldown()
        {
            var session = new CombatSession();
            session.StartLevel(1);

            session.History.Execute(new StrikeBossUndoableCommand(session, 20));
            Assert.AreEqual(65, session.BossHp.CurrentValue);

            session.History.Undo();
            Assert.AreEqual(85, session.BossHp.CurrentValue);
            Assert.IsTrue(session.History.CanRedo);

            session.History.Redo();
            Assert.AreEqual(65, session.BossHp.CurrentValue);
            Assert.IsFalse(session.History.CanRedo);

            session.StartSkillCooldown();
            Assert.AreEqual(CombatSession.PowerSkillCooldownSeconds, session.SkillCooldownRemaining.CurrentValue, 0.001f);

            session.SetPaused(true);
            session.TickSkillCooldown(2f);
            Assert.AreEqual(CombatSession.PowerSkillCooldownSeconds, session.SkillCooldownRemaining.CurrentValue, 0.001f);

            session.SetPaused(false);
            session.TickSkillCooldown(2f);
            Assert.AreEqual(CombatSession.PowerSkillCooldownSeconds - 2f, session.SkillCooldownRemaining.CurrentValue, 0.001f);
        }

        [Test]
        public void GameLiveOpsCoordinator_NotificationsCannotGrantQuestProgress_AndSidebarClaimIsAtomic()
        {
            var storage = new InMemoryKeyValueStorage();
            var fakeSidebar = new FakeSidebarService { IsSupported = false, LaunchedFromSidebar = false };
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings()).Install(builder);
            builder.RegisterInstance<ISidebarService>(fakeSidebar);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            builder.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0f }).Install(builder);
            new EconomyInstaller(new EconomySettings
            {
                initialItems = new[] { new ItemStack(ItemIds.Coin, 0), new ItemStack(ItemIds.Energy, 10) },
            }).Install(builder);
            new CheckInInstaller(new CheckInSettings()).Install(builder);
            new QuestInstaller(new QuestSettings
            {

                dailyQuests = new[] { new QuestDefinition { id = "watch_ad", target = 1 } },
            }).Install(builder);
            builder.RegisterSaveable<SidebarRewardModel>();
            builder.Register<GameLiveOpsCoordinator>(Lifetime.Singleton).AsSelf().As<IGameLiveOpsService>();

            using var resolver = builder.Build();
            resolver.Resolve<ISaveService>().LoadAll();
            var bus = resolver.Resolve<IEventBus>();
            var inv = resolver.Resolve<InventoryModel>();
            var liveOps = resolver.Resolve<GameLiveOpsCoordinator>();
            liveOps.Start();

            bus.Publish(new RewardedAdCompletedEvent("result_x3"));
            Assert.IsFalse(liveOps.TryClaimQuest("watch_ad"), "Notifications cannot substitute for the committed reward batch.");
            var questBatch = resolver.Resolve<ISaveService>().BeginBatch();
            resolver.Resolve<IQuestService>().PrepareAdvance(questBatch, "watch_ad", 1);
            Assert.AreEqual(SaveCommitStatus.Committed, resolver.Resolve<ISaveService>().Commit(questBatch).Status);
            Assert.IsTrue(liveOps.TryClaimQuest("watch_ad"));
            Assert.AreEqual(100, inv.Get(ItemIds.Coin));

            // Unsupported platform (WeChat/App/Editor): must reject sidebar claim.
            Assert.IsFalse(liveOps.TryClaimSidebarReward());

            // Supported platform (Douyin) but not launched from sidebar: must reject.
            fakeSidebar.IsSupported = true;
            Assert.IsFalse(liveOps.TryClaimSidebarReward());

            // Supported platform & launched from sidebar: succeeds once.
            fakeSidebar.LaunchedFromSidebar = true;
            Assert.IsFalse(liveOps.IsSidebarRewardClaimed);
            Assert.IsTrue(liveOps.TryClaimSidebarReward());
            Assert.IsTrue(liveOps.IsSidebarRewardClaimed);
            Assert.AreEqual(150, inv.Get(ItemIds.Coin));
            Assert.AreEqual(15, inv.Get(ItemIds.Energy));
            Assert.IsFalse(liveOps.TryClaimSidebarReward());
        }

        [Test]
        public void PeerFeatures_HaveZeroCrossSiblingNamespaceReferences()
        {
            var featuresRoot = Path.GetFullPath("Assets/Game/Features");
            Assert.IsTrue(Directory.Exists(featuresRoot), $"Missing {featuresRoot}");

            var violations = new List<string>();
            foreach (var featureDir in Directory.GetDirectories(featuresRoot))
            {
                var featureName = Path.GetFileName(featureDir);
                foreach (var csFile in Directory.GetFiles(featureDir, "*.cs", SearchOption.AllDirectories))
                {
                    foreach (var line in File.ReadAllLines(csFile))
                    {
                        var trimmed = line.Trim();
                        if (!trimmed.StartsWith("using Game.Features.", StringComparison.Ordinal)) continue;
                        var expectedSelf = $"using Game.Features.{featureName}";
                        if (!trimmed.StartsWith(expectedSelf + ";", StringComparison.Ordinal) &&
                            !trimmed.StartsWith(expectedSelf + ".", StringComparison.Ordinal))
                        {
                            violations.Add($"{Path.GetFileName(csFile)}: '{trimmed}'");
                        }
                    }
                }
            }

            Assert.IsEmpty(violations, "Peer features must communicate via Game.Core contracts or IEventBus:\n" + string.Join("\n", violations));
        }

        private sealed class InMemoryKeyValueStorage : IKeyValueStorage, ISaveSnapshotStore
        {
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
            public string Read(string key) => HasKey(key) ? GetString(key) : null;
            public SaveCommitStatus NextWrite = SaveCommitStatus.Committed;
            public int Writes;
            public SaveCommitStatus Write(string key, string value)
            {
                Writes++;
                if (NextWrite != SaveCommitStatus.NotCommitted) SetString(key, value);
                return NextWrite;
            }

            private readonly Dictionary<string, string> _strings = new Dictionary<string, string>();
            private readonly Dictionary<string, int> _ints = new Dictionary<string, int>();
            public string GetString(string key, string defaultValue = "") => _strings.TryGetValue(key, out var v) ? v : defaultValue;
            public void SetString(string key, string value) => _strings[key] = value;
            public int GetInt(string key, int defaultValue = 0) => _ints.TryGetValue(key, out var v) ? v : defaultValue;
            public void SetInt(string key, int value) => _ints[key] = value;
            public bool HasKey(string key) => _strings.ContainsKey(key) || _ints.ContainsKey(key);
            public void Delete(string key) { _strings.Remove(key); _ints.Remove(key); }
            public void Flush() { }
        }

        private sealed class FakeSidebarService : ISidebarService
        {
            public bool IsSupported { get; set; }
            public bool LaunchedFromSidebar { get; set; }
            public UniTask<bool> NavigateToSidebarAsync(CancellationToken cancellationToken = default) => UniTask.FromResult(IsSupported);
        }
    }
}
