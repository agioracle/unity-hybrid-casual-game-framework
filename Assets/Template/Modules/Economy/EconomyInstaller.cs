using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Economy
{
    public sealed class EconomyInstaller : IInstaller
    {
        private readonly EconomySettings _settings;

        public EconomyInstaller(EconomySettings settings = null) => _settings = settings ?? new EconomySettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<InventoryModel>();
            builder.Register<EconomyService>(Lifetime.Singleton).As<IEconomyService>().AsSelf();
            builder.RegisterEntryPoint<ResourceRegenTicker>();
        }
    }
}
