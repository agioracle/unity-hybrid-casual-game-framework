using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HCGF.Assets
{
    /// <summary>
    /// Asset loading facade. Game code depends on this interface only, never on YooAsset types, so the backend
    /// (YooAsset / Addressables / Resources for tests) can be swapped without touching game code.
    /// <para>All loads are async: synchronous bundle loading is not possible on WebGL / mini games.</para>
    /// </summary>
    public interface IAssetService
    {
        bool IsInitialized { get; }

        UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken);

        /// <summary>Loads an asset. The caller owns the returned lease and MUST dispose it to release the reference.</summary>
        UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : Object;

        /// <summary>Instantiates a prefab. The asset reference is released automatically when the instance is destroyed.</summary>
        UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default);

        bool IsLocationValid(string location);

        /// <summary>Bytes that still need to be downloaded for the given tags (to show "Download 12 MB?" prompts).</summary>
        long GetDownloadBytes(params string[] tags);

        /// <summary>Downloads (and caches) all bundles for <paramref name="tags"/>. Returns false on failure.</summary>
        UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default);

        /// <summary>Unloads bundles whose reference count dropped to zero. Call on scene transitions, not every frame.</summary>
        UniTask UnloadUnusedAsync();
    }

    /// <summary>
    /// Ref-counted ownership token for a loaded asset (RAII style). Dispose exactly once.
    /// </summary>
    public sealed class AssetLease<T> : IDisposable where T : Object
    {
        private IDisposable _owner;

        public AssetLease(T asset, IDisposable owner)
        {
            _asset = asset;
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        private T _asset;
        public T Asset => _owner != null ? _asset : throw new ObjectDisposedException(nameof(AssetLease<T>));
        public bool IsValid => _owner != null;

        public void Dispose()
        {
            _owner?.Dispose();
            _owner = null;
            _asset = null;
        }
    }

    public sealed class AssetLoadException : Exception
    {
        public AssetLoadException(string location, string error)
            : base($"Failed to load asset '{location}': {error}")
        {
            Location = location;
        }

        public string Location { get; }
    }

    /// <summary>Releases an asset lease when the owning GameObject is destroyed.</summary>
    [DisallowMultipleComponent]
    public sealed class AssetReleaseOnDestroy : MonoBehaviour
    {
        private IDisposable _lease;

        public void Bind(IDisposable lease) => _lease = lease;

        private void OnDestroy()
        {
            _lease?.Dispose();
            _lease = null;
        }
    }
}
