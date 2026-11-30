using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using YooAsset;

namespace HCGF.Assets
{
    /// <summary>
    /// Scene loading through the asset pipeline. Each gameplay scene typically contains a child VContainer
    /// <c>LifetimeScope</c> whose parent is the framework root scope, so scene services get injected automatically
    /// and are disposed with the scene.
    /// </summary>
    public interface ISceneService
    {
        UniTask LoadSceneAsync(string location, LoadSceneMode mode = LoadSceneMode.Single, IProgress<float> progress = null,
            CancellationToken cancellationToken = default);

        UniTask UnloadSceneAsync(string location);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class YooSceneService : ISceneService
    {
        private readonly YooAssetService _assets;
        private readonly Dictionary<string, SceneHandle> _additiveScenes = new Dictionary<string, SceneHandle>();

        [UnityEngine.Scripting.Preserve]
        public YooSceneService(YooAssetService assets)
        {
            _assets = assets;
        }

        public async UniTask LoadSceneAsync(string location, LoadSceneMode mode = LoadSceneMode.Single, IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            var handle = _assets.Package.LoadSceneAsync(location, mode);
            while (!handle.IsDone)
            {
                progress?.Report(handle.Progress);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            if (handle.Status != EOperationStatus.Succeed)
            {
                throw new AssetLoadException(location, handle.LastError);
            }

            progress?.Report(1f);

            if (mode == LoadSceneMode.Single)
            {
                // A single-mode load unloads every previously loaded scene.
                _additiveScenes.Clear();
                await _assets.UnloadUnusedAsync();
            }
            else
            {
                _additiveScenes[location] = handle;
            }
        }

        public async UniTask UnloadSceneAsync(string location)
        {
            if (!_additiveScenes.Remove(location, out var handle)) return;
            await handle.UnloadAsync().ToUniTask();
            await _assets.UnloadUnusedAsync();
        }
    }
}
