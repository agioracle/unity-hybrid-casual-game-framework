using Game.Core;
using Game.Features.HeroUpgrade;
using Game.Features.Progression;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    internal sealed class GameFeatureInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterSaveable<ProgressionModel>();
            builder.Register<IPlayerProgression>(r => r.Resolve<ProgressionModel>(), Lifetime.Singleton);
            builder.Register<ProgressionService>(Lifetime.Singleton).As<IProgressionService>().As<ILevelAdmission>();
            builder.Register<ResultRewardService>(Lifetime.Singleton).As<IResultRewardService>();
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
