using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Pooling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HCGF.Assets
{
    /// <summary>
    /// Pools GameObjects by asset location using native <see cref="Object.Instantiate(Object, Transform)"/>.
    /// High-frequency gameplay entities (bullets, VFX, coins, floating damage) must NOT use DI injection;
    /// initialize spawned instances explicitly via component methods or <see cref="IPoolable"/>.
    /// </summary>
    public interface IGameObjectPool
    {
        UniTask PrewarmAsync(string location, int count, CancellationToken cancellationToken = default);

        UniTask<GameObject> SpawnAsync(string location, Vector3 position, Quaternion rotation, Transform parent = null,
            CancellationToken cancellationToken = default);

        /// <summary>Synchronous spawn; only succeeds when the prefab was already loaded (prewarmed).</summary>
        bool TrySpawn(string location, Vector3 position, Quaternion rotation, Transform parent, out GameObject instance);

        void Despawn(GameObject instance);

        /// <summary>Destroys pooled instances and releases the prefab. Only call when no instance is active.</summary>
        void Clear(string location);

        /// <summary>
        /// Destroys all parked inactive instances while keeping active ones intact; releases prefab leases for idle pools.
        /// Safe to call at any time (automatically invoked on low-memory warnings).
        /// </summary>
        void TrimInactive();

        void ClearAll();
    }

    /// <summary>Attached to every pooled instance; caches its <see cref="IPoolable"/> components.</summary>
    [DisallowMultipleComponent]
    public sealed class PooledObject : MonoBehaviour
    {
        internal string Location;
        internal IPoolable[] Poolables;
        internal bool InPool;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class GameObjectPool : IGameObjectPool, IDisposable
    {
        private readonly IAssetService _assets;
        private readonly Dictionary<string, PrefabPool> _pools = new Dictionary<string, PrefabPool>();
        private readonly Dictionary<string, UniTaskCompletionSource<PrefabPool>> _loading =
            new Dictionary<string, UniTaskCompletionSource<PrefabPool>>();
        private Transform _root;

        private const float PrewarmFrameBudgetSeconds = 0.0025f; // 2.5 ms max per frame during async prewarm

        [UnityEngine.Scripting.Preserve]
        public GameObjectPool(IAssetService assets)
        {
            _assets = assets;
        }

        public async UniTask PrewarmAsync(string location, int count, CancellationToken cancellationToken = default)
        {
            var pool = await GetPoolAsync(location, cancellationToken);
            var sliceStart = Time.realtimeSinceStartup;
            while (pool.Inactive.Count < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                pool.Inactive.Push(Create(pool));
                if (pool.Inactive.Count < count && Time.realtimeSinceStartup - sliceStart >= PrewarmFrameBudgetSeconds)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                    sliceStart = Time.realtimeSinceStartup;
                }
            }
        }

        public async UniTask<GameObject> SpawnAsync(string location, Vector3 position, Quaternion rotation, Transform parent = null,
            CancellationToken cancellationToken = default)
        {
            var pool = await GetPoolAsync(location, cancellationToken);
            return Spawn(pool, position, rotation, parent);
        }

        public bool TrySpawn(string location, Vector3 position, Quaternion rotation, Transform parent, out GameObject instance)
        {
            if (_pools.TryGetValue(location, out var pool))
            {
                instance = Spawn(pool, position, rotation, parent);
                return true;
            }
            instance = null;
            return false;
        }

        public void Despawn(GameObject instance)
        {
            if (instance == null) return;

            var pooled = instance.GetComponent<PooledObject>();
            if (pooled == null || !_pools.TryGetValue(pooled.Location, out var pool))
            {
                DestroyObject(instance);
                return;
            }

            if (pooled.InPool) return; // double despawn guard

            for (var i = 0; i < pooled.Poolables.Length; i++) pooled.Poolables[i].OnDespawned();
            instance.SetActive(false);
            instance.transform.SetParent(Root, false);
            pooled.InPool = true;
            pool.Active--;
            pool.Inactive.Push(pooled);
        }

        public void Clear(string location)
        {
            if (!_pools.TryGetValue(location, out var pool)) return;
            if (pool.Active > 0)
            {
                HCGF.Core.Log.Warning("Pool", $"Clearing '{location}' while {pool.Active} instances are active.");
            }

            while (pool.Inactive.Count > 0)
            {
                var item = pool.Inactive.Pop();
                if (item != null) DestroyObject(item.gameObject);
            }
            pool.Lease.Dispose();
            _pools.Remove(location);
        }

        public void ClearAll()
        {
            var keys = ListPool<string>.Get();
            keys.AddRange(_pools.Keys);
            foreach (var key in keys) Clear(key);
            ListPool<string>.Release(keys);
        }

        public void TrimInactive()
        {
            var idleLocations = ListPool<string>.Get();
            foreach (var kv in _pools)
            {
                var pool = kv.Value;
                while (pool.Inactive.Count > 0)
                {
                    var item = pool.Inactive.Pop();
                    if (item != null) DestroyObject(item.gameObject);
                }
                if (pool.Active <= 0) idleLocations.Add(kv.Key);
            }

            for (var i = 0; i < idleLocations.Count; i++)
            {
                var loc = idleLocations[i];
                if (_pools.Remove(loc, out var pool)) pool.Lease.Dispose();
            }
            ListPool<string>.Release(idleLocations);
        }

        public void Dispose()
        {
            ClearAll();
            if (_root != null) DestroyObject(_root.gameObject);
        }

        private Transform Root
        {
            get
            {
                if (_root == null)
                {
                    var go = new GameObject("[HCGF.Pool]");
                    go.SetActive(false); // children stay inactive and cost nothing
                    if (Application.isPlaying) Object.DontDestroyOnLoad(go);
                    _root = go.transform;
                }
                return _root;
            }
        }

        private GameObject Spawn(PrefabPool pool, Vector3 position, Quaternion rotation, Transform parent)
        {
            PooledObject pooled = null;
            while (pool.Inactive.Count > 0 && pooled == null)
            {
                pooled = pool.Inactive.Pop(); // skip instances destroyed externally
            }
            if (pooled == null) pooled = Create(pool);

            var t = pooled.transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(position, rotation);
            pooled.InPool = false;
            pool.Active++;
            pooled.gameObject.SetActive(true);
            for (var i = 0; i < pooled.Poolables.Length; i++) pooled.Poolables[i].OnSpawned();
            return pooled.gameObject;
        }

        private PooledObject Create(PrefabPool pool)
        {
            var instance = Object.Instantiate(pool.Lease.Asset, Root, false);
            instance.SetActive(false);
            if (!instance.TryGetComponent(out PooledObject pooled)) pooled = instance.AddComponent<PooledObject>();
            pooled.Location = pool.Location;
            pooled.Poolables = instance.GetComponentsInChildren<IPoolable>(true);
            pooled.InPool = true;
            return pooled;
        }

        private UniTask<PrefabPool> GetPoolAsync(string location, CancellationToken ct)
        {
            if (_pools.TryGetValue(location, out var pool)) return UniTask.FromResult(pool);

            if (!_loading.TryGetValue(location, out var pending))
            {
                // Run underlying asset load uncanceled via UniTaskCompletionSource (supports multiple concurrent waiters)
                // so canceling one caller never aborts concurrent callers.
                pending = new UniTaskCompletionSource<PrefabPool>();
                _loading.Add(location, pending);
                LoadPoolCoreAsync(location, pending).Forget();
            }
            return pending.Task.AttachExternalCancellation(ct);
        }

        private async UniTaskVoid LoadPoolCoreAsync(string location, UniTaskCompletionSource<PrefabPool> tcs)
        {
            try
            {
                var lease = await _assets.LoadAsync<GameObject>(location, CancellationToken.None);
                var pool = new PrefabPool(location, lease);
                _pools.Add(location, pool);
                tcs.TrySetResult(pool);
            }
            catch (Exception e)
            {
                tcs.TrySetException(e);
            }
            finally
            {
                _loading.Remove(location);
            }
        }

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private sealed class PrefabPool
        {
            public readonly string Location;
            public readonly AssetLease<GameObject> Lease;
            public readonly Stack<PooledObject> Inactive = new Stack<PooledObject>(16);
            public int Active;

            public PrefabPool(string location, AssetLease<GameObject> lease)
            {
                Location = location;
                Lease = lease;
            }
        }
    }
}
