using HCGF.Core.Modules;
using System;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Purchases
{
    /// <summary>Install explicitly with verified adapters and the game's detached fulfillment planner.</summary>
    public sealed class PurchaseInstaller : IInstaller
    {
        private readonly IPurchaseCatalog _catalog;
        private readonly IPurchaseChannel _channel;
        private readonly IPurchaseVerifier _verifier;
        private readonly IPurchaseAuthority _authority;
        public PurchaseInstaller(IPurchaseCatalog catalog, IPurchaseChannel channel, IPurchaseVerifier verifier, IPurchaseAuthority authority = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier)); _authority = authority;
        }
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.purchases", new[] { typeof(HCGF.Core.IPurchaseService) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.Identity.IPlayerSession), typeof(IPurchaseFulfillmentPlanner) });
            builder.RegisterInstance<IPurchaseCatalog>(_catalog);
            builder.RegisterInstance<IPurchaseChannel>(_channel);
            builder.RegisterInstance<IPurchaseVerifier>(_verifier);
            if (_authority != null) builder.RegisterInstance<IPurchaseAuthority>(_authority);
            builder.Register(r => new PurchaseService(r.Resolve<ISaveService>(), r.Resolve<IPlayerSession>(),
                r.Resolve<ISaveSnapshotStore>(), r.Resolve<IPurchaseCatalog>(), r.Resolve<IPurchaseChannel>(), r.Resolve<IPurchaseVerifier>(),
                r.Resolve<IPurchaseFulfillmentPlanner>(), r.Resolve<SaveSettings>(), r.TryResolve<IPurchaseAuthority>(out var authority) ? authority : null, r.Resolve<System.Collections.Generic.IEnumerable<IPurchaseHistoryGuard>>()), Lifetime.Singleton)
                .AsSelf().As<IPurchaseService>().As<IPurchaseReadiness>();
            builder.Register(r => new ShutdownStep("hcgf.purchases", 1000, r.Resolve<PurchaseService>().StopAccepting,
                r.Resolve<PurchaseService>().DrainAsync), Lifetime.Transient);
        }
    }
}
