using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace HCGF.Tests
{
    public sealed class CustomAssetsTests
    {
        private sealed class EmptyBackend : IAssetService
        {
            public bool IsInitialized { get; private set; }
            public UniTask InitializeAsync(IProgress<float> progress, CancellationToken ct)
            {
                IsInitialized = true;
                return UniTask.CompletedTask;
            }
            public bool IsLocationValid(string location) => false;
            public long GetDownloadBytes(params string[] tags) => 0;
            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress, CancellationToken ct)
                => UniTask.FromResult(true);
            public UniTask UnloadUnusedAsync() => UniTask.CompletedTask;
            public UniTask<GameObject> InstantiateAsync(string location, Transform parent, CancellationToken ct)
                => throw new AssetLoadException(location, "Empty backend");
            public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken ct) where T : UnityEngine.Object
                => throw new AssetLoadException(location, "Empty backend");
        }

        [Test]
        public void InitializesCustomBackendAndPoolWithoutYooAsset()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            var backend = new EmptyBackend();
            builder.RegisterInstance<IAssetService>(backend);
            new AssetServicesInstaller(new AssetSettings()).Install(builder);
            using var root = builder.Build();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step is AssetsBootStep) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            Assert.IsTrue(backend.IsInitialized);
            Assert.IsNotNull(root.Resolve<IGameObjectPool>());
            Assert.IsNotNull(root.Resolve<IPreloadService>());
            Assert.IsNotNull(root.Resolve<IMemoryPressureService>());
            Assert.IsFalse(root.TryResolve<ISceneService>(out _));
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
