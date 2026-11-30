using System;
using System.Collections.Generic;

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

        public Pool(Func<T> factory, Action<T> onGet = null, Action<T> onRelease = null, int initialCapacity = 16, int maxSize = 1024)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _onGet = onGet;
            _onRelease = onRelease;
            _maxSize = maxSize;
            _items = new Stack<T>(initialCapacity);
        }

        public int CountInactive => _items.Count;

        public void Prewarm(int count)
        {
            for (var i = _items.Count; i < count && i < _maxSize; i++) _items.Push(_factory());
        }

        public T Get()
        {
            var item = _items.Count > 0 ? _items.Pop() : _factory();
            _onGet?.Invoke(item);
            (item as IPoolable)?.OnSpawned();
            return item;
        }

        public void Release(T item)
        {
            if (item == null) return;
            (item as IPoolable)?.OnDespawned();
            _onRelease?.Invoke(item);
            if (_items.Count < _maxSize) _items.Push(item);
        }

        public void Clear(Action<T> destroy = null)
        {
            if (destroy != null)
            {
                foreach (var item in _items) destroy(item);
            }
            _items.Clear();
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
