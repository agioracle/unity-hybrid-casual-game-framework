using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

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

        /// <summary>Stop accepting work, drain in-flight loads and unload owned scenes before disposing the asset backend.</summary>
        UniTask ShutdownAsync();
    }
}
