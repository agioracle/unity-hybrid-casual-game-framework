using HCGF.Core.FSM;
using VContainer;

namespace HCGF.Core
{
    /// <summary>Container-registration helpers that keep game installers short and intention-revealing.</summary>
    public static class ContainerBuilderExtensions
    {
        /// <summary>
        /// Registers a handler class in the given lifetime (Singleton for global handlers, Scoped for scene-local handlers)
        /// and exposes every handler interface it implements (<c>ICommandHandler&lt;A&gt;</c>, <c>ICommandHandler&lt;B, bool&gt;</c>, ...).
        /// </summary>
        public static void RegisterCommandHandlers<THandler>(this IContainerBuilder builder, Lifetime lifetime = Lifetime.Singleton)
        {
            builder.Register<THandler>(lifetime).AsImplementedInterfaces().AsSelf();
        }

        /// <summary>Registers a game-flow state. States are singletons so they can keep cheap per-flow caches.</summary>
        public static void RegisterState<TState>(this IContainerBuilder builder) where TState : class, IExitableState
        {
            builder.Register<TState>(Lifetime.Singleton).AsSelf();
            builder.RegisterBuildCallback(r => r.Resolve<GameStateRegistry>().Register(() => r.Resolve<TState>()));
        }
    }
}
