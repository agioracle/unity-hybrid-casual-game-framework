using HCGF.Core.Modules;
using HCGF.Assets;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core;
using HCGF.Network;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Session;
using HCGF.UI;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Bootstrap
{
    /// <summary>
    /// Root DI container (<see cref="LifetimeScope"/>) for any HCGF game.
    /// Installs pure domain-agnostic framework services; game template feature kits and gameplay
    /// modules are composed inside <see cref="ConfigureGame"/>.
    /// </summary>
    public abstract class FrameworkLifetimeScope : MinimalFrameworkLifetimeScope
    {
        [SerializeField] private FrameworkSettings settings;

        [SerializeField, HideInInspector] private PlatformSettingsOverride platformOverride;
        private FrameworkSettings effectiveSettings;

        protected FrameworkSettings Settings
        {
            get
            {
                if (settings == null) settings = ScriptableObject.CreateInstance<FrameworkSettings>();
                if (platformOverride == null) return settings;
                if (effectiveSettings == null) effectiveSettings = platformOverride.CreateEffective(settings);
                return effectiveSettings;
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (effectiveSettings == null) return;
            if (Application.isPlaying) Destroy(effectiveSettings);
            else DestroyImmediate(effectiveSettings);
        }

        /// <summary>Stable storage namespace for this scope. Override only to isolate independent environments.</summary>
        protected virtual string SessionGameId => Settings.gameId;

#if UNITY_EDITOR
        internal string InspectedGameId => SessionGameId;

        internal void ReleaseInspectionSettings()
        {
            if (Application.isPlaying || effectiveSettings == null) return;
            DestroyImmediate(effectiveSettings);
            effectiveSettings = null;
        }
#endif

        protected override BootSettings BootConfiguration => new BootSettings(Settings.maxStepRetries, Settings.retryDelaySeconds);

        protected override void InstallFrameworkModules(IContainerBuilder builder)
        {
            var cfg = Settings;
            builder.RegisterInstance(cfg);

            // 2. Platform defaults + conditional mini-game adapter overrides
            new PlatformInstaller(cfg.platform).Install(builder);
            InstallPlatformOverrides(builder, cfg.platform);
            var sessionGameId = SessionGameId;
            builder.Register(r => new SessionSettings(sessionGameId, SessionPlatformId(r.Resolve<IPlatformService>().Kind)), Lifetime.Singleton);
            SessionInstaller.InstallWithRegisteredSettings(builder);

            // 3. Network, Assets (+MemoryPressure/Preload/Pool), Config (+RemoteConfig/Loc), Save, Audio, UI (+RedDot/PopupQueue)
            new NetworkInstaller(cfg.network).Install(builder);
            InstallAssets(builder, cfg.assets);
            InstallConfiguration(builder);
            new SaveInstaller(cfg.save).Install(builder);
            new AudioInstaller().Install(builder);
            new UIInstaller(cfg.ui).Install(builder);
            builder.Register(r => new SafeAreaBootStep(r.Resolve<IPlatformService>().GetSafeArea), Lifetime.Singleton)
                .As<HCGF.Core.Lifecycle.IBootStep>().As<System.IDisposable>();

            RegisterMemoryResponders(builder);
        }

        /// <summary>Call once when replacing the preset installation. Resolve only after ConfigureGame and overrides.</summary>
        protected static void RegisterMemoryResponders(IContainerBuilder builder)
        {
            builder.RegisterBuildCallback(r =>
            {
                if (r.TryResolve<IMemoryPressureService>(out var mem))
                {
                    if (r.TryResolve<IGameObjectPool>(out var pool)) mem.Register(new ActionMemoryReleasable(_ => pool.TrimInactive()));
                    if (r.TryResolve<IAudioService>(out var audio)) mem.Register(new ActionMemoryReleasable(_ => audio.ReleaseSfxCache()));
                    if (r.TryResolve<IPlatformService>(out var plat)) mem.SetGarbageCollector(plat.TriggerGC);
                }
            });
        }

        /// <summary>Keep the combined preset unless the game selects independent installers.</summary>
        protected virtual void InstallConfiguration(IContainerBuilder builder) => new ConfigInstaller().Install(builder);

        protected static string SessionPlatformId(PlatformKind kind)
        {
            // Stored namespace literals must survive future enum/display-name refactors.
            switch (kind)
            {
                case PlatformKind.Editor: return "Editor";
                case PlatformKind.Android: return "Android";
                case PlatformKind.iOS: return "iOS";
                case PlatformKind.WebGL: return "WebGL";
                case PlatformKind.WeChatMiniGame: return "WeChatMiniGame";
                case PlatformKind.DouyinMiniGame: return "DouyinMiniGame";
                default: throw new System.ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>Installs asset management, pooling, preload, and low-memory services.</summary>
        protected virtual void InstallAssets(IContainerBuilder builder, AssetSettings assetSettings)
        {
            var hasCustomBackend = RegisterCustomAssetBackend(builder, assetSettings);
            new AssetsInstaller(
                assetSettings,
                hasCustomBackend ? null : CreateYooParametersFactory(),
                registerDefaultBackend: !hasCustomBackend).Install(builder);
        }

        /// <summary>
        /// Override in prototypes or tests to register a custom <see cref="IAssetService"/> (returning <c>true</c>)
        /// while automatically retaining standard <see cref="IGameObjectPool"/>, <see cref="IPreloadService"/>, and <see cref="IMemoryPressureService"/>.
        /// </summary>
        protected virtual bool RegisterCustomAssetBackend(IContainerBuilder builder, AssetSettings assetSettings) => false;

        /// <summary>Override to supply WeChat/Douyin YooAsset FileSystem parameters when <c>YooAsset.MiniGame</c> is installed.</summary>
        protected virtual IYooInitParametersFactory CreateYooParametersFactory() => new DefaultYooInitParametersFactory();

        protected virtual void InstallPlatformOverrides(IContainerBuilder builder, PlatformSettings platformSettings)
        {
#if HCGF_WECHAT_MINIGAME && HCGF_WECHAT_SDK_INSTALLED
            new HCGF.Platform.WeChat.WeChatPlatformInstaller().Install(builder);
#elif HCGF_DOUYIN_MINIGAME && HCGF_DOUYIN_SDK_INSTALLED
            new HCGF.Platform.Douyin.DouyinPlatformInstaller().Install(builder);
#endif
        }

        /// <summary>Register Game Template kits, game states, windows, configs, models, and <c>IGameEntry</c> here.</summary>
        protected abstract override void ConfigureGame(IContainerBuilder builder);

        private sealed class ActionMemoryReleasable : IMemoryReleasable
        {
            private readonly System.Action<int> _action;
            public ActionMemoryReleasable(System.Action<int> action) => _action = action;
            public void ReleaseMemory(int level) => _action(level);
        }
    }
}
