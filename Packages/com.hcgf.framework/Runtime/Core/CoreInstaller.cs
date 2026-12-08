using HCGF.Core.Modules;
using HCGF.Core.Events;
using HCGF.Core.FSM;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Core
{
    /// <summary>Registers the always-on core services: event bus, game state machine, app lifecycle.</summary>
    public sealed class CoreInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.core", new[] { typeof(HCGF.Core.Events.IEventBus), typeof(HCGF.Core.ITimeService) });
            builder.Register<EventBus>(Lifetime.Singleton).As<IEventBus>();
            builder.Register<SystemTimeService>(Lifetime.Singleton).As<ITimeService>();
            builder.RegisterEntryPoint<TimerService>();
            // RegisterEntryPoint exposes all implemented interfaces (ITickable, IGameStateMachine, IDisposable).
            builder.Register<GameStateRegistry>(Lifetime.Singleton);
            builder.RegisterEntryPoint<GameStateMachine>().AsSelf();
            builder.Register<ShutdownCoordinator>(Lifetime.Singleton).As<IShutdownCoordinator>();
            builder.Register(r => new ShutdownStep("hcgf.fsm", 1000,
                r.Resolve<GameStateMachine>().StopAccepting, r.Resolve<GameStateMachine>().DrainAsync), Lifetime.Transient);
            builder.RegisterEntryPoint<ApplicationLifecycle>();
        }
    }
}
