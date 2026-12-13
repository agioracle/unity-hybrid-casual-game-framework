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
        bool TryRent(string location, Vector3 position, Quaternion rotation, Transform parent, out GameObjectRental rental);

        void Despawn(GameObject instance);

        /// <summary>Capture a generation-bound rental for delayed/async returns.</summary>
        UniTask<GameObjectRental> RentAsync(string location, Vector3 position, Quaternion rotation, Transform parent = null,
            CancellationToken cancellationToken = default);

        /// <summary>Destroys pooled instances and releases the prefab. Only call when no instance is active.</summary>
        void Clear(string location);

        /// <summary>
        /// Destroys all parked inactive instances while keeping active ones intact; releases prefab leases for idle pools.
        /// Safe to call at any time (automatically invoked on low-memory warnings).
        /// </summary>
        void TrimInactive();

        void ClearAll();
    }

    /// <summary>Custom pool SPI: validate instance ownership, active state and generation before returning. Copies must not return twice.</summary>
    public interface IGameObjectRentalOwner { bool TryReturn(GameObject instance, ulong generation); }

    /// <summary>A value token. Copies share one rental; only the first valid return succeeds.</summary>
    public readonly struct GameObjectRental : IDisposable
    {
        private readonly IGameObjectRentalOwner _owner;
        private readonly ulong _generation;
        public GameObject Instance { get; }
        public GameObjectRental(IGameObjectRentalOwner owner, GameObject instance, ulong generation)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            if (generation == 0) throw new ArgumentOutOfRangeException(nameof(generation));
            Instance = instance; _generation = generation;
        }
        public bool TryReturn() => _owner != null && _owner.TryReturn(Instance, _generation);
        public void Dispose() => TryReturn();
    }

    /// <summary>Attached to every pooled instance; caches its <see cref="IPoolable"/> components.</summary>
    [DisallowMultipleComponent]
    public sealed class PooledObject : MonoBehaviour
    {
        internal string Location;
        internal IPoolable[] Poolables;
        internal bool InPool;
        internal ulong Generation;
        internal GameObjectPool Owner;
        internal GameObjectPool.PrefabPool Pool;

        private void OnDestroy() => Owner?.OnInstanceDestroyed(this);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class GameObjectPool : IGameObjectPool, IGameObjectRentalOwner, IDisposable
    {
        private readonly IAssetService _assets;
        private readonly Dictionary<string, PrefabPool> _pools = new Dictionary<string, PrefabPool>();
        private readonly Dictionary<string, UniTaskCompletionSource<PrefabPool>> _loading =
            new Dictionary<string, UniTaskCompletionSource<PrefabPool>>();
        private Transform _root;
        private bool _disposed;
        private bool _stopping;
        private int _activeLoads;

        private const float PrewarmFrameBudgetSeconds = 0.0025f; // 2.5 ms max per frame during async prewarm

        [UnityEngine.Scripting.Preserve]
        public GameObjectPool(IAssetService assets)
        {
            _assets = assets;
        }

        public async UniTask PrewarmAsync(string location, int count, CancellationToken cancellationToken = default)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            var pool = await GetPoolAsync(location, cancellationToken);
            EnsureUsable(pool);
            var sliceStart = Time.realtimeSinceStartup;
            while (pool.Inactive.Count < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureUsable(pool);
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
            cancellationToken.ThrowIfCancellationRequested();
            return Spawn(pool, position, rotation, parent);
        }

        public async UniTask<GameObjectRental> RentAsync(string location, Vector3 position, Quaternion rotation, Transform parent = null,
            CancellationToken cancellationToken = default)
        {
            var instance = await SpawnAsync(location, position, rotation, parent, cancellationToken);
            return new GameObjectRental(this, instance, instance.GetComponent<PooledObject>().Generation);
        }

        bool IGameObjectRentalOwner.TryReturn(GameObject instance, ulong generation) => TryReturn(instance, generation);
        internal bool TryReturn(GameObject instance, ulong generation)
        {
            if (_disposed || instance == null) return false;
            var pooled = instance.GetComponent<PooledObject>();
            if (pooled == null || !ReferenceEquals(pooled.Owner, this) || pooled.InPool || pooled.Generation != generation)
                return false;
            Despawn(instance);
            return true;
        }

        public bool TrySpawn(string location, Vector3 position, Quaternion rotation, Transform parent, out GameObject instance)
        {
            ThrowIfDisposed();
            if (_pools.TryGetValue(location, out var pool))
            {
                instance = Spawn(pool, position, rotation, parent);
                return true;
            }
            instance = null;
            return false;
        }

        public bool TryRent(string location, Vector3 position, Quaternion rotation, Transform parent, out GameObjectRental rental)
        {
            if (TrySpawn(location, position, rotation, parent, out var instance))
            {
                rental = new GameObjectRental(this, instance, instance.GetComponent<PooledObject>().Generation);
                return true;
            }
            rental = default;
            return false;
        }

        public void Despawn(GameObject instance)
        {
            if (instance == null) return;

            var pooled = instance.GetComponent<PooledObject>();
            if (pooled == null || !ReferenceEquals(pooled.Owner, this))
                throw new InvalidOperationException("Cannot return an instance to a pool that does not own it.");
            if (_disposed) return; // Dispose already owns destruction of all its instances.
            var pool = pooled.Pool;

            if (pooled.InPool) return; // double despawn guard

            pooled.InPool = true;
            pool.Active--;
            Exception error = null;
            for (var i = 0; i < pooled.Poolables.Length; i++)
            {
                try { pooled.Poolables[i].OnDespawned(); }
                catch (Exception e) { error = error == null ? e : new AggregateException(error, e); }
            }
            // A user callback can dispose/clear this pool. Never recreate its root afterward.
            if (_disposed || pool.Released || error != null)
            {
                DestroyObject(instance);
                if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
                return;
            }
            instance.SetActive(false);
            instance.transform.SetParent(Root, false);
            pool.Inactive.Push(pooled);
        }

        public void Clear(string location)
        {
            ThrowIfDisposed();
            if (_loading.Remove(location, out var loading)) loading.TrySetCanceled();
            if (!_pools.TryGetValue(location, out var pool)) return;
            if (pool.Active > 0)
                throw new InvalidOperationException($"Cannot clear '{location}' while instances are active.");
            _pools.Remove(location);
            pool.Released = true;
            while (pool.Inactive.Count > 0)
            {
                var item = pool.Inactive.Pop();
                if (item != null) DestroyObject(item.gameObject);
            }
            ReleaseIfUnused(pool);
        }

        public void ClearAll()
        {
            var keys = ListPool<string>.Get();
            try
            {
                ThrowIfDisposed();
                foreach (var pool in _pools.Values)
                    if (pool.Active > 0) throw new InvalidOperationException("Cannot clear pools with active instances.");
                var loading = new List<UniTaskCompletionSource<PrefabPool>>(_loading.Values);
                _loading.Clear();
                foreach (var pending in loading) pending.TrySetCanceled();
                keys.AddRange(_pools.Keys);
                foreach (var key in keys) Clear(key);
            }
            finally { ListPool<string>.Release(keys); }
        }

        public void TrimInactive()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameObjectPool));
            // Releasing inactive instances is legal until Drain owns the pool.
            if (_stopping) return;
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
                if (_pools.Remove(loc, out var pool))
                {
                    pool.Released = true;
                    ReleaseIfUnused(pool);
                }
            }
            ListPool<string>.Release(idleLocations);
        }

        public void StopAccepting() => _stopping = true;

        public async UniTask DrainAsync()
        {
            StopAccepting();
            var owned = new List<PrefabPool>(_pools.Values);
            Dispose();
            while (true)
            {
                var pending = _activeLoads != 0;
                foreach (var pool in owned)
                {
                    pool.Instances.RemoveWhere(instance => instance == null);
                    if (pool.Instances.Count != 0) pending = true;
                }
                if (!pending) break;
                await UniTask.NextFrame();
            }
            foreach (var pool in owned) pool.Lease.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var pending in _loading.Values) pending.TrySetCanceled();
            _loading.Clear();
            foreach (var pool in _pools.Values)
            {
                pool.Released = true;
                // OnDestroy removes entries; snapshot the set to handle synchronous Editor destruction.
                var instances = new List<PooledObject>(pool.Instances);
                foreach (var instance in instances)
                    if (instance != null) DestroyObject(instance.gameObject);
                pool.Inactive.Clear();
                ReleaseIfUnused(pool);
            }
            _pools.Clear();
            if (_root != null) DestroyObject(_root.gameObject);
        }

        private Transform Root
        {
            get
            {
                ThrowIfDisposed();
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
            EnsureUsable(pool);
            PooledObject pooled = null;
            while (pool.Inactive.Count > 0 && pooled == null)
            {
                pooled = pool.Inactive.Pop(); // skip instances destroyed externally
            }
            if (pooled == null) pooled = Create(pool);

            var t = pooled.transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(position, rotation);
            pooled.Generation = checked(pooled.Generation + 1);
            var generation = pooled.Generation;
            pooled.InPool = false;
            pool.Active++;
            try
            {
                pooled.gameObject.SetActive(true);
                for (var i = 0; i < pooled.Poolables.Length; i++) pooled.Poolables[i].OnSpawned();
                EnsureUsable(pool);
                if (pooled == null || pooled.InPool || pooled.Generation != generation)
                    throw new InvalidOperationException("A spawn callback returned or re-rented its own instance.");
            }
            catch (Exception spawnError)
            {
                try { if (pooled != null) TryReturn(pooled.gameObject, generation); }
                catch (Exception cleanupError) { throw new AggregateException(spawnError, cleanupError); }
                throw;
            }
            return pooled.gameObject;
        }

        private PooledObject Create(PrefabPool pool)
        {
            EnsureUsable(pool);
            var instance = Object.Instantiate(pool.Lease.Asset, Root, false);
            instance.SetActive(false);
            if (!instance.TryGetComponent(out PooledObject pooled)) pooled = instance.AddComponent<PooledObject>();
            pooled.Location = pool.Location;
            pooled.Poolables = instance.GetComponentsInChildren<IPoolable>(true);
            pooled.InPool = true;
            pooled.Owner = this;
            pooled.Pool = pool;
            pool.Instances.Add(pooled);
            return pooled;
        }

        private UniTask<PrefabPool> GetPoolAsync(string location, CancellationToken ct)
        {
            ThrowIfDisposed();
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(location)) throw new ArgumentException("Asset location is required.", nameof(location));
            if (_pools.TryGetValue(location, out var pool)) return UniTask.FromResult(pool);

            if (!_loading.TryGetValue(location, out var pending))
            {
                // Run underlying asset load uncanceled via UniTaskCompletionSource (supports multiple concurrent waiters)
                // so canceling one caller never aborts concurrent callers.
                pending = new UniTaskCompletionSource<PrefabPool>();
                _loading.Add(location, pending);
                _activeLoads++;
                LoadPoolCoreAsync(location, pending).Forget();
            }
            return pending.Task.AttachExternalCancellation(ct);
        }

        private async UniTaskVoid LoadPoolCoreAsync(string location, UniTaskCompletionSource<PrefabPool> tcs)
        {
            try
            {
                var lease = await _assets.LoadAsync<GameObject>(location, CancellationToken.None);
                if (_disposed || _stopping || !_loading.TryGetValue(location, out var pending) || !ReferenceEquals(pending, tcs))
                {
                    lease.Dispose();
                    tcs.TrySetCanceled();
                    return;
                }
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
                _activeLoads--;
                if (_loading.TryGetValue(location, out var current) && ReferenceEquals(current, tcs))
                    _loading.Remove(location);
            }
        }

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed || _stopping) throw new ObjectDisposedException(nameof(GameObjectPool));
        }

        private void EnsureUsable(PrefabPool pool)
        {
            ThrowIfDisposed();
            if (pool.Released) throw new OperationCanceledException("Pool was cleared during the operation.");
        }

        internal void OnInstanceDestroyed(PooledObject instance)
        {
            var pool = instance.Pool;
            if (pool == null || !pool.Instances.Remove(instance)) return;
            if (!instance.InPool) pool.Active--;
            ReleaseIfUnused(pool);
        }

        private static void ReleaseIfUnused(PrefabPool pool)
        {
            if (!pool.Released) return;
            pool.Instances.RemoveWhere(instance => instance == null);
            if (pool.Instances.Count == 0) { pool.Lease.Dispose(); return; }
            if (pool.ReleaseScheduled) return;
            pool.ReleaseScheduled = true;
            ReleaseAfterDestructionAsync(pool).Forget();
        }

        private static async UniTaskVoid ReleaseAfterDestructionAsync(PrefabPool pool)
        {
            // Never-activated prewarm instances do not necessarily receive OnDestroy.
            // Destroy is deferred in players; keep the prefab dependency until the objects are gone.
            while (true)
            {
                pool.Instances.RemoveWhere(instance => instance == null);
                if (pool.Instances.Count == 0) break;
                await UniTask.NextFrame();
            }
            pool.Lease.Dispose();
        }

        internal sealed class PrefabPool
        {
            public readonly string Location;
            public readonly AssetLease<GameObject> Lease;
            public readonly Stack<PooledObject> Inactive = new Stack<PooledObject>(16);
            public int Active;
            public bool Released;
            public bool ReleaseScheduled;
            public readonly HashSet<PooledObject> Instances = new HashSet<PooledObject>();

            public PrefabPool(string location, AssetLease<GameObject> lease)
            {
                Location = location;
                Lease = lease;
            }
        }
    }
}
