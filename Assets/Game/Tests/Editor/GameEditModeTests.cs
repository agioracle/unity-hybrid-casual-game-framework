using System;
using System.Collections.Generic;
using System.IO;
using Game.Bootstrap;
using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using NUnit.Framework;
using UnityEditor;
using VContainer;

namespace Game.Tests
{
    /// <summary>EditMode unit tests for Tier 3 concrete game slices (<c>Game.Core</c>, <c>Game.Gameplay</c>, <c>Game.Features</c>).</summary>
    public sealed class GameEditModeTests
    {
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

                Assert.IsTrue(hero.TryUpgrade(economy));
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
            Assert.AreEqual(85, levels.GetLevel(1).bossHp);
            Assert.AreEqual("boss.titan", levels.GetLevel(5).bossNameKey);
            Assert.Greater(levels.GetLevel(10).bossHp, levels.GetLevel(5).bossHp);

            var shop = configs.Get<ShopConfigTable>();
            Assert.AreEqual(3, shop.offers.Length);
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

            Assert.IsTrue(shop.TryPurchaseOfferAsync("coin_pack_small").GetAwaiter().GetResult());
            Assert.AreEqual(10, inv.Get(ItemIds.Gem));
            Assert.AreEqual(200, inv.Get(ItemIds.Coin));

            Assert.IsFalse(monetization.HasNoAds.CurrentValue);
            Assert.IsTrue(shop.TryPurchaseOfferAsync("remove_ads").GetAwaiter().GetResult());
            Assert.IsTrue(monetization.HasNoAds.CurrentValue);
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

        private sealed class InMemoryKeyValueStorage : IKeyValueStorage
        {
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
    }
}
