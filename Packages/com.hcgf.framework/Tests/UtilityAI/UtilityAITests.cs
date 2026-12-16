using System;
using NUnit.Framework;

namespace HCGF.UtilityAI.Tests
{
    public sealed class UtilityAITests
    {
        private sealed class Choice : UtilityActionBase<float>
        {
            public int Starts, Steps, Stops;
            public Choice(params IConsideration<float>[] factors) : base(factors) { }
            public bool FailEntry;
            public override void Enter()
            {
                Starts++;
                if (FailEntry) throw new InvalidOperationException("entry failed");
            }
            public override void Tick(float dt) => Steps++;
            public override void Exit() => Stops++;
        }

        [Test]
        public void FailedEnterMustNotTickAndCanRetry()
        {
            var action = new Choice(new FixedConsideration<float>(1)) { FailEntry = true };
            var brain = new UtilityReasoner<float>(action);
            Assert.Throws<InvalidOperationException>(() => brain.Decide(1));
            brain.Tick(1);
            Assert.AreEqual(0, action.Steps);
            Assert.IsNull(brain.Current);
            action.FailEntry = false;
            brain.Decide(1);
            brain.Tick(1);
            Assert.AreEqual(2, action.Starts);
            Assert.AreEqual(1, action.Steps);
            Assert.AreSame(action, brain.Current);
        }

        [Test]
        public void StableWinnerEntersOnceAndExitsWhenAllScoresVanish()
        {
            var curve = new CurveConsideration<float>(x => x, 0, 10, t => t);
            var first = new Choice(curve, new FixedConsideration<float>(0.5f));
            var second = new Choice(curve, new FixedConsideration<float>(0.5f));
            var ai = new UtilityReasoner<float>(first, second);
            Assert.IsTrue(ai.TrySelect(5, out var selected, out var score));
            Assert.AreSame(first, selected);
            Assert.AreEqual(0.25f, score);
            ai.Decide(15);
            ai.Tick(1);
            ai.Decide(15);
            ai.Decide(-1);
            ai.Tick(1);
            Assert.IsNull(ai.Current);
            Assert.AreEqual(1, first.Starts);
            Assert.AreEqual(1, first.Steps);
            Assert.AreEqual(1, first.Stops);
            Assert.AreEqual(0, second.Starts);
        }

        [Test]
        public void InvalidFactorsAndZeroCannotWin()
        {
            Assert.Throws<ArgumentException>(() => new Choice());
            Assert.Throws<ArgumentOutOfRangeException>(() => new CurveConsideration<float>(x => x, 2, 2, t => t));
            var zero = new Choice(new FixedConsideration<float>(0),
                new CurveConsideration<float>(x => throw new Exception(), 0, 1, t => t));
            var invalid = new Choice(new CurveConsideration<float>(x => x, 0, 1, t => float.NaN));
            Assert.IsFalse(new UtilityReasoner<float>(zero, invalid).TrySelect(1, out _, out _));
        }

        [Test]
        public void DecisionLoopDoesNotAllocate()
        {
            var ai = new UtilityReasoner<float>(new Choice(new CurveConsideration<float>(x => x, 0, 1, t => t)));
            ai.Decide(1);
            ai.Tick(1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                ai.Decide(1);
                ai.Tick(1);
            }
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, delta);
        }
    }
}
