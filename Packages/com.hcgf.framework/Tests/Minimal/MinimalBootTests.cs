using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Bootstrap;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class MinimalBootTests
    {
        [Test]
        public void CoreOnlyContainerBootsWithoutPlatformUiOrPreset()
        {
            var builder = new ContainerBuilder();
            var entry = new Entry();
            builder.RegisterInstance<IEventBus>(new EventBus());
            builder.RegisterInstance(new BootSettings());
            builder.RegisterInstance<IGameEntry>(entry);
            builder.Register<BootPipeline>(Lifetime.Singleton);
            using var container = builder.Build();
            container.Resolve<BootPipeline>().StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(entry.Started, Is.True);
            foreach (var reference in typeof(BootPipeline).Assembly.GetReferencedAssemblies())
                if (reference.Name.StartsWith("HCGF.", StringComparison.Ordinal))
                    Assert.That(reference.Name, Is.EqualTo("HCGF.Core"));
        }

        [Test]
        public void OnlyInstalledStepsExecuteInOrderBeforeEntry()
        {
            var order = new List<int>();
            var entry = new Entry(() => order.Add(3));
            var pipeline = new BootPipeline(new IBootStep[] { new Step(2, order), new Step(1, order) },
                new EventBus(), new BootSettings(0, 0), entry);
            pipeline.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, order);
        }

        [Test]
        public void InvalidRetryPolicyFailsBeforeBoot()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new BootSettings(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BootSettings(1, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BootSettings(1, float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BootSettings(1, -1));
        }

        [Test]
        public void ShutdownWaitsForLateBootStepAndDoesNotStartGame()
        {
            var step = new PendingStep(); var entry = new Entry();
            using var pipeline = new BootPipeline(new IBootStep[] { step }, new EventBus(), new BootSettings(), entry);
            var boot = pipeline.StartAsync(CancellationToken.None);
            var drain = pipeline.DrainAsync();
            Assert.IsFalse(drain.Status.IsCompleted());
            step.Completion.TrySetResult();
            drain.GetAwaiter().GetResult();
            Assert.Throws<OperationCanceledException>(() => boot.GetAwaiter().GetResult());
            Assert.IsFalse(entry.Started);
        }

        [Test]
        public void EntryFailureReportsItsStageAndNeverReportsCompletion()
        {
            var bus = new EventBus();
            string failed = null;
            var completed = 0;
            using var failure = bus.Subscribe<BootFailedEvent>(e => failed = e.Step);
            using var success = bus.Subscribe<GameEntryCompletedEvent>(_ => completed++);
            using var pipeline = new BootPipeline(Array.Empty<IBootStep>(), bus, new BootSettings(),
                new Entry(() => throw new InvalidOperationException("missing screen")));
            Assert.Throws<InvalidOperationException>(() => pipeline.StartAsync(default).GetAwaiter().GetResult());
            Assert.AreEqual(nameof(IGameEntry), failed);
            Assert.Zero(completed);
            using var retry = new BootPipeline(Array.Empty<IBootStep>(), bus, new BootSettings(), new Entry());
            retry.StartAsync(default).GetAwaiter().GetResult();
            Assert.AreEqual(1, completed);
        }

        private sealed class PendingStep : IBootStep
        {
            public readonly UniTaskCompletionSource Completion = new UniTaskCompletionSource();
            public int Order => 0;
            public string Description => "Late completion";
            public float Weight => 1;
            public bool Retryable => false;
            public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken ct) => Completion.Task;
        }

        private sealed class Entry : IGameEntry
        {
            private readonly Action _onStart;
            public bool Started { get; private set; }
            public Entry(Action onStart = null) => _onStart = onStart;
            public UniTask OnBootCompletedAsync(CancellationToken cancellationToken)
            {
                Started = true;
                _onStart?.Invoke();
                return UniTask.CompletedTask;
            }
        }

        private sealed class Step : IBootStep
        {
            private readonly List<int> _order;
            public int Order { get; }
            public string Description => "Test step";
            public float Weight => 1;
            public bool Retryable => false;
            public Step(int order, List<int> execution) { Order = order; _order = execution; }
            public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
            {
                _order.Add(Order);
                return UniTask.CompletedTask;
            }
        }
    }
}
