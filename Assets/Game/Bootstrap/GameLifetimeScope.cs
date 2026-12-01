using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Home;
using Game.Features.Result;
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

namespace Game.Bootstrap
{
    /// <summary>
    /// Root VContainer composition root for the concrete game, attached to the single <c>Boot.unity</c> scene.
    /// Demonstrates wiring Tier 1 Framework, all 5 Tier 2 Template Feature Kits, and Tier 3 vertical feature slices.
    /// </summary>
    public sealed class GameLifetimeScope : FrameworkLifetimeScope
    {
        [SerializeField] private ConfigManifest configManifest;

        private ConfigManifest Manifest => configManifest != null
            ? configManifest
            : (configManifest = ScriptableObject.CreateInstance<ConfigManifest>());

        protected override bool RegisterCustomAssetBackend(IContainerBuilder builder, AssetSettings assetSettings)
        {
            // Register ConfigManifest early so ProceduralSampleAssetService and GameConfigBootStep share it.
            builder.RegisterInstance(Manifest);

            // Starter fallback so Boot.unity runs out-of-the-box without pre-authored binary prefabs or audio files.
            // Remove this override once real prefabs/audio under Assets/Game/Bundles/ are built with YooAsset.
            builder.Register<ProceduralSampleAssetService>(Lifetime.Singleton).As<IAssetService>();
            return true;
        }

        protected override void ConfigureGame(IContainerBuilder builder)
        {
            // 1. Modular Template Feature Kits
            new EconomyInstaller().Install(builder);
            new MonetizationInstaller().Install(builder);
            new LiveOpsInstaller().Install(builder);
            new TemplateUIInstaller().Install(builder);
            new DebugToolsInstaller().Install(builder);

            // 2. Game Config & Localization Boot Step (runs before ConfigBootStep)
            builder.Register<GameConfigBootStep>(Lifetime.Singleton).As<IBootStep>();

            // 3. Concrete Game Models & Feature Services
            builder.RegisterSaveable<HeroUpgradeModel>();
            builder.Register<IHeroCombatStats>(r => r.Resolve<HeroUpgradeModel>(), Lifetime.Singleton);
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

            // 5. Macro Flow States
            builder.RegisterState<HomeState>();
            builder.RegisterState<GameplayState>();
            builder.RegisterState<ResultState>();

            // 6. Boot Handoff
            builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
        }
    }
}
