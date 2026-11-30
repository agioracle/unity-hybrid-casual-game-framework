using HCGF.Assets;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core;
using HCGF.Network;
using HCGF.Platform;
using HCGF.Save;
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
    public abstract class FrameworkLifetimeScope : LifetimeScope
    {
        [SerializeField] private FrameworkSettings settings;

        protected FrameworkSettings Settings => settings != null ? settings : (settings = ScriptableObject.CreateInstance<FrameworkSettings>());

        protected override void Awake()
        {
            DontDestroyOnLoad(gameObject);
            base.Awake();
        }

        protected sealed override void Configure(IContainerBuilder builder)
        {
            var cfg = Settings;
            builder.RegisterInstance(cfg);

            // 1. Core (EventBus, Scoped CommandBus, FSM, TimeService, TimerService, AppLifecycle)
            new CoreInstaller().Install(builder);

            // 2. Platform defaults + conditional mini-game adapter overrides
            new PlatformInstaller(cfg.platform).Install(builder);
            InstallPlatformOverrides(builder, cfg.platform);

            // 3. Network, Assets (+MemoryPressure/Preload/Pool), Config (+RemoteConfig/Loc), Save, Audio, UI (+RedDot/PopupQueue)
            new NetworkInstaller(cfg.network).Install(builder);
            InstallAssets(builder, cfg.assets);
            new ConfigInstaller().Install(builder);
            new SaveInstaller(cfg.save).Install(builder);
            new AudioInstaller().Install(builder);
            new UIInstaller(cfg.ui).Install(builder);

            // Wire default low-memory responders (inactive pool trim + SFX cache + platform GC) without cross-module coupling.
            builder.RegisterBuildCallback(r =>
            {
                if (r.TryResolve<IMemoryPressureService>(out var mem))
                {
                    if (r.TryResolve<IGameObjectPool>(out var pool)) mem.Register(new ActionMemoryReleasable(_ => pool.TrimInactive()));
                    if (r.TryResolve<IAudioService>(out var audio)) mem.Register(new ActionMemoryReleasable(_ => audio.ReleaseSfxCache()));
                    if (r.TryResolve<IPlatformService>(out var plat)) mem.Register(new ActionMemoryReleasable(_ => plat.TriggerGC()));
                }
            });

            // 4. Game Template kits + concrete game registrations
            ConfigureGame(builder);

            // Fail fast with an actionable remediation guide if the developer forgot to register IGameEntry.
            builder.RegisterBuildCallback(r =>
            {
                if (!r.TryResolve<HCGF.Core.Lifecycle.IGameEntry>(out _))
                {
                    throw new System.InvalidOperationException(
                        $"{BootPipeline.MissingGameEntryMessage} (Scope: {GetType().Name})");
                }
            });

            // 5. Boot pipeline entry point
            builder.RegisterEntryPoint<BootPipeline>();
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
        protected abstract void ConfigureGame(IContainerBuilder builder);

        private sealed class ActionMemoryReleasable : IMemoryReleasable
        {
            private readonly System.Action<int> _action;
            public ActionMemoryReleasable(System.Action<int> action) => _action = action;
            public void ReleaseMemory(int level) => _action(level);
        }
    }
}
