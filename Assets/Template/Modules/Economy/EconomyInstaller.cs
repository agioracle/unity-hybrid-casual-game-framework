using HCGF.Core.Modules;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Economy
{
    /// <summary>Installs string-ID inventory, atomic economy service, and periodic resource regeneration.</summary>
    public sealed class EconomyInstaller : IInstaller
    {
        private readonly EconomySettings _settings;

        public EconomyInstaller(EconomySettings settings = null) => _settings = settings ?? new EconomySettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.template.economy", new[] { typeof(IEconomyService) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.ITimeService), typeof(HCGF.Core.Events.IEventBus) });
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<InventoryModel>();
            builder.Register<EconomyService>(Lifetime.Singleton).As<IEconomyService>().AsSelf();
            builder.RegisterEntryPoint<ResourceRegenTicker>();
        }
    }
}
