using System.Collections.Generic;
using HCGF.Core.Commands;
using HCGF.Core.Events;
using HCGF.Core.FSM;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Core
{
    /// <summary>Registers the always-on core services: event bus, command bus, game state machine, app lifecycle.</summary>
    public sealed class CoreInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.Register<EventBus>(Lifetime.Singleton).As<IEventBus>();
            builder.Register<SystemTimeService>(Lifetime.Singleton).As<ITimeService>();
            builder.RegisterEntryPoint<TimerService>();
            // Optional CQRS bus kept lightweight (no default generic logging interceptor to avoid IL2CPP generic bloat).
            builder.Register<ICommandBus>(
                r => new CommandBus(
                    t => r.TryResolve(t, out var handler) ? handler : null,
                    r.Resolve<IEnumerable<ICommandInterceptor>>()),
                Lifetime.Scoped);
            // RegisterEntryPoint exposes all implemented interfaces (ITickable, IGameStateMachine, IDisposable).
            builder.Register<GameStateRegistry>(Lifetime.Singleton);
            builder.RegisterEntryPoint<GameStateMachine>();
            builder.RegisterEntryPoint<ApplicationLifecycle>();
        }
    }
}
