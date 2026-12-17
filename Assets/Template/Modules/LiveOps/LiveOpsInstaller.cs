using HCGF.Core.Modules;
using HCGF.Save;
using VContainer;

namespace HCGF.Template.LiveOps
{
    internal static class LiveOpsInstaller
    {
        internal static void Register<TModel, TContract>(IContainerBuilder builder, string id)
            where TModel : class, ISaveable
        {
            builder.RegisterSaveable<TModel>();
            builder.RegisterModule(id, new[] { typeof(TContract) },
                new[] { typeof(ISaveService), typeof(HCGF.Core.ITimeService), typeof(HCGF.Core.Events.IEventBus) });
        }
    }
}
