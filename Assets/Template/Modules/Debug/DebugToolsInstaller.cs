using VContainer;
using VContainer.Unity;

namespace HCGF.Template.DebugTools
{
    /// <summary>
    /// Installs the in-game GM / FPS / Memory debug overlay ONLY in Editor and Development Builds.
    /// Compiles to a zero-overhead no-op in Release / Mini-Game production builds.
    /// </summary>
    public sealed class DebugToolsInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            builder.RegisterEntryPoint<GMDebugOverlay>();
#endif
        }
    }
}
