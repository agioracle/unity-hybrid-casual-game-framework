using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using UnityEngine;
using VContainer.Unity;

namespace HCGF.Assets
{
    /// <summary>Implemented by caches/pools/services that can shed memory under low-memory pressure.</summary>
    public interface IMemoryReleasable
    {
        /// <summary>Release non-essential cached resources. <paramref name="level"/> 0 = moderate, 1 = critical.</summary>
        void ReleaseMemory(int level);
    }

    /// <summary>
    /// Coordinated low-memory defense (crucial for iOS WeChat/Douyin Mini Games to prevent Jetsam crashes).
    /// Listens to <see cref="Application.lowMemory"/> and <see cref="MemoryWarningEvent"/>, invokes registered
    /// <see cref="IMemoryReleasable"/> responders, unloads unused asset bundles, and triggers GC.
    /// </summary>
    public interface IMemoryPressureService
    {
        void Register(IMemoryReleasable releasable);
        void Unregister(IMemoryReleasable releasable);
        void SetGarbageCollector(Action gcCallback);
        UniTask TrimMemoryAsync(int level = 0);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class MemoryPressureService : IMemoryPressureService, IInitializable, IDisposable
    {
        private readonly IAssetService _assets;
        private readonly IEventBus _bus;
        private readonly List<IMemoryReleasable> _releasables = new List<IMemoryReleasable>(16);
        private Action _gcCallback = GC.Collect;
        private IDisposable _warningSub;
        private bool _trimming;
        private bool _disposed;

        [UnityEngine.Scripting.Preserve]
        public MemoryPressureService(IAssetService assets, IEventBus bus)
        {
            _assets = assets;
            _bus = bus;
        }

        public void Initialize()
        {
            if (_disposed || _warningSub != null) return;
            Application.lowMemory += OnUnityLowMemory;
            _warningSub = _bus.Subscribe<MemoryWarningEvent>(e => TrimMemoryAsync(e.Level).Forget());
        }

        public void Register(IMemoryReleasable releasable)
        {
            if (!_disposed && releasable != null && !_releasables.Contains(releasable)) _releasables.Add(releasable);
        }

        public void Unregister(IMemoryReleasable releasable) => _releasables.Remove(releasable);

        public void SetGarbageCollector(Action gcCallback)
        {
            if (!_disposed) _gcCallback = gcCallback ?? GC.Collect;
        }

        public async UniTask TrimMemoryAsync(int level = 0)
        {
            if (_disposed || _trimming) return;
            _trimming = true;
            try
            {
                Log.Warning("Memory", $"Trimming memory (level={level}, responders={_releasables.Count})");
                // Iterate in reverse so responders may safely unregister themselves during release.
                for (var i = _releasables.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _releasables[i].ReleaseMemory(level);
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e);
                    }
                    if (_disposed) return;
                }

                await _assets.UnloadUnusedAsync();
                _gcCallback?.Invoke();
            }
            finally
            {
                _trimming = false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _gcCallback = null; // An outstanding unload may finish after its platform has shut down.
            Application.lowMemory -= OnUnityLowMemory;
            _warningSub?.Dispose();
            _warningSub = null;
            _releasables.Clear();
        }

        private void OnUnityLowMemory() => TrimMemoryAsync(1).Forget();
    }
}
