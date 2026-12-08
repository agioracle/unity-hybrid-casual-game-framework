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
            public int Order => 0;
            public string Description { get; set; } = "step";
            public float Weight { get; set; } = 1;
            public bool Retryable => false;
            public int Calls;
            public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken token) { Calls++; return UniTask.CompletedTask; }
        }
        private sealed class Entry : IGameEntry
        { public UniTask OnBootCompletedAsync(CancellationToken token) => UniTask.CompletedTask; }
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
