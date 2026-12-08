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
            builder.RegisterModule("hcgf.ads", new[] { typeof(IAdsService), typeof(IAdProvider) }, new[] { typeof(HCGF.Core.Events.IEventBus), typeof(IAnalyticsService) });
            if (builder.Exists(typeof(IAdsService))) throw new InvalidOperationException("Ads already installed.");
            builder.Register<MockAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            builder.Register(r => new AdsService(r.Resolve<IAdProvider>(), r.Resolve<HCGF.Core.Events.IEventBus>(),
                r.Resolve<IAnalyticsService>(), r.Resolve<PlatformSettings>(), requireInitialization: true), Lifetime.Singleton).AsSelf().As<IAdsService>().As<IAdsReadiness>();
            builder.Register(r => new ShutdownStep("hcgf.ads", 1030, r.Resolve<AdsService>().StopAccepting, r.Resolve<AdsService>().DrainAsync), Lifetime.Transient);
            builder.Register<AdsBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }
    internal sealed class AdsBootStep : IBootStep
    {
        private readonly IAdProvider _provider;
        private readonly AdsService _service;
        [UnityEngine.Scripting.Preserve]
        public AdsBootStep(IAdProvider provider, AdsService service) { _provider = provider; _service = service; }
        public int Order => BootOrder.Platform + 1;
        public string Description => "Initializing ads";
        public float Weight => 0.2f;
        public bool Retryable => false;
        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            try { await _provider.InitializeAsync(cancellationToken); _service.CompleteInitialization(true); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { _service.CompleteInitialization(false); Log.Warning("Ads", "Ad initialization failed; local gameplay remains available."); }
            progress?.Report(1f);
        }
    }
}
