using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.UI
{
    /// <summary>Installs customizable Toast and pooled flying-reward feedback services.</summary>
    public sealed class TemplateUIInstaller : IInstaller
    {
        private readonly TemplateUISettings _settings;

        public TemplateUIInstaller(TemplateUISettings settings = null) => _settings = settings ?? new TemplateUISettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.template.ui", new[] { typeof(IToastService), typeof(IFlyingRewardService) }, new[] { typeof(HCGF.UI.UIRoot) });
            builder.RegisterInstance(_settings);
            builder.Register<ToastService>(Lifetime.Singleton).As<IToastService>();
            builder.RegisterEntryPoint<FlyingRewardService>().As<IFlyingRewardService>();
        }
    }
}
