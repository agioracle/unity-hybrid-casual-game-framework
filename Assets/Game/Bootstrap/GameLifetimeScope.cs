using Game.Core;
using Game.Core.Configs;
using Game.Features.Home;
using Game.Features.Result;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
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

#if UNITY_EDITOR
        private bool _counter;

        protected override void InstallFrameworkModules(IContainerBuilder builder)
        {
            _counter = UnityEditor.SessionState.GetBool("HCGF.PlayCounterOnce", false);
            if (!_counter)
            {
                base.InstallFrameworkModules(builder);
                return;
            }
            UnityEditor.SessionState.EraseBool("HCGF.PlayCounterOnce");
            builder.Register<HCGF.Core.Storage.PlayerPrefsStorage>(Lifetime.Singleton).As<HCGF.Core.Storage.IKeyValueStorage>();
            new HCGF.Session.SessionInstaller(new HCGF.Session.SessionSettings("hcgf.counter", "Editor")).Install(builder);
            new SaveInstaller(new SaveSettings()).Install(builder);
            InstallAssets(builder, new AssetSettings());
            new UIInstaller(new UISettings()).Install(builder);
            builder.Register(_ => new SafeAreaBootStep(() => Screen.safeArea), Lifetime.Singleton)
                .As<IBootStep>().As<System.IDisposable>();
        }
#endif

        protected override void ConfigureGame(IContainerBuilder builder)
        {
#if UNITY_EDITOR
            if (_counter)
            {
                builder.RegisterSaveable<Game.Features.Counter.CounterModel>();
                builder.RegisterWindow<Game.Features.Counter.CounterPresenter>(
                    new UIWindowConfig("UI/Counter", UILayer.Screen) { Fullscreen = true, CloseOnBack = false });
                builder.Register<CounterEntry>(Lifetime.Singleton).As<IGameEntry>();
                return;
            }
#endif
            new GameEconomyInstaller().Install(builder);
            new TemplateUIInstaller(new TemplateUISettings { customFont = UIFont }).Install(builder);
            new DebugToolsInstaller().Install(builder);
            GameConfigBootStep.Register(builder, Manifest);
            new GameFeatureInstaller().Install(builder);
            new GameUIInstaller().Install(builder);

            builder.Register<GameFlowNavigator>(Lifetime.Singleton).As<IGameFlowNavigator>();
            builder.RegisterState<HomeState>();
            builder.RegisterState<GameplayState>();
            builder.RegisterState<ResultState>();

            builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
        }
    }
}
