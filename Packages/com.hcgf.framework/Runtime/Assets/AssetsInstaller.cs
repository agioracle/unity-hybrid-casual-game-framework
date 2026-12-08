using HCGF.Core.Modules;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Assets
{
    [UnityEngine.Scripting.Preserve]
    public sealed class AssetsBootStep : IBootStep
    {
        private readonly IAssetService _assets;

        [UnityEngine.Scripting.Preserve]
        public AssetsBootStep(IAssetService assets) => _assets = assets;

        public int Order => BootOrder.Assets;
        public string Description => "Loading resources";
        public float Weight => 5f;
        public bool Retryable => true;

        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
            => _assets.InitializeAsync(progress, cancellationToken);
    }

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
            builder.RegisterModule("hcgf.assets", new[] { typeof(IAssetService), typeof(IGameObjectPool), typeof(IPreloadService) }, new[] { typeof(HCGF.Core.Events.IEventBus) });
            builder.RegisterInstance(_settings);
            if (_registerDefaultBackend)
            {
                builder.RegisterInstance<IYooInitParametersFactory>(_parametersFactory);
                builder.Register<YooAssetService>(Lifetime.Singleton).AsSelf().As<IAssetService>();
                builder.Register<YooSceneService>(Lifetime.Singleton).AsSelf().As<ISceneService>();
                builder.Register(r => new ShutdownStep("hcgf.scenes", 700,
                    r.Resolve<YooSceneService>().StopAccepting, r.Resolve<YooSceneService>().ShutdownAsync), Lifetime.Transient);
            }
            builder.Register<GameObjectPool>(Lifetime.Singleton).AsSelf().As<IGameObjectPool>();
            builder.Register(r => new ShutdownStep("hcgf.pool", 800,
                r.Resolve<GameObjectPool>().StopAccepting, r.Resolve<GameObjectPool>().DrainAsync), Lifetime.Transient);
            builder.RegisterEntryPoint<MemoryPressureService>();
            builder.Register<PreloadService>(Lifetime.Singleton).AsSelf().As<IPreloadService>();
            builder.Register(r => new ShutdownStep("hcgf.preload", 850,
                r.Resolve<PreloadService>().StopAccepting, r.Resolve<PreloadService>().DrainAsync), Lifetime.Transient);
            builder.Register<AssetsBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }
}
