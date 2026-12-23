using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Bootstrap
{
    /// <summary>
    /// VContainer <see cref="IAsyncStartable"/> entry point that executes all registered <see cref="IBootStep"/>s
    /// in ascending <see cref="IBootStep.Order"/>, publishes weighted <see cref="BootProgressEvent"/>s, retries
    /// transient network steps, and finally hands control to <see cref="IGameEntry"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class BootPipeline : IAsyncStartable, IDisposable
    {
        private readonly IReadOnlyList<IBootStep> _steps;
        private readonly IGameEntry _gameEntry;
        private readonly IEventBus _bus;
        private readonly BootSettings _settings;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly UniTaskCompletionSource _finished = new UniTaskCompletionSource();
        private bool _started;
        private bool _stopping;
        private bool _disposed;

        public const string MissingGameEntryMessage =
            "[HCGF.Bootstrap] Missing IGameEntry registration! Register your game's entry point inside ConfigureGame(IContainerBuilder), e.g.: " +
            "builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>();";

        [UnityEngine.Scripting.Preserve]
        public BootPipeline(
            IEnumerable<IBootStep> steps,
            IEventBus bus,
            BootSettings settings,
            IGameEntry gameEntry = null)
        {
            if (gameEntry == null)
                throw new InvalidOperationException(MissingGameEntryMessage);

            var registered = (steps ?? throw new ArgumentNullException(nameof(steps))).ToArray();
            var seen = new List<IBootStep>();
            double total = 0;
            foreach (var step in registered)
            {
                if (step == null || string.IsNullOrWhiteSpace(step.Description)) throw new ArgumentException("Boot steps require a non-empty description.", nameof(steps));
                if (seen.Any(previous => ReferenceEquals(previous, step))) throw new ArgumentException("Duplicate boot step instance: " + step.Description, nameof(steps));
                seen.Add(step);
                if (float.IsNaN(step.Weight) || float.IsInfinity(step.Weight) || step.Weight <= 0) throw new ArgumentException("Boot step weight must be finite and positive: " + step.Description, nameof(steps));
                total += step.Weight;
            }
            if (total > float.MaxValue) throw new ArgumentException("Total boot weight overflows.", nameof(steps));
            // Equal orders intentionally retain explicit registration order; no hidden dependency inference.
            _steps = registered.OrderBy(s => s.Order).ToArray();
            _gameEntry = gameEntry;
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public async UniTask StartAsync(CancellationToken cancellation)
        {
            if (_stopping || _disposed) throw new ObjectDisposedException(nameof(BootPipeline));
            if (_started) throw new InvalidOperationException("BootPipeline can only start once.");
            _started = true;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime.Token);
            var timing = OperationTiming.Begin();
            var start = timing.Stamp();
            var result = TimingResult.Failed;
            try { await RunAsync(linked.Token, timing); result = TimingResult.Ok; }
            catch (OperationCanceledException) { result = TimingResult.Cancelled; throw; }
            finally { timing.End(start, TimingStage.Boot, result); _finished.TrySetResult(); }
        }

        public void StopAccepting()
        {
            if (_stopping) return;
            _stopping = true;
            _lifetime.Cancel();
        }

        public UniTask DrainAsync()
        {
            StopAccepting();
            return _started ? _finished.Task : UniTask.CompletedTask;
        }

        public void Dispose()
        {
            if (_disposed) return;
            StopAccepting();
            _disposed = true;
            _lifetime.Dispose();
        }

        private async UniTask RunAsync(CancellationToken cancellation, OperationTiming timing)
        {
            cancellation.ThrowIfCancellationRequested();
            var totalWeight = 0f;
            for (var i = 0; i < _steps.Count; i++) totalWeight += Math.Max(0.01f, _steps[i].Weight);
            if (totalWeight <= 0f) totalWeight = 1f;

            var completedWeight = 0f;
            for (var i = 0; i < _steps.Count; i++)
            {
                var step = _steps[i];
                var stepWeight = Math.Max(0.01f, step.Weight);
                var baseProgress = completedWeight / totalWeight;
                var span = stepWeight / totalWeight;

                Log.Info("Boot", $"[{i + 1}/{_steps.Count}] {step.Description} (order={step.Order})");
                _bus.Publish(new BootProgressEvent(baseProgress, step.Description));

                cancellation.ThrowIfCancellationRequested();
                await ExecuteWithRetryAsync(step, baseProgress, span, cancellation);
                cancellation.ThrowIfCancellationRequested();
                completedWeight += stepWeight;
            }

            cancellation.ThrowIfCancellationRequested();
            _bus.Publish(new BootProgressEvent(1f, "Ready"));
            // Ready listeners may synchronously request shutdown.
            cancellation.ThrowIfCancellationRequested();
            Log.Info("Boot", "All boot steps succeeded -> starting IGameEntry");
            var entry = timing.Stamp();
            var status = TimingResult.Failed;
            try
            {
                await _gameEntry.OnBootCompletedAsync(cancellation);
                cancellation.ThrowIfCancellationRequested();
                _bus.Publish(new GameEntryCompletedEvent());
                status = TimingResult.Ok;
            }
            catch (OperationCanceledException) { status = TimingResult.Cancelled; throw; }
            catch (Exception error)
            {
                _bus.Publish(new BootFailedEvent(nameof(IGameEntry), error));
                throw;
            }
            finally { timing.End(entry, TimingStage.Entry, status); }
        }

        private async UniTask ExecuteWithRetryAsync(IBootStep step, float start, float span, CancellationToken ct)
        {
            var attempts = 0;
            var maxRetries = step.Retryable ? Math.Max(0, _settings.MaxStepRetries) : 0;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                attempts++;
                try
                {
                    // Progress is scoped to this attempt. A late callback cannot overwrite the next step or Ready.
                    var active = true;
                    var progress = Cysharp.Threading.Tasks.Progress.Create<float>(p =>
                    {
                        if (!active || ct.IsCancellationRequested) return;
                        var clamped = float.IsNaN(p) ? 0f : p < 0f ? 0f : p > 1f ? 1f : p;
                        _bus.Publish(new BootProgressEvent(start + span * clamped, step.Description));
                    });
                    try { await step.ExecuteAsync(progress, ct); }
                    finally { active = false; }
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    if (attempts > maxRetries)
                    {
                        Log.Error("Boot", $"Step '{step.Description}' failed permanently after {attempts} attempt(s): {e.Message}");
                        _bus.Publish(new BootFailedEvent(step.Description, e));
                        throw;
                    }

                    var backoff = _settings.RetryDelaySeconds * attempts;
                    Log.Warning("Boot", $"Step '{step.Description}' failed (attempt {attempts}), retrying in {backoff:0.0}s: {e.Message}");
                    if (backoff > 0f)
                    {
                        await UniTask.Delay(TimeSpan.FromSeconds(backoff), DelayType.Realtime, PlayerLoopTiming.Update, ct);
                    }
                }
            }
        }
    }
}
