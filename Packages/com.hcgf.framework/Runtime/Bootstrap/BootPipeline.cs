using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.UI;
using VContainer;
using VContainer.Unity;

namespace HCGF.Bootstrap
{
    /// <summary>
    /// VContainer <see cref="IAsyncStartable"/> entry point that executes all registered <see cref="IBootStep"/>s
    /// in ascending <see cref="IBootStep.Order"/>, publishes weighted <see cref="BootProgressEvent"/>s, retries
    /// transient network steps, wires mini-game safe area, and finally hands control to <see cref="IGameEntry"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class BootPipeline : IAsyncStartable
    {
        private readonly IReadOnlyList<IBootStep> _steps;
        private readonly IGameEntry _gameEntry;
        private readonly IPlatformService _platform;
        private readonly IEventBus _bus;
        private readonly FrameworkSettings _settings;

        public const string MissingGameEntryMessage =
            "[HCGF.Bootstrap] Missing IGameEntry registration! Register your game's entry point inside ConfigureGame(IContainerBuilder), e.g.: " +
            "builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>();";

        [UnityEngine.Scripting.Preserve]
        public BootPipeline(
            IEnumerable<IBootStep> steps,
            IPlatformService platform,
            IEventBus bus,
            FrameworkSettings settings,
            IGameEntry gameEntry = null)
        {
            if (gameEntry == null)
                throw new InvalidOperationException(MissingGameEntryMessage);

            _steps = steps.OrderBy(s => s.Order).ToArray();
            _gameEntry = gameEntry;
            _platform = platform;
            _bus = bus;
            _settings = settings;
        }

        public async UniTask StartAsync(CancellationToken cancellation)
        {
            SafeAreaFitter.SafeAreaProvider = _platform.GetSafeArea;
            SafeAreaFitter.InvalidateAll();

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

                // Cysharp.Threading.Tasks.Progress.Create invokes synchronously on the caller thread
                // (avoids System.Progress<T>'s SynchronizationContext.Post allocation and out-of-order delivery).
                var progress = Cysharp.Threading.Tasks.Progress.Create<float>(p =>
                {
                    var clamped = p < 0f ? 0f : p > 1f ? 1f : p;
                    _bus.Publish(new BootProgressEvent(baseProgress + span * clamped, step.Description));
                });

                await ExecuteWithRetryAsync(step, progress, cancellation);
                // Refresh safe area once Platform init finishes and mini-game window metrics become available.
                if (step.Order == BootOrder.Platform) SafeAreaFitter.InvalidateAll();
                completedWeight += stepWeight;
            }

            SafeAreaFitter.InvalidateAll();
            _bus.Publish(new BootProgressEvent(1f, "Ready"));
            Log.Info("Boot", "All boot steps succeeded -> starting IGameEntry");
            await _gameEntry.OnBootCompletedAsync(cancellation);
        }

        private async UniTask ExecuteWithRetryAsync(IBootStep step, IProgress<float> progress, CancellationToken ct)
        {
            var attempts = 0;
            var maxRetries = step.Retryable ? Math.Max(0, _settings.maxStepRetries) : 0;

            while (true)
            {
                attempts++;
                try
                {
                    await step.ExecuteAsync(progress, ct);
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

                    var backoff = _settings.retryDelaySeconds * attempts;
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
