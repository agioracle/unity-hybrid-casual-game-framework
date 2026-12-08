using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Network
{
    public sealed class NetworkInstaller : IInstaller
    {
        private readonly NetworkSettings _settings;

        public NetworkInstaller(NetworkSettings settings = null) => _settings = settings ?? new NetworkSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.network", new[] { typeof(IHttpService) });
            builder.RegisterInstance(_settings);
            builder.Register<UnityWebRequestHttpService>(Lifetime.Singleton).As<IHttpService>();
        }
    }
}
