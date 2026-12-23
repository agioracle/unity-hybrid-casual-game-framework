using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Progression;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Monetization;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    internal sealed class GameFeatureInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterSaveable<ProgressionModel>();
            builder.RegisterSaveable<ResultAdDispatchModel>();
            builder.Register<IPlayerProgression>(r => r.Resolve<ProgressionModel>(), Lifetime.Singleton);
            builder.Register<ProgressionService>(Lifetime.Singleton).As<IProgressionService>().As<ILevelAdmission>();
            builder.Register<ResultDecisions>(Lifetime.Singleton).AsSelf().As<IResultDecisions>();
            builder.Register<ResultRewardService>(Lifetime.Singleton).AsSelf().As<IResultRewardService>();
            builder.RegisterBuildCallback(r =>
            {
                var tables = r.Resolve<IConfigService>();
                var remote = r.Resolve<IRemoteConfigService>();
                var platform = r.Resolve<IPlatformService>();
                var time = r.Resolve<ITimeService>();
                var progress = r.Resolve<ProgressionModel>();
                progress.BindDispatches(r.Resolve<ResultAdDispatchModel>());
                progress.BindAdPolicy(r.Resolve<IPlayerSession>(), r.Resolve<ISaveService>(), () =>
                {
                    tables.TryGet<ResultAdTable>(out var rules);
                    return ResultAdPolicy.Resolve(rules?.FindByKey("default")?.multiplier,
                        rules?.FindByKey(platform.Kind.ToString())?.multiplier, ResultAdPolicy.ReadOverride(remote), time.UtcNowSeconds);
                });
                var settings = r.Resolve<MonetizationSettings>();
                settings.interstitialGate = r.Resolve<ResultRewardService>().AllowsInterstitial;
                settings.captureAdGuard = r.Resolve<ResultDecisions>().CaptureAdGuard;
            });
            builder.RegisterSaveable<SidebarRewardModel>();
            builder.Register<GameLiveOpsCoordinator>(Lifetime.Singleton).AsSelf().As<IGameLiveOpsService>();

            builder.RegisterSaveable<HeroUpgradeModel>();
            builder.Register<IHeroCombatStats>(r => r.Resolve<HeroUpgradeModel>(), Lifetime.Singleton);
            builder.Register<HeroUpgradeService>(Lifetime.Singleton).As<IHeroUpgradeService>();
            builder.Register<CombatSession>(Lifetime.Singleton);
            builder.Register<ShopService>(Lifetime.Singleton).As<IShopService>();
        }
    }
}
