using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Bootstrap
{
    // The Boot scope retains serialized prefabs. The generated screen lives as long as this service.
    internal sealed class LocalAssets : IAssetService, IDisposable
    {
        private sealed class Borrowed : IDisposable
        {
            public static readonly Borrowed Instance = new Borrowed();
            public void Dispose() { }
        }

        private readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Func<GameObject> _create;
        private readonly string _screen;
        private GameObject _generated;
        private bool _disposed;
        public bool IsInitialized { get; private set; }

        [UnityEngine.Scripting.Preserve]
        public LocalAssets(string screen, Func<GameObject> create, Func<string, TextAsset> table)
        { _screen = screen; _create = create; _table = table; }

        private readonly Func<string, TextAsset> _table;

        public UniTask InitializeAsync(IProgress<float> progress, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(LocalAssets));
            IsInitialized = true;
            progress?.Report(1f);
            return UniTask.CompletedTask;
        }

        public bool IsLocationValid(string location) => !_disposed && !string.IsNullOrEmpty(location) &&
            (location == _screen || _table(location) != null || _prefabs.ContainsKey(location));

        public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken ct = default) where T : Object
        {
            ct.ThrowIfCancellationRequested();
            if (IsInitialized && !_disposed && typeof(T) == typeof(TextAsset) && _table(location) is TextAsset table)
                return UniTask.FromResult(new AssetLease<T>(table as T, Borrowed.Instance));
            if (!IsInitialized || _disposed || location != _screen || typeof(T) != typeof(GameObject))
                throw new AssetLoadException(location, "Register a local asset or configure the YooAsset backend.");
            if (!_prefabs.TryGetValue(location, out var prefab))
            {
                _generated = _create();
                _generated.SetActive(false);
                Object.DontDestroyOnLoad(_generated);
                _prefabs.Add(location, prefab = _generated);
            }
            return UniTask.FromResult(new AssetLease<T>(prefab as T, Borrowed.Instance));
        }

        public async UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken ct = default)
        {
            using var lease = await LoadAsync<GameObject>(location, ct);
            var instance = Object.Instantiate(lease.Asset, parent, false);
            instance.SetActive(true);
            return instance;
        }

        public long GetDownloadBytes(params string[] tags) => 0;
        public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(1f);
            return UniTask.FromResult(IsInitialized);
        }
        public UniTask UnloadUnusedAsync() => UniTask.CompletedTask;
        public void Dispose()
        {
            _disposed = true;
            IsInitialized = false;
            _prefabs.Clear();
            if (_generated) Object.Destroy(_generated);
        }
    }
}
