using System.Collections.Generic;
using VContainer;
using VContainer.Unity;

namespace HCGF.Core.Commands
{
    /// <summary>Opt-in command/interceptor dispatch. Undo and presentation queues need no installer.</summary>
    public sealed class CommandBusInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.Register<ICommandBus>(r => new CommandBus(
                t => r.TryResolve(t, out var handler) ? handler : null,
                r.Resolve<IEnumerable<ICommandInterceptor>>()), Lifetime.Scoped);
        }
    }
}
