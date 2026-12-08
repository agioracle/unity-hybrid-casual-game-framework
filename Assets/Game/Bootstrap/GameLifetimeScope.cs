using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Home;
using Game.Features.LiveOps;
using Game.Features.Progression;
using Game.Features.Result;
using Game.Features.Settings;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    /// <summary>
    /// Lightweight shared holder enabling <see cref="EconomySettings.maxCapacityProvider"/> to reflect
    /// NoAds VIP bonus (+20 Max Energy) without introducing cross-kit DI cycles or <see cref="IObjectResolver"/> lookups.
    /// </summary>
    public sealed class DynamicEnergyCapState
    {
        public bool HasNoAdsBonus;
    }

    /// <summary>
    /// Root VContainer composition root for the concrete game, attached to the single <c>Boot.unity</c> scene.
    /// Demonstrates wiring Tier 1 Framework, decoupled Tier 2 Template Feature Kits, and Tier 3 vertical feature slices.
    /// </summary>
    public sealed class GameLifetimeScope : FrameworkLifetimeScope
    {
        [SerializeField] private ConfigManifest configManifest;
        [SerializeField] private Font uiFont;

        private ConfigManifest Manifest => configManifest != null
            ? configManifest
            : (configManifest = ScriptableObject.CreateInstance<ConfigManifest>());

        private Font UIFont
        {
            get
            {
#if UNITY_EDITOR
                if (uiFont == null)
                    uiFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(ProceduralSampleAssetService.DefaultFontAssetPath);
#endif
                return uiFont;
            }
        }

        protected override bool RegisterCustomAssetBackend(IContainerBuilder builder, AssetSettings assetSettings)
        {
            // Register ConfigManifest early so ProceduralSampleAssetService and GameConfigBootStep share it.
            builder.RegisterInstance(Manifest);

            // Starter fallback so Boot.unity runs out-of-the-box without pre-authored binary prefabs or audio files.
            // Remove this override once real prefabs/audio under Assets/Game/Shared/Prefabs/ and Assets/Game/Features/<Name>/Prefabs/ are built with YooAsset.
            builder.Register(_ =>
            {
                var service = new ProceduralSampleAssetService(Manifest);
                service.SetDefaultFont(UIFont);
                return service;
            }, Lifetime.Singleton).As<IAssetService>();
            return true;
        }

        protected override void ConfigureGame(IContainerBuilder builder)
        {
            // 1. Modular, Policy-Free Template Feature Kits (each independently installable)
            var energyCapState = new DynamicEnergyCapState();
            builder.RegisterInstance(energyCapState);
            new EconomyInstaller(new EconomySettings
            {
                maxCapacityProvider = itemId => itemId == ItemIds.Energy && energyCapState.HasNoAdsBonus ? 50L : 0L,
            }).Install(builder);
            new MonetizationInstaller().Install(builder);
            new CheckInInstaller(new CheckInSettings
            {
                cycleDays = 7,
                loopAfterComplete = true,

            }).Install(builder);
            new QuestInstaller(new QuestSettings
            {

                dailyQuests = new[]
                {
                    new QuestDefinition { id = "win_levels", target = 2 },
                    new QuestDefinition { id = "spend_coins", target = 40 },
                    new QuestDefinition { id = "watch_ad", target = 1 },
                },
            }).Install(builder);
            new TemplateUIInstaller(new TemplateUISettings
            {
                customFont = UIFont,
            }).Install(builder);
            new DebugToolsInstaller().Install(builder);

            // 2. Game Config & Localization Boot Step (runs before ConfigBootStep)
            builder.Register<GameConfigBootStep>(Lifetime.Singleton).As<IBootStep>();

            // 3. Concrete Game Models & Feature Services
            builder.RegisterSaveable<ProgressionModel>();
            builder.Register<IPlayerProgression>(r => r.Resolve<ProgressionModel>(), Lifetime.Singleton);
            builder.Register<ProgressionService>(Lifetime.Singleton).As<IProgressionService>();
            builder.Register<ResultRewardService>(Lifetime.Singleton).As<IResultRewardService>();
            builder.RegisterSaveable<SidebarRewardModel>();
            builder.Register<GameLiveOpsCoordinator>(Lifetime.Singleton).AsSelf().As<IGameLiveOpsService>();

            builder.RegisterSaveable<HeroUpgradeModel>();
            builder.Register<IHeroCombatStats>(r => r.Resolve<HeroUpgradeModel>(), Lifetime.Singleton);
            builder.Register<HeroUpgradeService>(Lifetime.Singleton).As<IHeroUpgradeService>();
            builder.Register<CombatSession>(Lifetime.Singleton);
            builder.Register<ShopService>(Lifetime.Singleton).As<IShopService>();
            builder.Register<GameFlowNavigator>(Lifetime.Singleton).As<IGameFlowNavigator>();

            // 4. MVP UI Windows
            builder.RegisterWindow<HomePresenter>(new UIWindowConfig("UI/HomeView", UILayer.Screen)
            {
                CacheOnClose = true,
                Fullscreen = true,
                CloseOnBack = false,
            });
            builder.RegisterWindow<GameplayHudPresenter>(new UIWindowConfig("UI/GameplayHudView", UILayer.Screen)
            {
                CacheOnClose = true,
                Fullscreen = true,
                CloseOnBack = false,
            });
            builder.RegisterWindow<GameplayPausePopupPresenter>(new UIWindowConfig("UI/GameplayPausePopupView", UILayer.Popup)
            {
                CacheOnClose = true,
                Fullscreen = false,
                CloseOnBack = true,
            });
            builder.RegisterWindow<ResultPopupPresenter>(new UIWindowConfig("UI/ResultPopupView", UILayer.Popup)
            {
                CacheOnClose = false,
                Fullscreen = false,
                CloseOnBack = false,
            });
            builder.RegisterWindow<ShopPopupPresenter>(new UIWindowConfig("UI/ShopPopupView", UILayer.Popup)
            {
                CacheOnClose = false,
                Fullscreen = false,
                CloseOnBack = true,
            });
            builder.RegisterWindow<SettingsPopupPresenter>(new UIWindowConfig("UI/SettingsPopupView", UILayer.Popup)
            {
                CacheOnClose = true,
                Fullscreen = false,
                CloseOnBack = true,
            });
            builder.RegisterWindow<CheckInPopupPresenter>(new UIWindowConfig("UI/CheckInPopupView", UILayer.Popup)
            {
                CacheOnClose = false,
                Fullscreen = false,
                CloseOnBack = true,
            });
            builder.RegisterWindow<QuestPopupPresenter>(new UIWindowConfig("UI/QuestPopupView", UILayer.Popup)
            {
                CacheOnClose = false,
                Fullscreen = false,
                CloseOnBack = true,
            });

            // 5. Macro Flow States
            builder.RegisterState<HomeState>();
            builder.RegisterState<GameplayState>();
            builder.RegisterState<ResultState>();

            // 6. Boot Handoff
            builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
        }
    }
}
