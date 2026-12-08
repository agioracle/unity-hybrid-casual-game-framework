using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.DebugTools
{
    /// <summary>
    /// Installs the extensible GM / FPS / Memory debug overlay in Editor and Development Builds.
    /// In Release / Mini-Game production builds, registers a zero-overhead no-op <see cref="IDebugCommandRegistry"/>.
    /// </summary>
    public sealed class DebugToolsInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.template.debug", new[] { typeof(IDebugCommandRegistry) });
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            builder.Register<DebugCommandRegistry>(Lifetime.Singleton).As<IDebugCommandRegistry>().AsSelf();
            builder.RegisterEntryPoint<GMDebugOverlay>();
#else
            builder.Register<NullDebugCommandRegistry>(Lifetime.Singleton).As<IDebugCommandRegistry>();
#endif
        }
    }
}
