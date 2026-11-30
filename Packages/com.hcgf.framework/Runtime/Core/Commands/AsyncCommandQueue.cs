using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core.Commands
{
    /// <summary>
    /// Runs <see cref="IAsyncCommand"/>s strictly one after another.
    /// Typical use: sequencing post-level popups (reward -> level-up -> rate-us -> interstitial),
    /// tutorial steps, or reward fly animations, so they never overlap.
    /// </summary>
    public sealed class AsyncCommandQueue : IDisposable
    {
        private readonly Queue<IAsyncCommand> _queue = new Queue<IAsyncCommand>();
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private UniTaskCompletionSource _idle;
        private bool _running;

        public bool IsRunning => _running;
        public int Count => _queue.Count;

        public void Enqueue(IAsyncCommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            _queue.Enqueue(command);
            if (!_running) RunAsync().Forget();
        }

        /// <summary>Completes when the queue has been fully drained.</summary>
        public UniTask WaitIdleAsync()
        {
            if (!_running) return UniTask.CompletedTask;
            _idle ??= new UniTaskCompletionSource();
            return _idle.Task;
        }

        /// <summary>Drops pending commands and cancels the running one.</summary>
        public void Cancel()
        {
            _queue.Clear();
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
        }

        public void Dispose()
        {
            _queue.Clear();
            _cts.Cancel();
            _cts.Dispose();
            _idle?.TrySetCanceled();
        }

        private async UniTaskVoid RunAsync()
        {
            _running = true;
            try
            {
                while (_queue.Count > 0)
                {
                    var command = _queue.Dequeue();
                    try
                    {
                        await command.ExecuteAsync(_cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Cancelled via Cancel(): continue with whatever was enqueued afterwards.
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
    }
}
