using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Assets
{
    /// <summary>
    /// Registers asset services, pooling, preloading, and low-memory defense.
    /// Pass <c>registerDefaultBackend: false</c> when substituting a custom <see cref="IAssetService"/> in tests or prototypes.
    /// </summary>
    public sealed class AssetsInstaller : IInstaller
    {
        private readonly AssetSettings _settings;
        private readonly IYooInitParametersFactory _parametersFactory;
        private readonly bool _registerDefaultBackend;

        public AssetsInstaller(AssetSettings settings, IYooInitParametersFactory parametersFactory = null, bool registerDefaultBackend = true)
        {
            _settings = settings;
            _registerDefaultBackend = registerDefaultBackend;
            _parametersFactory = registerDefaultBackend ? (parametersFactory ?? new DefaultYooInitParametersFactory()) : parametersFactory;
        }

        public void Install(IContainerBuilder builder)
        {
            if (_registerDefaultBackend)
            {
                builder.RegisterInstance<IYooInitParametersFactory>(_parametersFactory);
                builder.Register<YooAssetService>(Lifetime.Singleton).AsSelf().As<IAssetService>();
                builder.Register<YooSceneService>(Lifetime.Singleton).AsSelf().As<ISceneService>();
                builder.Register(r => new ShutdownStep("hcgf.scenes", 700,
                    r.Resolve<YooSceneService>().StopAccepting, r.Resolve<YooSceneService>().ShutdownAsync), Lifetime.Transient);
            }
            new AssetServicesInstaller(_settings).Install(builder);
        }
    }
}
