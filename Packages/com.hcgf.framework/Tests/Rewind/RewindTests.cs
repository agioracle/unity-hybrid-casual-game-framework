using System;
using NUnit.Framework;

namespace HCGF.Rewind.Tests
{
    public sealed class RewindTests
    {
        [Test]
        public void PreviewIsNonDestructiveUntilCommit()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new RewindTimeline<int>(1));
            var history = new RewindTimeline<int>(3);
            Assert.IsFalse(history.Begin());
            history.Reset(0);
            Assert.IsFalse(history.Begin());
            history.Record(1);
            history.Record(2);
            history.Record(3);
            Assert.IsTrue(history.Begin());
            Assert.IsFalse(history.Begin());
            Assert.Throws<InvalidOperationException>(() => history.Record(4));
            Assert.AreEqual(1, history.Seek(int.MaxValue));
            history.Cancel();
            history.Begin();
            Assert.AreEqual(3, history.Seek(0));
            Assert.IsFalse(history.Commit(out _));
            history.Begin();
            Assert.AreEqual(2, history.Seek(1));
            Assert.IsTrue(history.Commit(out int value));
            Assert.AreEqual(2, value);
            Assert.AreEqual(2, history.Count);
            history.Record(42);
            history.Begin();
            Assert.AreEqual(42, history.Seek(0));
            Assert.AreEqual(2, history.Seek(1));
            Assert.AreEqual(1, history.Seek(2));
            history.Reset(10);
            Assert.IsFalse(history.IsPreviewing);
            Assert.AreEqual(1, history.Count);
        }

        [Test]
        public void IdleFramesConsumeTimeAndSamplingDoesNotAllocate()
        {
            var history = new RewindTimeline<int>(251);
            history.Reset(1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) history.Record(2);
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, delta);
            history.Begin();
            Assert.AreEqual(2, history.Seek(500));
            Assert.AreEqual(250, history.Offset);
        }
    }
}
