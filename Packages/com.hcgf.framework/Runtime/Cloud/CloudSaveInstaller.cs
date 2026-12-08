using HCGF.Core.Modules;
using System;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Cloud
{
    /// <summary>Explicit optional cloud installation. The game chooses its authenticated transport.</summary>
    public sealed class CloudSaveInstaller : IInstaller
    {
        private readonly ICloudSaveTransport _transport;
        public CloudSaveInstaller(ICloudSaveTransport transport) => _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.cloud", new[] { typeof(ICloudSaveCoordinator) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.Identity.IPlayerSession) });
            builder.RegisterInstance<ICloudSaveTransport>(_transport);
            builder.Register<CloudSaveCoordinator>(Lifetime.Singleton).AsSelf().As<ICloudSaveCoordinator>();
            builder.Register(r => new ShutdownStep("hcgf.cloud", 900, r.Resolve<CloudSaveCoordinator>().StopAccepting,
                r.Resolve<CloudSaveCoordinator>().DrainAsync), Lifetime.Transient);
        }
    }
}
