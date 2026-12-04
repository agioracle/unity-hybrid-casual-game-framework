using System;
using System.Collections.Generic;
using System.Threading;

namespace HCGF.Core.Events
{
    /// <summary>
    /// O(1) array-indexed, allocation-free (after warm-up) implementation of <see cref="IEventBus"/>.
    /// Uses static integer slot IDs per event struct type instead of <c>Dictionary&lt;Type, IChannel&gt;</c> hashing,
    /// and remains safe against subscribe/unsubscribe during dispatch.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class EventBus : IEventBus, IDisposable
    {
        private static int _nextSlotId = -1;

        // Assigns each distinct event struct type a unique dense index for O(1) array lookup without boxing.
        private static class EventSlot<T> where T : struct
        {
            // ReSharper disable once StaticMemberInGenericType
            public static readonly int Id = Interlocked.Increment(ref _nextSlotId);
        }

        private IChannel[] _channels = new IChannel[32];

        public IDisposable Subscribe<T>(Action<T> handler) where T : struct
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var channel = GetOrCreateChannel<T>();
            channel.Add(handler);
            return new Subscription<T>(channel, handler);
        }

        public void Publish<T>(T evt) where T : struct
        {
            var id = EventSlot<T>.Id;
            var channels = _channels;
            if ((uint)id < (uint)channels.Length)
            {
                ((Channel<T>)channels[id])?.Publish(evt);
            }
        }

        public void Dispose()
        {
            for (var i = 0; i < _channels.Length; i++)
            {
                _channels[i]?.Clear();
                _channels[i] = null;
            }
        }

        private Channel<T> GetOrCreateChannel<T>() where T : struct
        {
            var id = EventSlot<T>.Id;
            if (id >= _channels.Length)
            {
                var nextSize = _channels.Length;
                while (nextSize <= id) nextSize *= 2;
                Array.Resize(ref _channels, nextSize);
            }

            var existing = (Channel<T>)_channels[id];
            if (existing == null)
            {
                existing = new Channel<T>();
                _channels[id] = existing;
            }
            return existing;
        }

        private interface IChannel
        {
            void Clear();
        }

        private sealed class Channel<T> : IChannel where T : struct
        {
            private static readonly Predicate<Action<T>> IsNull = h => h == null;

            private readonly List<Action<T>> _handlers = new List<Action<T>>(8);
            private int _publishDepth;
            private bool _hasHoles;

            public void Add(Action<T> handler) => _handlers.Add(handler);

            public void Remove(Action<T> handler)
            {
                var index = _handlers.IndexOf(handler);
                if (index < 0) return;

                if (_publishDepth > 0)
                {
                    // Defer list compaction until the outermost Publish unwinds to keep active iteration indices valid.
                    _handlers[index] = null;
                    _hasHoles = true;
                }
                else
                {
                    _handlers.RemoveAt(index);
                }
            }

            public void Publish(T evt)
            {
                _publishDepth++;
                try
                {
                    // Snapshot count so handlers subscribed mid-dispatch are not invoked for the current event.
                    var count = _handlers.Count;
                    for (var i = 0; i < count; i++)
                    {
                        var handler = _handlers[i];
                        if (handler == null) continue;
                        try
                        {
                            handler(evt);
                        }
                        catch (Exception e)
                        {
                            Log.Exception(e);
                        }
                    }
                }
                finally
                {
                    _publishDepth--;
                    if (_publishDepth == 0 && _hasHoles)
                    {
                        _handlers.RemoveAll(IsNull);
                        _hasHoles = false;
                    }
                }
            }

            public void Clear() => _handlers.Clear();
        }

        private sealed class Subscription<T> : IDisposable where T : struct
        {
            private Channel<T> _channel;
            private Action<T> _handler;

            public Subscription(Channel<T> channel, Action<T> handler)
            {
                _channel = channel;
                _handler = handler;
            }

            public void Dispose()
            {
                _channel?.Remove(_handler);
                _channel = null;
                _handler = null;
            }
        }
    }
}
