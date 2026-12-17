using HCGF.Core.Modules;
using HCGF.Save;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Config;
using HCGF.Platform;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Monetization
{
    /// <summary>Installs policy-free IAA/IAP monetization state and fulfillment service.</summary>
    public sealed class MonetizationInstaller : IInstaller
    {
        private readonly MonetizationSettings _settings;

        public MonetizationInstaller(MonetizationSettings settings = null) => _settings = settings ?? new MonetizationSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.template.monetization", new[] { typeof(IMonetizationService) },
                new[] { typeof(ISaveService), typeof(IAdsService), typeof(IPlayerSession), typeof(IAdRewardHistory), typeof(IAdSuppressionPolicy),
                    typeof(IEventBus), typeof(IAnalyticsService), typeof(ITimeService) });
            builder.RegisterInstance(_settings);
            new MonetizationStateInstaller(new EntitlementSettings { noAdsEntitlementId = _settings.noAdsEntitlementId }).Install(builder);
            builder.Register(r => new MonetizationService(r.Resolve<IAdsService>(),
                r.TryResolve<IPurchaseService>(out var purchases) ? purchases : null, r.Resolve<IPlayerSession>(),
                r.Resolve<IAdRewardHistory>(), r.Resolve<IAdSuppressionPolicy>(), _settings,
                r.TryResolve<IRemoteConfigService>(out var remote) ? remote : null, r.Resolve<IEventBus>(),
                r.Resolve<IAnalyticsService>(), r.Resolve<ISaveService>(), r.Resolve<ITimeService>()), Lifetime.Singleton)
                .As<IMonetizationService>().AsSelf();
            builder.Register(r => new ShutdownStep("hcgf.monetization", 1020, r.Resolve<MonetizationService>().StopAccepting,
                r.Resolve<MonetizationService>().DrainAsync), Lifetime.Transient);
        }
    }
}
