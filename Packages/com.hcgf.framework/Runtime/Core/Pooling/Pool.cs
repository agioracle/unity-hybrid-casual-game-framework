using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HCGF.Core.Pooling
{
    /// <summary>Callbacks for pooled objects (plain C# objects or MonoBehaviours).</summary>
    public interface IPoolable
    {
        void OnSpawned();
        void OnDespawned();
    }

    /// <summary>
    /// Minimal, allocation-free generic pool for plain C# objects (bullets data, path nodes, temporary lists...).
    /// GameObjects are pooled by <c>HCGF.Assets.IGameObjectPool</c>, which loads prefabs through the asset service.
    /// </summary>
    public sealed class Pool<T> where T : class
    {
        private readonly Stack<T> _items;
        private readonly Func<T> _factory;
        private readonly Action<T> _onGet;
        private readonly Action<T> _onRelease;
        private readonly int _maxSize;
        private readonly Dictionary<T, ulong> _owned = new Dictionary<T, ulong>(ReferenceComparer.Instance);
        private readonly HashSet<T> _active = new HashSet<T>(ReferenceComparer.Instance);
        private ulong _generation;

        public readonly struct Rental : IDisposable
        {
            private readonly Pool<T> _owner;
            private readonly ulong _generation;
            public T Item { get; }
            internal Rental(Pool<T> owner, T item, ulong generation)
            { _owner = owner; Item = item; _generation = generation; }
            public bool TryReturn() => _owner != null && _owner.TryReturn(Item, _generation);
            public void Dispose() => TryReturn();
        }

        private sealed class ReferenceComparer : IEqualityComparer<T>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public bool Equals(T a, T b) => ReferenceEquals(a, b);
            public int GetHashCode(T value) => RuntimeHelpers.GetHashCode(value);
        }

        public Pool(Func<T> factory, Action<T> onGet = null, Action<T> onRelease = null, int initialCapacity = 16, int maxSize = 1024)
        {
            if (initialCapacity < 0) throw new ArgumentOutOfRangeException(nameof(initialCapacity));
            if (maxSize < 0) throw new ArgumentOutOfRangeException(nameof(maxSize));
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _onGet = onGet;
            _onRelease = onRelease;
            _maxSize = maxSize;
            _items = new Stack<T>(initialCapacity);
        }

        public int CountInactive => _items.Count;

        public void Prewarm(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            while (_items.Count < count && _items.Count < _maxSize) _items.Push(Create());
        }

        private T Create()
        {
            var item = _factory() ?? throw new InvalidOperationException("Pool factory returned null.");
            if (_owned.ContainsKey(item)) throw new InvalidOperationException("Pool factory returned an already owned instance.");
            _owned.Add(item, 0);
            return item;
        }

        public T Get()
        {
            var generation = checked(++_generation);
            var item = _items.Count > 0 ? _items.Pop() : Create();
            _owned[item] = generation;
            _active.Add(item);
            try
            {
                _onGet?.Invoke(item);
                (item as IPoolable)?.OnSpawned();
                if (!_active.Contains(item) || !_owned.TryGetValue(item, out var current) || current != generation)
                    throw new InvalidOperationException("A spawn callback returned or re-rented its own instance.");
                return item;
            }
            catch (Exception error)
            {
                if (_owned.TryGetValue(item, out var current) && current == generation && _active.Remove(item))
                {
                    _owned.Remove(item); // Never reuse partially initialized objects.
                    try { NotifyReleased(item); }
                    catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                }
                throw;
            }
        }

        public Rental Rent()
        {
            var item = Get();
            return new Rental(this, item, _owned[item]);
        }

        private bool TryReturn(T item, ulong generation)
        {
            if (item == null || !_owned.TryGetValue(item, out var current) || current != generation || !_active.Contains(item))
                return false;
            Release(item);
            return true;
        }

        /// <summary>Synchronous local use only. Use Rent for delayed returns.</summary>
        public void Release(T item)
        {
            if (item == null) return;
            if (!_active.Remove(item)) throw new InvalidOperationException("Foreign or already returned pool instance.");
            try { NotifyReleased(item); }
            catch { _owned.Remove(item); throw; }
            if (_items.Count < _maxSize) _items.Push(item);
            else _owned.Remove(item);
        }

        private void NotifyReleased(T item)
        {
            Exception error = null;
            try { (item as IPoolable)?.OnDespawned(); }
            catch (Exception e) { error = e; }
            try { _onRelease?.Invoke(item); }
            catch (Exception e) { error = error == null ? e : new AggregateException(error, e); }
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        public void Clear(Action<T> destroy = null)
        {
            var items = _items.ToArray();
            _items.Clear();
            foreach (var item in items) _owned.Remove(item);
            Exception error = null;
            foreach (var item in items)
            {
                try { destroy?.Invoke(item); }
                catch (Exception e) { error = error == null ? e : new AggregateException(error, e); }
            }
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

    }

    /// <summary>Shared pool for temporary <see cref="List{T}"/> instances. Always return via <see cref="Release"/>.</summary>
    public static class ListPool<T>
    {
        private static readonly Pool<List<T>> Shared = new Pool<List<T>>(() => new List<T>(16), null, l => l.Clear(), 4, 64);

        public static List<T> Get() => Shared.Get();
        public static void Release(List<T> list) => Shared.Release(list);
    }
}
