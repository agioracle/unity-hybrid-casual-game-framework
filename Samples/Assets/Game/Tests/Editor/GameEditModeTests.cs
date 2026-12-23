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
        public void StarterPrefab_ReimportRetainsComponentsAndAddress()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/Game/Tests/Editor/StarterRoundtrip.prefab");
            var root = new UnityEngine.GameObject("HomeView", typeof(UnityEngine.RectTransform), typeof(UnityEngine.Canvas),
                typeof(UnityEngine.CanvasGroup), typeof(UnityEngine.UI.GraphicRaycaster));
            try
            {
                root.AddComponent<Game.Features.Home.HomeView>();
                var safe = UIRoot.CreateSafeAreaContainer(root.transform);
                safe.gameObject.AddComponent<RedDotBadgeView>();
                safe.gameObject.AddComponent<LocalizedTextView>();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var prefab = AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(path);
                var content = prefab.transform.Find("SafeArea");
                Assert.Zero(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(content.gameObject));
                Assert.IsNotNull(content.GetComponent<SafeAreaFitter>());
                Assert.IsNotNull(content.GetComponent<RedDotBadgeView>());
                Assert.IsNotNull(content.GetComponent<LocalizedTextView>());
                using var assets = new SampleAssetService(null);
                const string address = "UI/Example";
                assets.BindPrefab(address, prefab);
                Assert.Throws<ArgumentException>(() => assets.BindPrefab(address, prefab));
                Assert.IsTrue(assets.IsLocationValid(address));
                using var lease = assets.LoadAsync<UnityEngine.GameObject>(address).GetAwaiter().GetResult();
                Assert.AreSame(prefab, lease.Asset);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void DefaultAssetBackend_ComposesWithStarterConfigWithoutProceduralAssets()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(new InMemoryKeyValueStorage());
            new AssetsInstaller(new AssetSettings()).Install(builder);
            new LocalConfigInstaller().Install(builder);
            GameConfigBootStep.Register(builder, AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/Game/Data/ConfigManifest.asset"));
            using var root = builder.Build();
            Assert.IsFalse(root.TryResolve<IRemoteConfigService>(out _));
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
            builder.Register<SampleAssetService>(Lifetime.Singleton).As<IAssetService>();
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
            var authoredHp = levels.GetLevel(1).bossHp;
            Assert.Greater(authoredHp, 0);
            levels.levels[0].bossHp = 999; levels.GetLevel(1).bossHp = 888;
            Assert.AreEqual(authoredHp, configs.Get<LevelConfigTable>().GetLevel(1).bossHp);
            Assert.AreEqual(authoredHp, levels.GetLevel(1).bossHp);
            Assert.AreEqual("boss.titan", levels.GetLevel(5).bossNameKey);
            Assert.Greater(levels.GetLevel(10).bossHp, levels.GetLevel(5).bossHp);

            var shop = configs.Get<ShopConfigTable>();
            Assert.AreEqual(3, shop.offers.Length);
            var authoredCost = shop.FindById("coin_pack_small").costAmount;
            Assert.GreaterOrEqual(authoredCost, 0);
            shop.offers[0].costAmount = -1; shop.FindById("coin_pack_small").costAmount = -2;
            Assert.AreEqual(authoredCost, shop.FindById("coin_pack_small").costAmount);
            Assert.IsNotNull(shop.FindById("coin_pack_small"));

            var previews = configs.Get<RewardPreviewTable>();
            var preview = previews.FindByKey("preview_01");
            Assert.AreEqual(PreviewKind.Bonus, preview.kind);
            Assert.AreEqual(2, preview.items.Length);
            preview.items[0].amount = -1;
            previews.previews[0].items[0].itemId = "changed";
            Assert.AreEqual(50L, previews.FindByKey("preview_01").items[0].amount);
            Assert.AreEqual("coin", previews.FindByKey("preview_01").items[0].itemId);
            Assert.IsNull(previews.FindByKey("missing"));

            loc.SetLanguage("en");
            Assert.AreEqual("King Slime", loc.Get("boss.slime"));
            loc.SetLanguage("zh");
            Assert.AreEqual("史莱姆王", loc.Get("boss.slime"));
        }

        [Test]
        public void ConfigReferences_ValidateUnpublishedBatchAndPreserveLastGoodGeneration()
        {
            var manifest = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/Game/Data/ConfigManifest.asset"));
            var changed = new UnityEngine.TextAsset("{\"levels\":[{\"level\":2,\"bossHp\":10,\"bossNameKey\":\"boss\",\"timeLimitSeconds\":5}]}");
            try
            {
                var service = new ConfigService(new SampleAssetService(manifest));
                service.Register(ConfigManifest.PreviewsLocation, RewardPreviewTable.Parse);
                service.Register(ConfigManifest.LevelsLocation, LevelConfigTable.Parse);
                service.LoadAllAsync(null, default).GetAwaiter().GetResult();
                var previous = service.Get<LevelConfigTable>();
                var previews = service.Get<RewardPreviewTable>();
                manifest.levelsJson = changed;
                var error = Assert.Throws<System.ArgumentException>(() => service.LoadAllAsync(null, default).GetAwaiter().GetResult());
                StringAssert.Contains("LevelConfigTable reference", error.Message);
                Assert.AreSame(previous, service.Get<LevelConfigTable>());
                Assert.AreSame(previews, service.Get<RewardPreviewTable>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(changed);
                UnityEngine.Object.DestroyImmediate(manifest);
            }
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
            builder.Register<SampleAssetService>(Lifetime.Singleton).As<IAssetService>();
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

            var table = resolver.Resolve<IConfigService>().Get<ShopConfigTable>();
            var pack = table.FindById("coin_pack_small");
            var stale = table.FindById(pack.id);
            foreach (var difference in new[] { -1, 1 })
            {
                stale.costAmount = pack.costAmount + difference;
                Assert.AreEqual("quote_changed", shop.PurchaseQuotedAsync(stale).GetAwaiter().GetResult().Reason);
                Assert.AreEqual(20, inv.Get(ItemIds.Gem));
                Assert.AreEqual(0, inv.Get(ItemIds.Coin));
            }
            Assert.IsTrue(shop.PurchaseQuotedAsync(pack).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(20 - pack.costAmount, inv.Get(ItemIds.Gem));
            Assert.AreEqual(pack.rewardAmount, inv.Get(ItemIds.Coin));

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
        public void ProgressionModel_ExplicitImportMigratesBestWinStreakAndSurvivesRestart()
        {
            var storage = new InMemoryKeyValueStorage();
            var serializer = new JsonUtilitySerializer();
            storage.SetString("game.progression", "{\"version\":1,\"currentLevel\":4,\"highestUnlockedLevel\":4,\"winStreak\":3}");

            foreach (var firstLoad in new[] { true, false })
            {
                using var model = new ProgressionModel();
                using var save = new SaveService(storage, serializer, new EventBus(),
                    new SaveSettings { autoSaveInterval = 0, importUnscopedGuestSaves = firstLoad },
                    storage, new TestPlayerSession());
                save.Register(model);
                save.LoadAll();
                Assert.AreEqual(4, model.CurrentLevel.CurrentValue);
                Assert.AreEqual(3, model.WinStreak.CurrentValue);
                Assert.AreEqual(3, model.BestWinStreak);
                if (firstLoad) storage.SetString(model.SaveKey, "unrelated");
            }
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
            public InMemoryKeyValueStorage CopySnapshot()
            {
                var copy = new InMemoryKeyValueStorage();
                foreach (var pair in _strings) copy.SetString(pair.Key, pair.Value);
                return copy;
            }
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
