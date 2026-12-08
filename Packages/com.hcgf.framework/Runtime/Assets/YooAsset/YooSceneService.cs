using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using UnityEngine.SceneManagement;
using YooAsset;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Tests")]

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

    // Internal fault-test seam; game code continues to use ISceneService only.
    internal interface ISceneOperation
    {
        bool IsValid { get; }
        UniTask CompleteAsync(IProgress<float> progress);
        UniTask UnloadAsync();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class YooSceneService : ISceneService, IDisposable
    {
        private readonly Func<string, LoadSceneMode, ISceneOperation> _load;
        private readonly Func<UniTask> _unloadUnused;
        private readonly Dictionary<string, ISceneOperation> _scenes = new Dictionary<string, ISceneOperation>();
        private UniTask _tail = UniTask.CompletedTask;
        private bool _stopping;

        [UnityEngine.Scripting.Preserve]
        public YooSceneService(YooAssetService assets)
            : this((location, mode) => new YooSceneOperation(location, assets.Package.LoadSceneAsync(location, mode)),
                   assets.UnloadUnusedAsync) { }

        internal YooSceneService(Func<string, LoadSceneMode, ISceneOperation> load, Func<UniTask> unloadUnused)
        { _load = load; _unloadUnused = unloadUnused; }

        public UniTask LoadSceneAsync(string location, LoadSceneMode mode = LoadSceneMode.Single, IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfStopping();
            ValidateLocation(location);
            if (mode != LoadSceneMode.Single && mode != LoadSceneMode.Additive) throw new ArgumentOutOfRangeException(nameof(mode));
            cancellationToken.ThrowIfCancellationRequested();
            return SerializeAsync(() => LoadCoreAsync(location, mode, progress, cancellationToken));
        }

        private async UniTask LoadCoreAsync(string location, LoadSceneMode mode, IProgress<float> progress, CancellationToken ct)
        {
            ThrowIfStopping();
            ct.ThrowIfCancellationRequested();
            RemoveInvalidHandles();
            if (_scenes.ContainsKey(location)) throw new InvalidOperationException($"Scene '{location}' is already owned. Unload it before loading again.");
            var operation = _load(location, mode);
            _scenes.Add(location, operation); // Retain ownership before the first asynchronous wait.
            try { await operation.CompleteAsync(progress); }
            catch
            {
                // CompleteAsync only faults after the backend has released the failed load.
                _scenes.Remove(location);
                RemoveInvalidHandles();
                throw;
            }
            if (mode == LoadSceneMode.Single)
            {
                // The engine has committed this topology change; late cancellation cannot undo it.
                RemoveInvalidHandles();
                await _unloadUnused();
            }
            else if (ct.IsCancellationRequested)
            {
                try { await UnloadCoreAsync(location); }
                catch (Exception cleanup) { throw new AggregateException(new OperationCanceledException(ct), cleanup); }
                throw new OperationCanceledException(ct);
            }
        }

        public UniTask UnloadSceneAsync(string location)
        {
            ValidateLocation(location);
            // Cleanup retries remain available after shutdown has stopped new loads.
            return SerializeAsync(() => UnloadCoreAsync(location));
        }

        private async UniTask UnloadCoreAsync(string location)
        {
            if (!_scenes.TryGetValue(location, out var operation)) return;
            if (operation.IsValid) await operation.UnloadAsync();
            _scenes.Remove(location); // Never remove the only recovery handle before successful unload.
            await _unloadUnused();
        }

        public void StopAccepting() => _stopping = true;

        public UniTask ShutdownAsync()
        {
            _stopping = true;
            return SerializeAsync(async () =>
            {
                var errors = new List<Exception>();
                foreach (var location in new List<string>(_scenes.Keys))
                {
                    try { await UnloadCoreAsync(location); }
                    catch (Exception error) { errors.Add(error); }
                }
                if (errors.Count > 0) throw new AggregateException("Scene shutdown failed; retained handles can be retried.", errors);
            });
        }

        // Normal scope replacement must await ShutdownAsync first. Process termination cannot promise drainage.
        public void Dispose() { if (!_stopping) ShutdownAsync().Forget(); }

        private async UniTask SerializeAsync(Func<UniTask> action)
        {
            var previous = _tail;
            var gate = new UniTaskCompletionSource();
            _tail = gate.Task;
            await previous;
            try { await action(); }
            finally { gate.TrySetResult(); }
        }

        private void RemoveInvalidHandles()
        {
            var removed = new List<string>();
            foreach (var pair in _scenes) if (!pair.Value.IsValid) removed.Add(pair.Key);
            foreach (var key in removed) _scenes.Remove(key);
        }

        private void ThrowIfStopping()
        {
            if (_stopping) throw new ObjectDisposedException(nameof(YooSceneService));
        }
        private static void ValidateLocation(string location)
        {
            if (string.IsNullOrWhiteSpace(location)) throw new ArgumentException("Scene location is required.", nameof(location));
        }

        private sealed class YooSceneOperation : ISceneOperation
        {
            private readonly string _location;
            private readonly SceneHandle _handle;
            public YooSceneOperation(string location, SceneHandle handle) { _location = location; _handle = handle; }
            public bool IsValid => _handle.IsValid;
            public async UniTask CompleteAsync(IProgress<float> progress)
            {
                while (!_handle.IsDone)
                {
                    Report(progress, _handle.Progress);
                    await UniTask.Yield(PlayerLoopTiming.Update); // Keep ownership despite caller cancellation.
                }
                if (_handle.Status != EOperationStatus.Succeed)
                {
                    var error = _handle.LastError;
                    _handle.Release();
                    throw new AssetLoadException(_location, error);
                }
                Report(progress, 1f);
            }
            public async UniTask UnloadAsync()
            {
                var unload = _handle.UnloadAsync();
                await unload.ToUniTask();
                unload.EnsureSucceeded($"Unload scene '{_location}'");
            }
            private static void Report(IProgress<float> progress, float value)
            {
                try { progress?.Report(value); }
                catch (Exception error) { Log.Exception(error); } // Observers cannot abandon a live handle.
            }
        }
    }
}
