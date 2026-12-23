using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core.Lifecycle
{
    /// <summary>Explicit composition-root registration; only services with asynchronous ownership need a step.</summary>
    public sealed class ShutdownStep
    {
        public string Id { get; }
        public int Order { get; }
        internal Action Stop { get; }
        internal Func<UniTask> Drain { get; }
        public ShutdownStep(string id, int order, Action stop, Func<UniTask> drain)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Shutdown ID is required.", nameof(id));
            Id = id; Order = order; Stop = stop ?? throw new ArgumentNullException(nameof(stop));
            Drain = drain ?? throw new ArgumentNullException(nameof(drain));
        }
    }

    public interface IShutdownCoordinator
    {
        bool IsStopping { get; }
        bool IsComplete { get; }
        UniTask ShutdownAsync(CancellationToken waitCancellation = default);
    }

    /// <summary>Stop all producers, then drain in reverse dependency order. Failed dependencies stay alive for retry.</summary>
    public sealed class ShutdownCoordinator : IShutdownCoordinator
    {
        private readonly ShutdownStep[] _steps;
        private readonly HashSet<string> _stopped = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _drained = new HashSet<string>(StringComparer.Ordinal);
        private UniTaskCompletionSource _active;
        public bool IsStopping { get; private set; }
        public bool IsComplete { get; private set; }
        [UnityEngine.Scripting.Preserve]
        public ShutdownCoordinator(IEnumerable<ShutdownStep> steps)
        {
            _steps = (steps ?? throw new ArgumentNullException(nameof(steps))).OrderByDescending(s => s.Order).ToArray();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var step in _steps) if (!ids.Add(step.Id)) throw new InvalidOperationException("Duplicate shutdown step: " + step.Id);
        }
        public UniTask ShutdownAsync(CancellationToken waitCancellation = default)
        {
            waitCancellation.ThrowIfCancellationRequested();
            if (IsComplete) return UniTask.CompletedTask;
            if (_active == null)
            {
                IsStopping = true;
                var completion = new UniTaskCompletionSource();
                _active = completion;
                RunAsync(completion).Forget();
                return completion.Task.AttachExternalCancellation(waitCancellation);
            }
            return _active.Task.AttachExternalCancellation(waitCancellation);
        }
        private async UniTaskVoid RunAsync(UniTaskCompletionSource completion)
        {
            try
            {
                var errors = new List<Exception>();
                foreach (var step in _steps)
                {
                    if (_stopped.Contains(step.Id)) continue;
                    try { step.Stop(); _stopped.Add(step.Id); }
                    catch (Exception e) { errors.Add(new InvalidOperationException("Stop failed: " + step.Id, e)); }
                }
                if (errors.Count > 0) throw new AggregateException(errors);
                foreach (var step in _steps)
                {
                    if (_drained.Contains(step.Id)) continue;
                    // Do not release a dependency if one of its consumers has not drained.
                    await step.Drain();
                    _drained.Add(step.Id);
                }
                IsComplete = true;
            }
            catch (Exception e)
            {
                // UniTask resumes waiters inline. A retry must start a new attempt.
                _active = null;
                completion.TrySetException(e);
                return;
            }
            _active = null;
            completion.TrySetResult();
        }
    }
}
