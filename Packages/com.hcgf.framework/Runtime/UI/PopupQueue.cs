using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;

namespace HCGF.UI
{
    /// <summary>
    /// Priority-ordered popup scheduler (e.g., Lobby return sequence: Offline Earnings -> Daily Check-In -> Special Offer -> Rate Us).
    /// Ensures popups never overlap and supports pausing/clearing when transitioning into gameplay.
    /// </summary>
    public interface IPopupQueue
    {
        bool IsRunning { get; }
        int PendingCount { get; }

        /// <summary>
        /// Enqueues a popup action. Higher <paramref name="priority"/> executes first; equal priorities execute FIFO.
        /// Optional <paramref name="canShow"/> is evaluated right before showing (stale offers can be skipped).
        /// </summary>
        void Enqueue(Func<CancellationToken, UniTask> showAndWaitClose, int priority = 0, Func<bool> canShow = null);

        void Pause();
        void Resume();
        void Clear();
        UniTask WaitIdleAsync();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class PopupQueue : IPopupQueue, IDisposable
    {
        private readonly List<Entry> _entries = new List<Entry>(8);
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private UniTaskCompletionSource _idle;
        private long _sequence;
        private bool _running;
        private bool _paused;
        private bool _stopping;
        private bool _disposed;

        public bool IsRunning => _running;
        public int PendingCount => _entries.Count;

        public void Enqueue(Func<CancellationToken, UniTask> showAndWaitClose, int priority = 0, Func<bool> canShow = null)
        {
            if (_stopping) throw new ObjectDisposedException(nameof(PopupQueue));
            if (showAndWaitClose == null) throw new ArgumentNullException(nameof(showAndWaitClose));
            _entries.Add(new Entry(showAndWaitClose, priority, _sequence++, canShow));
            if (!_running && !_paused) DrainAsync().Forget();
        }

        public void Pause() => _paused = true;

        public void Resume()
        {
            if (_stopping) throw new ObjectDisposedException(nameof(PopupQueue));
            if (!_paused) return;
            _paused = false;
            if (!_running && _entries.Count > 0) DrainAsync().Forget();
        }

        public void Clear()
        {
            _entries.Clear();
            if (_disposed) return;
            _cts.Cancel();
            if (!_stopping)
            {
                _cts.Dispose();
                _cts = new CancellationTokenSource();
            }
        }

        public UniTask WaitIdleAsync()
        {
            if (!_running && (_entries.Count == 0 || _paused)) return UniTask.CompletedTask;
            _idle ??= new UniTaskCompletionSource();
            return _idle.Task;
        }

        public void StopAccepting()
        {
            if (_stopping) return;
            _stopping = true;
            _entries.Clear();
            _cts.Cancel();
        }

        public async UniTask ShutdownAsync()
        {
            StopAccepting();
            await WaitIdleAsync();
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            StopAccepting();
            _disposed = true;
            _cts.Dispose();
        }

        private async UniTaskVoid DrainAsync()
        {
            _running = true;
            try
            {
                while (!_stopping && !_paused && _entries.Count > 0)
                {
                    var nextIndex = PickHighestPriorityIndex();
                    var entry = _entries[nextIndex];
                    _entries.RemoveAt(nextIndex);

                    if (entry.CanShow != null && !entry.CanShow()) continue;

                    try
                    {
                        await entry.Execute(_cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Cleared while a popup was open.
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e);
                    }
                }
            }
            finally
            {
                _running = false;
                var idle = _idle;
                _idle = null;
                idle?.TrySetResult();
            }
        }

        private int PickHighestPriorityIndex()
        {
            var best = 0;
            for (var i = 1; i < _entries.Count; i++)
            {
                var a = _entries[i];
                var b = _entries[best];
                if (a.Priority > b.Priority || (a.Priority == b.Priority && a.Sequence < b.Sequence))
                {
                    best = i;
                }
            }
            return best;
        }

        private readonly struct Entry
        {
            public readonly Func<CancellationToken, UniTask> Execute;
            public readonly int Priority;
            public readonly long Sequence;
            public readonly Func<bool> CanShow;

            public Entry(Func<CancellationToken, UniTask> execute, int priority, long sequence, Func<bool> canShow)
            {
                Execute = execute;
                Priority = priority;
                Sequence = sequence;
                CanShow = canShow;
            }
        }
    }
}
