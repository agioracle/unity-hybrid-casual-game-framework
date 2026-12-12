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

    /// <summary>Installs pooling, preload and memory pressure for an already registered asset backend.</summary>
    public sealed class AssetServicesInstaller : IInstaller
    {
        private readonly AssetSettings _settings;

        public AssetServicesInstaller(AssetSettings settings) => _settings = settings;

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.assets", new[] { typeof(IAssetService), typeof(IGameObjectPool), typeof(IPreloadService) }, new[] { typeof(HCGF.Core.Events.IEventBus) });
            builder.RegisterInstance(_settings);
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
