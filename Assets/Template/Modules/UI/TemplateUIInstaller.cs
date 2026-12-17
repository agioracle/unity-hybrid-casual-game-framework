using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.UI
{
    public sealed class ToastInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.template.toast", new[] { typeof(IToastService) }, new[] { typeof(HCGF.UI.UIRoot) });
            if (!builder.Exists(typeof(TemplateUISettings))) builder.RegisterInstance(new TemplateUISettings());
            builder.Register<ToastService>(Lifetime.Singleton).As<IToastService>();
        }
    }

    public sealed class FlyingRewardInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.template.flying", new[] { typeof(IFlyingRewardService) }, new[] { typeof(HCGF.UI.UIRoot) });
            if (!builder.Exists(typeof(TemplateUISettings))) builder.RegisterInstance(new TemplateUISettings());
            builder.RegisterEntryPoint<FlyingRewardService>().As<IFlyingRewardService>();
        }
    }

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
