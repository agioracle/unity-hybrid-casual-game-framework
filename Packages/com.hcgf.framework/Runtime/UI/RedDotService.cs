using System;
using System.Collections.Generic;
using R3;

namespace HCGF.UI
{
    /// <summary>
    /// Pure C# hierarchical Red-Dot / Notification Badge Trie engine backed by R3.
    /// <para>
    /// Paths use <c>'/'</c> delimiters (e.g. <c>"Lobby/Shop/DailyFree"</c>). Updating a leaf count automatically
    /// bubbles the aggregated delta up to every ancestor (<c>"Lobby/Shop"</c>, <c>"Lobby"</c>) in O(depth).
    /// UI widgets in the game template simply subscribe to <see cref="Observe"/>.
    /// </para>
    /// </summary>
    public interface IRedDotService
    {
        void SetLeafCount(string path, int count);
        int GetCount(string path);
        ReadOnlyReactiveProperty<int> Observe(string path);
        void ClearAll();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class RedDotService : IRedDotService, IDisposable
    {
        private readonly Dictionary<string, Node> _nodes = new Dictionary<string, Node>(64, StringComparer.Ordinal);

        public void SetLeafCount(string path, int count)
        {
            path = NormalizePath(path);
            if (string.IsNullOrEmpty(path)) return;
            var clamped = count < 0 ? 0 : count;
            var node = GetOrCreate(path);
            var delta = clamped - node.LeafCount;
            if (delta == 0) return;

            node.LeafCount = clamped;
            PropagateDelta(node, delta);
        }

        public int GetCount(string path)
        {
            path = NormalizePath(path);
            if (string.IsNullOrEmpty(path)) return 0;
            return _nodes.TryGetValue(path, out var node) ? node.TotalCount.CurrentValue : 0;
        }

        public ReadOnlyReactiveProperty<int> Observe(string path)
        {
            path = NormalizePath(path);
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Red-dot path cannot be null or empty.", nameof(path));
            return GetOrCreate(path).TotalCount;
        }

        private static string NormalizePath(string path) => string.IsNullOrEmpty(path) ? string.Empty : path.Trim('/');

        public void ClearAll()
        {
            foreach (var node in _nodes.Values)
            {
                node.LeafCount = 0;
                node.TotalCount.Value = 0;
            }
        }

        public void Dispose()
        {
            foreach (var node in _nodes.Values) node.TotalCount.Dispose();
            _nodes.Clear();
        }

        private Node GetOrCreate(string path)
        {
            if (_nodes.TryGetValue(path, out var existing)) return existing;

            var slash = path.LastIndexOf('/');
            var parent = slash > 0 ? GetOrCreate(path.Substring(0, slash)) : null;
            var created = new Node(parent);
            _nodes.Add(path, created);
            return created;
        }

        private static void PropagateDelta(Node node, int delta)
        {
            for (var cursor = node; cursor != null; cursor = cursor.Parent)
            {
                var next = cursor.TotalCount.CurrentValue + delta;
                cursor.TotalCount.Value = next < 0 ? 0 : next;
            }
        }

        private sealed class Node
        {
            public readonly Node Parent;
            public readonly ReactiveProperty<int> TotalCount = new ReactiveProperty<int>(0); // LeafCount + all descendants
            public int LeafCount;

            public Node(Node parent) => Parent = parent;
        }
    }
}
