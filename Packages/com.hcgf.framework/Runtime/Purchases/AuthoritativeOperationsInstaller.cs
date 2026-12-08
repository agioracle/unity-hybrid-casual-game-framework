using HCGF.Core.Modules;
using System;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Purchases
{
    public sealed class AuthoritativeOperationsInstaller : IInstaller
    {
        private readonly IAuthoritativeTransport _transport;
        public AuthoritativeOperationsInstaller(IAuthoritativeTransport transport) => _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.authority", new[] { typeof(AuthoritativeOperations) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.Identity.IPlayerSession), typeof(IPurchaseFulfillmentPlanner) });
            builder.RegisterInstance<IAuthoritativeTransport>(_transport);
            builder.Register<AuthoritativeOperations>(Lifetime.Singleton);
            builder.Register(r => new ShutdownStep("hcgf.authority", 1010, r.Resolve<AuthoritativeOperations>().StopAccepting,
                r.Resolve<AuthoritativeOperations>().DrainAsync), Lifetime.Transient);
        }
    }
}
