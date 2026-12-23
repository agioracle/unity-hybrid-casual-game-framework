using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Bootstrap;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using NUnit.Framework;
namespace HCGF.Tests
{
    public sealed class BootContractTests
    {
        private sealed class Step : IBootStep
        {
            public int Order { get; set; }
            public Func<UniTask> Execute;
            public string Description { get; set; } = "step";
            public float Weight { get; set; } = 1;
            public bool Retryable { get; set; }
            public int Calls;
            public IProgress<float> Progress;
            public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken token) { Calls++; Progress = progress; return Execute?.Invoke() ?? UniTask.CompletedTask; }
        }
        private sealed class Entry : IGameEntry
        {
            public int Calls;
            public UniTask OnBootCompletedAsync(CancellationToken token) { Calls++; return UniTask.CompletedTask; }
        }

        [Test]
        public void Timing_EntryAndBootUseOneAnonymousRequest()
        {
            var previous = HCGF.Core.Log.TimingsEnabled;
            HCGF.Core.Log.TimingsEnabled = false;
            try
            {
                HCGF.Core.Log.TimingsEnabled = true;
                var entry = new Entry();
                using var pipeline = new BootPipeline(new[] { new Step { Description = "private-marker" } },
                    new EventBus(), new BootSettings(), entry);
                pipeline.StartAsync(default).GetAwaiter().GetResult();
                Assert.AreEqual(1, entry.Calls);
                var report = HCGF.Core.Log.TimingReport();
                StringAssert.DoesNotContain("private-marker", report);
                var rows = report.Split('\n');
                Assert.AreEqual(3, rows.Length);
                StringAssert.Contains(" Entry Ok ", rows[1]);
                StringAssert.Contains(" Boot Ok ", rows[2]);
                Assert.AreEqual(rows[1].Split(' ')[0], rows[2].Split(' ')[0]);
            }
            finally { HCGF.Core.Log.TimingsEnabled = false; HCGF.Core.Log.TimingsEnabled = previous; }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DependenciesMustCompleteBeforeReadersAndEntry(bool earlyReader)
        {
            var trace = new System.Collections.Generic.List<string>();
            Step Require(string name, int order, string previous = null) => new Step
            {
                Description = name, Order = order, Execute = () =>
                {
                    if (previous != null && !trace.Contains(previous))
                        throw new InvalidOperationException("Missing " + previous);
                    trace.Add(name);
                    return UniTask.CompletedTask;
                }
            };
            var entry = new Entry();
            var steps = new[] {
                Require("reader", earlyReader ? BootOrder.Save - 1 : BootOrder.Services, "save"),
                Require("save", BootOrder.Save, "platform"), Require("platform", BootOrder.Platform)
            };
            using var pipeline = new BootPipeline(steps, new EventBus(), new BootSettings(), entry);
            if (earlyReader)
            {
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                    "[Boot] Step 'reader' failed permanently after 1 attempt(s): Missing save");
                Assert.Throws<InvalidOperationException>(() => pipeline.StartAsync(default).GetAwaiter().GetResult());
                CollectionAssert.AreEqual(new[] { "platform" }, trace);
                Assert.AreEqual(0, entry.Calls);
                return;
            }
            pipeline.StartAsync(default).GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { "platform", "save", "reader" }, trace);
            Assert.AreEqual(1, entry.Calls);
        }

        [Test]
        public void ShutdownDuringReadyNotificationPreventsEntry()
        {
            var bus = new EventBus();
            var entry = new Entry();
            using var pipeline = new BootPipeline(new[] { new Step() }, bus, new BootSettings(), entry);
            using var handler = bus.Subscribe<BootProgressEvent>(e => { if (e.Description == "Ready") pipeline.StopAccepting(); });
            Assert.Catch<OperationCanceledException>(() => pipeline.StartAsync(default).GetAwaiter().GetResult());
            pipeline.DrainAsync().GetAwaiter().GetResult();
            Assert.AreEqual(0, entry.Calls);
        }

        [Test]
        public void LateProgressCannotReplaceReadyOrNotifyAfterShutdown()
        {
            var step = new Step();
            var bus = new EventBus();
            var updates = 0;
            using var handler = bus.Subscribe<BootProgressEvent>(_ => updates++);
            using var pipeline = new BootPipeline(new[] { step }, bus, new BootSettings(), new Entry());
            pipeline.StartAsync(default).GetAwaiter().GetResult();
            Assert.AreEqual(2, updates);
            step.Progress.Report(0.5f);
            pipeline.DrainAsync().GetAwaiter().GetResult();
            step.Progress.Report(1f);
            Assert.AreEqual(2, updates);
        }

        [Test]
        public void RetryIgnoresPreviousProgressAndPublishesCurrentProgress()
        {
            var step = new Step { Retryable = true };
            IProgress<float> previous = null;
            step.Execute = () =>
            {
                if (step.Calls == 1)
                {
                    previous = step.Progress;
                    throw new InvalidOperationException("transient");
                }
                previous.Report(0.25f);
                step.Progress.Report(0.75f);
                return UniTask.CompletedTask;
            };
            var bus = new EventBus();
            var updates = new System.Collections.Generic.List<float>();
            using var handler = bus.Subscribe<BootProgressEvent>(e => updates.Add(e.Progress));
            using var pipeline = new BootPipeline(new[] { step }, bus, new BootSettings(1, 0), new Entry());
            pipeline.StartAsync(default).GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { 0f, 0.75f, 1f }, updates);
        }

        [Test]
        public void ShutdownJoinsInFlightBootStepOnce()
        {
            var gate = new UniTaskCompletionSource();
            var step = new Step { Execute = () => gate.Task };
            var entry = new Entry();
            using var pipeline = new BootPipeline(new[] { step }, new EventBus(), new BootSettings(), entry);
            var start = pipeline.StartAsync(default);
            var first = pipeline.DrainAsync();
            var second = pipeline.DrainAsync();
            Assert.IsFalse(first.Status.IsCompleted());
            gate.TrySetResult();
            Assert.Catch<OperationCanceledException>(() => start.GetAwaiter().GetResult());
            first.GetAwaiter().GetResult();
            second.GetAwaiter().GetResult();
            Assert.AreEqual(1, step.Calls);
            Assert.AreEqual(0, entry.Calls);
        }

        [TestCase(0f)] [TestCase(-1f)] [TestCase(float.NaN)] [TestCase(float.PositiveInfinity)]
        public void InvalidWeightFailsBeforeExecutingAnyStep(float weight)
        {
            var step = new Step { Weight = weight };
            Assert.Throws<ArgumentException>(() => new BootPipeline(new[] { step }, new EventBus(), new BootSettings(), new Entry()));
            Assert.AreEqual(0, step.Calls);
        }
        [Test]
        public void DuplicateIdentityRejected_ButEqualOrdersAreAllowed()
        {
            var a = new Step(); var b = new Step();
            Assert.Throws<ArgumentException>(() => new BootPipeline(new[] { a, a }, new EventBus(), new BootSettings(), new Entry()));
            b.Description = "second";
            using var pipeline = new BootPipeline(new[] { a, b }, new EventBus(), new BootSettings(), new Entry());
            pipeline.StartAsync(default).GetAwaiter().GetResult();
            Assert.AreEqual(1, a.Calls); Assert.AreEqual(1, b.Calls);
        }
    }
}
