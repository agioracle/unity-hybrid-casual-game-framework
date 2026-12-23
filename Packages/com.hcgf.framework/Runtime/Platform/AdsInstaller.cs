using HCGF.Core.Modules;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform
{
    /// <summary>Optional ad facade and its own boot step. Platform initialization never initializes purchases.</summary>
    public sealed class AdsInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            if (builder.Exists(typeof(IAdsService), true))
                throw new InvalidOperationException("Ads already installed. Use installAds: false for a custom IAdsService.");
            builder.RegisterModule("hcgf.ads", new[] { typeof(IAdsService), typeof(IAdProvider) },
                new[] { typeof(HCGF.Core.Events.IEventBus), typeof(IAnalyticsService), typeof(PlatformSettings) });
            if (!builder.Exists(typeof(IAdProvider), true))
                builder.Register<MockAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            builder.Register(r => new AdsService(r.Resolve<IAdProvider>(), r.Resolve<HCGF.Core.Events.IEventBus>(),
                r.Resolve<IAnalyticsService>(), r.Resolve<PlatformSettings>(), requireInitialization: true), Lifetime.Singleton).AsSelf().As<IAdsService>();
            builder.Register<IAdsReadiness>(r => r.Resolve<IAdsService>() as IAdsReadiness ?? new MissingProbe(), Lifetime.Singleton);
            builder.Register(r =>
            {
                var ads = r.Resolve<IAdsService>() as AdsService;
                return new ShutdownStep("hcgf.ads", 1030, () => ads?.StopAccepting(),
                    () => ads?.DrainAsync() ?? UniTask.CompletedTask);
            }, Lifetime.Transient);
            builder.Register<AdsBootStep>(Lifetime.Singleton).As<IBootStep>();
        }

        // Keep direct probe injection compatible even when a later facade has no inspection API.
        private sealed class MissingProbe : IAdsReadiness
        {
            public CapabilityReadiness GetRewardedReadiness(string placement)
                => new CapabilityReadiness(CapabilityState.Unavailable, "readiness_unknown");
        }
    }

    internal sealed class AdsBootStep : IBootStep
    {
        private readonly IAdsService _service;
        [UnityEngine.Scripting.Preserve]
        public AdsBootStep(IAdsService service) => _service = service;
        public int Order => BootOrder.Platform + 1;
        public string Description => "Initializing ads";
        public float Weight => 0.2f;
        public bool Retryable => false;
        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            if (_service is AdsService ads) await ads.InitializeAsync(cancellationToken);
            progress?.Report(1f);
        }
    }
}
