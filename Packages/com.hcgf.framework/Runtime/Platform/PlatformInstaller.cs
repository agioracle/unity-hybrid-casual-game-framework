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

        public PlatformInstaller(PlatformSettings settings) => _settings = settings ?? new PlatformSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.Register<PlayerPrefsStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<AppPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            builder.Register<MockAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            builder.Register<AdsService>(Lifetime.Singleton).As<IAdsService>();
            builder.Register<MockIapService>(Lifetime.Singleton).As<IIapService>();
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
        private readonly IAdProvider _ads;
        private readonly IIapService _iap;

        [UnityEngine.Scripting.Preserve]
        public PlatformBootStep(IPlatformService platform, IAdProvider ads, IIapService iap)
        {
            _platform = platform;
            _ads = ads;
            _iap = iap;
        }

        public int Order => BootOrder.Platform;
        public string Description => "Initializing platform SDK";
        public float Weight => 1f;
        public bool Retryable => false;

        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            await _platform.InitializeAsync(cancellationToken);
            progress?.Report(0.5f);
            await UniTask.WhenAll(_ads.InitializeAsync(cancellationToken), _iap.InitializeAsync(cancellationToken));
            progress?.Report(1f);
        }
    }
}
