using System.Collections;
using Cysharp.Threading.Tasks;
using Game.Bootstrap;
using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Home;
using Game.Features.Progression;
using Game.Features.Result;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Config;
using HCGF.Core.FSM;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer;

namespace Game.Tests.PlayMode
{
    /// <summary>
    /// End-to-end PlayMode regression test booting <c>Assets/Game/Scenes/Boot.unity</c> and exercising:
    /// BootPipeline -> Config/Localization -> Home -> Shop -> Upgrade/Quest -> Gameplay (Pool + Undo) -> Result -> Home.
    /// </summary>
    public sealed class GamePlayModeTests
    {
        [UnityTest]
        public IEnumerator BootScene_EndToEnd_FullHybridCasualLoop()
        {
            PlayerPrefs.DeleteAll();

            var loadOp = SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "Boot.unity must be registered in Build Settings.");
            while (!loadOp.isDone) yield return null;

            GameLifetimeScope scope = null;
            for (var i = 0; i < 60 && scope == null; i++)
            {
                scope = Object.FindObjectOfType<GameLifetimeScope>();
                yield return null;
            }
            Assert.IsNotNull(scope, "GameLifetimeScope was not found in Boot.unity.");

            var resolver = scope.Container;
            var ui = resolver.Resolve<IUIService>();
            var fsm = resolver.Resolve<IGameStateMachine>();
            var configs = resolver.Resolve<IConfigService>();
            var loc = resolver.Resolve<ILocalizationService>();
            var economy = resolver.Resolve<IEconomyService>();
            var inventory = resolver.Resolve<InventoryModel>();
            var monetization = resolver.Resolve<MonetizationModel>();
            var progression = resolver.Resolve<ProgressionModel>();
            var redDots = resolver.Resolve<IRedDotService>();
            var hero = resolver.Resolve<HeroUpgradeModel>();
            var session = resolver.Resolve<CombatSession>();
            var navigator = resolver.Resolve<IGameFlowNavigator>();

            // Wait until BootPipeline finishes and HomeState enters completely
            var bootDeadline = Time.realtimeSinceStartup + 5f;
            while (!(fsm.Current is HomeState && ui.IsOpen<HomePresenter>()) && Time.realtimeSinceStartup < bootDeadline)
                yield return null;

            Assert.IsTrue(configs.IsLoaded, "IConfigService should be loaded by BootPipeline.");
            Assert.AreEqual(5, configs.Get<LevelConfigTable>().levels.Length);
            Assert.IsTrue(ui.IsOpen<HomePresenter>(), "HomePresenter should be open after BootPipeline.");
            Assert.IsInstanceOf<HomeState>(fsm.Current);

            // 1. Localization live switch + CJK font verification (DouyinSansBold)
            var homeView = Object.FindObjectOfType<HomeView>();
            Assert.IsNotNull(homeView);
            Assert.IsNotNull(homeView.TitleText.font, "HomeView TitleText must have a Font assigned.");
            Assert.AreEqual("DouyinSansBold", homeView.TitleText.font.name, "Sample UI must uniformly use DouyinSansBold.");

            loc.SetLanguage("zh");
            Assert.AreEqual("史莱姆王", loc.Get("boss.slime"));
            StringAssert.Contains("第", homeView.TitleText.text);
            Assert.IsTrue(homeView.TitleText.font.HasCharacter('闯'), "DouyinSansBold must contain Chinese glyph '闯'.");
            Assert.IsTrue(homeView.TitleText.font.HasCharacter('商'), "DouyinSansBold must contain Chinese glyph '商'.");
            loc.SetLanguage("en");
            Assert.AreEqual("King Slime", loc.Get("boss.slime"));

            // 2. Open ShopPopupPresenter and purchase Coin Pack + NoAds
            var openShop = ui.OpenAsync<ShopPopupPresenter>();
            while (!openShop.Status.IsCompleted()) yield return null;
            Assert.IsTrue(ui.IsOpen<ShopPopupPresenter>());

            economy.Grant(ItemIds.Gem, 20, "test_seed");
            var shopService = resolver.Resolve<IShopService>();
            var buyCoins = shopService.TryPurchaseOfferAsync("coin_pack_small");
            while (!buyCoins.Status.IsCompleted()) yield return null;
            Assert.IsTrue(buyCoins.GetAwaiter().GetResult());

            var buyNoAds = shopService.TryPurchaseOfferAsync("remove_ads");
            while (!buyNoAds.Status.IsCompleted()) yield return null;
            Assert.IsTrue(buyNoAds.GetAwaiter().GetResult());
            Assert.IsTrue(monetization.HasNoAds.CurrentValue);

            var closeShop = ui.CloseAsync<ShopPopupPresenter>();
            while (!closeShop.Status.IsCompleted()) yield return null;
            Assert.IsFalse(ui.IsOpen<ShopPopupPresenter>());

            // 3. Upgrade Hero -> completes spend_coins quest -> red dot lights up -> claim quest
            var questBadge = homeView.QuestButton.transform.Find("QuestRedDot")?.gameObject;
            Assert.IsNotNull(questBadge);
            Assert.IsFalse(questBadge.activeSelf, "QuestRedDot should be hidden when no quests are claimable.");

            Assert.IsTrue(hero.TryUpgrade(economy));
            Assert.AreEqual(1, redDots.GetCount(GameRedDots.Quests));
            Assert.IsTrue(questBadge.activeSelf, "QuestRedDot should show when a quest becomes claimable.");
            Assert.IsTrue(resolver.Resolve<GameLiveOpsCoordinator>().TryClaimQuest("spend_coins"));
            Assert.AreEqual(0, redDots.GetCount(GameRedDots.Quests));
            Assert.IsFalse(questBadge.activeSelf, "QuestRedDot should hide after claiming all quests.");

            // 4. Enter GameplayState -> verify config-driven level + pooled floating damage + undo + victory
            var startGameplay = navigator.StartGameplayAsync();
            while (!startGameplay.Status.IsCompleted()) yield return null;
            Assert.IsInstanceOf<GameplayState>(fsm.Current);
            Assert.IsTrue(ui.IsOpen<GameplayHudPresenter>());
            Assert.AreEqual(85, session.MaxBossHp);

            var hudView = Object.FindObjectOfType<GameplayHudView>();
            Assert.IsNotNull(hudView);

            // Tap attack once, verify boss HP drops and Undo restores it
            hudView.AttackButton.onClick.Invoke();
            Assert.AreEqual(85 - hero.AttackDamage, session.BossHp.CurrentValue);
            hudView.UndoButton.onClick.Invoke();
            Assert.AreEqual(85, session.BossHp.CurrentValue);

            // Defeat boss by tapping until HP == 0
            while (session.BossHp.CurrentValue > 0)
                hudView.AttackButton.onClick.Invoke();

            // Wait for GameplayState.Tick to transition into ResultState and complete EnterAsync (including popup show transition)
            var resultDeadline = Time.realtimeSinceStartup + 5f;
            while (!(fsm.Current is ResultState && ui.IsOpen<ResultPopupPresenter>()) && Time.realtimeSinceStartup < resultDeadline)
                yield return null;

            Assert.IsInstanceOf<ResultState>(fsm.Current);
            Assert.IsTrue(ui.IsOpen<ResultPopupPresenter>());
            Assert.AreEqual(2, progression.CurrentLevel.CurrentValue);

            // 5. Return to HomeState cleanly
            var goHome = navigator.GoHomeAsync();
            while (!goHome.Status.IsCompleted()) yield return null;
            Assert.IsInstanceOf<HomeState>(fsm.Current);
            Assert.IsTrue(ui.IsOpen<HomePresenter>());

            // Cleanup persisted test data
            resolver.Resolve<ISaveService>().DeleteAll();
            Object.Destroy(scope.gameObject);
            yield return null;
        }
    }
}
