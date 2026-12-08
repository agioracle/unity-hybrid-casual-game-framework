using HCGF.Core.Modules;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform
{
    /// <summary>
    /// Installs default platform services (Editor / Android / iOS / standard WebGL).
    /// Specialized platform installers (<c>WeChatPlatformInstaller</c>, <c>DouyinPlatformInstaller</c>)
    /// can be installed *after* or *instead of* this installer: in VContainer, the last registration for an
    /// interface wins when resolving singletons, or use <see cref="PlatformInstaller"/> as the base fallback.
    /// </summary>
    public sealed class PlatformInstaller : IInstaller
    {
        private readonly PlatformSettings _settings;
        private readonly bool _installAds;

        public PlatformInstaller(PlatformSettings settings, bool installAds = true) { _settings = settings ?? new PlatformSettings(); _installAds = installAds; }

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.platform", new[] { typeof(IPlatformService), typeof(HCGF.Core.Storage.IKeyValueStorage) }, new[] { typeof(HCGF.Core.Events.IEventBus) });
            builder.RegisterInstance(_settings);
            builder.Register<PlayerPrefsStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<AppPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            if (_installAds) new AdsInstaller().Install(builder);
            builder.Register<DefaultHapticsService>(Lifetime.Singleton).As<IHapticsService>();
            builder.Register<DebugAnalyticsService>(Lifetime.Singleton).As<IAnalyticsService>();
            builder.Register<NullGameRecorderService>(Lifetime.Singleton).As<IGameRecorderService>();
            builder.Register<NullSidebarService>(Lifetime.Singleton).As<ISidebarService>();
            builder.Register<PlatformBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    [UnityEngine.Scripting.Preserve]
    internal sealed class PlatformBootStep : IBootStep
    {
        private readonly IPlatformService _platform;

        [UnityEngine.Scripting.Preserve]
        public PlatformBootStep(IPlatformService platform)
        {
            _platform = platform;
        }

        public int Order => BootOrder.Platform;
        public string Description => "Initializing platform SDK";
        public float Weight => 1f;
        public bool Retryable => false;

        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            await _platform.InitializeAsync(cancellationToken);
            progress?.Report(1f);
        }
    }
}
