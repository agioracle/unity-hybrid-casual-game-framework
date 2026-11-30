using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Monetization
{
    public sealed class MonetizationInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterSaveable<MonetizationModel>();
            builder.Register<MonetizationService>(Lifetime.Singleton).As<IMonetizationService>().AsSelf();
            builder.RegisterEntryPoint<EconomyAnalyticsBridge>();
        }
    }
}
