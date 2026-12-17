using Game.Core;
using Game.Core.Configs;
using Game.Features.Home;
using Game.Features.Result;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Lifecycle;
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

        [System.Serializable]
        private struct StarterPrefab
        {
            public string address;
            public GameObject prefab;
        }

        [SerializeField, Tooltip("Exact addresses for local prefab assets. Only used by the starter backend.")]
        private StarterPrefab[] starterPrefabs = System.Array.Empty<StarterPrefab>();

        private ConfigManifest Manifest => configManifest != null
            ? configManifest
            : (configManifest = ScriptableObject.CreateInstance<ConfigManifest>());

        protected override bool RegisterCustomAssetBackend(IContainerBuilder builder, AssetSettings assetSettings)
        {
            builder.Register(_ =>
            {
                var service = new SampleAssetService(Manifest);
                foreach (var binding in starterPrefabs) service.BindPrefab(binding.address, binding.prefab);
                return service;
            }, Lifetime.Singleton).As<IAssetService>();
            return true;
        }

#if UNITY_EDITOR
        private bool _sandbox;
        protected override string SessionGameId => _sandbox ? "hcgf.showcase.sandbox" : base.SessionGameId;

        protected override void InstallFrameworkModules(IContainerBuilder builder)
        {
            // Editor registration previews must not consume the next sandbox launch.
            _sandbox = Application.isPlaying && UnityEditor.SessionState.GetBool("HCGF.Showcase.Sandbox", false);
            if (_sandbox) UnityEditor.SessionState.EraseBool("HCGF.Showcase.Sandbox");
            base.InstallFrameworkModules(builder);
        }
#endif

        protected override void InstallConfiguration(IContainerBuilder builder)
        {
            new LocalConfigInstaller().Install(builder);
            // The sample applies experiment overrides from the debug menu, without a startup fetch.
            new RemoteConfigInstaller().Install(builder);
        }

        protected override void ConfigureGame(IContainerBuilder builder)
        {
#if UNITY_EDITOR
            StarterDiagnostics.Observe(builder);
#endif
            new GameEconomyInstaller().Install(builder);
            new TemplateUIInstaller(new TemplateUISettings { customFont = uiFont }).Install(builder);
            new DebugToolsInstaller().Install(builder);
            GameConfigBootStep.Register(builder, Manifest);
            new GameFeatureInstaller().Install(builder);
#if UNITY_EDITOR
            if (_sandbox)
            {
                new DevelopmentAccountInstaller().Install(builder);
                new DevelopmentStoreInstaller().Install(builder);
            }
#endif
            new GameUIInstaller().Install(builder);

            builder.Register<GameFlowNavigator>(Lifetime.Singleton).As<IGameFlowNavigator>();
            builder.RegisterState<HomeState>();
            builder.RegisterState<GameplayState>();
            builder.RegisterState<ResultState>();

            builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
        }
    }
}
