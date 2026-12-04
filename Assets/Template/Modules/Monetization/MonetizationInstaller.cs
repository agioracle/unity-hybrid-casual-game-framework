using HCGF.Save;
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
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<MonetizationModel>();
            builder.Register<MonetizationService>(Lifetime.Singleton).As<IMonetizationService>().AsSelf();
        }
    }
}
