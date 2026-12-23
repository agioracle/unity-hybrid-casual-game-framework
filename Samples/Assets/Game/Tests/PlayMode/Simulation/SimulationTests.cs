using System.Collections;
using Game.Gameplay.Simulation;
using HCGF.Core.Commands;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Simulation.Tests
{
    public sealed class SimulationTests
    {
        private sealed class Hit : IUndoableCommand
        {
            public int Hp = 100;
            public void Execute() => Hp -= 20;
            public void Undo() => Hp += 20;
        }

        private GameObject _player;
        private Rigidbody _body;
        private RewindExample _sample;

        [SetUp]
        public void Setup()
        {
            _player = new GameObject("Rewind fixture");
            _body = _player.AddComponent<Rigidbody>();
            _body.useGravity = false;
            _sample = _player.AddComponent<RewindExample>();
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(_player);

        [Test]
        public void RestoreMustCommitSameOffset()
        {
            int value = 0;
            var commands = new CommandHistory();
            LocalHistory<int> level = null;
            level = new LocalHistory<int>(commands, 5, () => value, frame =>
            {
                value = frame;
                level.Seek(0);
                level.Seek(2);
            }, true);
            level.Execute(new Hit());
            value = 1;
            level.Record();
            value = 2;
            level.Record();
            Assert.IsTrue(level.Begin());
            Assert.AreEqual(1, level.Seek(1));
            Assert.IsTrue(level.Commit());
            Assert.AreEqual(1, value);
            Assert.IsFalse(commands.CanUndo);
            Assert.IsTrue(level.Begin());
            Assert.AreEqual(value, level.Seek(0));
            Assert.AreEqual(0, level.Seek(1));
        }

        [UnityTest]
        public IEnumerator ThrowingObserverMustReleaseBody()
        {
            yield return new WaitForFixedUpdate();
            _body.position = Vector3.up;
            _body.velocity = Vector3.right;
            _body.angularVelocity = Vector3.forward;
            _body.interpolation = RigidbodyInterpolation.Interpolate;
            int cancellations = 0;
            System.Action<bool> observer = active =>
            {
                if (active) throw new System.InvalidOperationException("start failed");
                cancellations++;
            };
            _sample.PreviewChanged += observer;
            Assert.Throws<System.InvalidOperationException>(() => _sample.BeginPreview());
            Assert.IsFalse(_sample.Previewing);
            Assert.IsTrue(_sample.CanAct);
            Assert.IsFalse(_body.isKinematic);
            Assert.IsTrue(_body.detectCollisions);
            Assert.AreEqual(RigidbodyInterpolation.Interpolate, _body.interpolation);
            Assert.AreEqual(Vector3.up, _body.position);
            Assert.AreEqual(Vector3.right, _body.velocity);
            Assert.AreEqual(Vector3.forward, _body.angularVelocity);
            Assert.AreEqual(1, cancellations);
            _sample.PreviewChanged -= observer;

            System.Action<bool> failBoth = active =>
            {
                if (!active) Assert.IsFalse(_sample.BeginPreview());
                throw new System.InvalidOperationException(active ? "start" : "cancel");
            };
            _sample.PreviewChanged += failBoth;
            var errors = Assert.Throws<System.AggregateException>(() => _sample.BeginPreview());
            Assert.AreEqual("start", errors.InnerExceptions[0].Message);
            Assert.AreEqual("cancel", errors.InnerExceptions[1].Message);
            Assert.IsFalse(_body.isKinematic);
            Assert.IsTrue(_body.detectCollisions);
            _sample.PreviewChanged -= failBoth;
            Assert.IsTrue(_sample.BeginPreview());
            _sample.FinishPreview(false);
        }

        [Test]
        public void SharedCommitInvalidatesBothStacksButCancelPreservesThem()
        {
            var hit = new Hit();
            var commands = new CommandHistory(2);
            var level = new LocalHistory<int>(commands, 4, () => hit.Hp, hp => hit.Hp = hp, true);
            level.Execute(hit);
            level.Record();
            level.Execute(hit);
            level.Record();
            level.Begin();
            Assert.AreEqual(80, level.Seek(1));
            Assert.IsFalse(level.Undo());
            level.Cancel();
            Assert.AreEqual(60, hit.Hp);
            Assert.AreEqual(2, commands.UndoCount);
            level.Begin();
            level.Seek(1);
            Assert.IsTrue(level.Commit());
            Assert.AreEqual(80, hit.Hp);
            Assert.IsFalse(level.Undo());
            Assert.IsFalse(level.Redo());
            level.Execute(hit);
            level.Record();
            Assert.IsTrue(level.Undo());
            Assert.IsFalse(level.Begin());
            Assert.IsTrue(level.Redo());
            Assert.IsFalse(level.Begin());
            level.Seal();
            Assert.IsFalse(level.Execute(hit));
        }

        [Test]
        public void ForagerConsumesOnlyAtCooldownBoundaries()
        {
            var agent = new Forager(_player.transform, null, 2, 1f, 0.25f);
            for (var tick = 0; tick < 12; tick++)
            {
                agent.Step(0.25f);
                Assert.AreEqual(tick < 4 ? 1 : 0, agent.Food, "tick " + tick);
                if (tick == 0) Assert.AreEqual(0.7f, agent.Hunger, 0.00001f);
            }
            Assert.AreEqual(0.4275f, agent.Hunger, 0.00001f);
        }

        [Test]
        public void ForagerLongDecisionIntervalStillLeavesAnIdleDecision()
        {
            var agent = new Forager(_player.transform, null, 2, 2f, 1f);
            agent.Step(1f);
            Assert.AreEqual(1, agent.Food);
            agent.Step(1f);
            Assert.AreEqual(1, agent.Food);
            agent.Step(1f);
            Assert.AreEqual(0, agent.Food);
            Assert.AreEqual(0.42f, agent.Hunger, 0.00001f);
        }

        [Test]
        public void RefreshDoesNotConsumeTwiceAndMissingTargetIsSafe()
        {
            var agent = new Forager(_player.transform, null, 3, 1);
            agent.Step(0.02f);
            agent.Refresh();
            for (int i = 0; i < 40; i++) agent.Step(0.02f);
            Assert.AreEqual(2, agent.Food);
            for (int i = 0; i < 40; i++) agent.Step(0.02f);
            Assert.AreEqual(1, agent.Food);
        }

        [UnityTest]
        public IEnumerator StepChangePreservesCommandsAndSealSurvivesResume()
        {
            var hit = new Hit();
            var original = Time.fixedDeltaTime;
            try
            {
                _sample.Execute(hit);
                Time.fixedDeltaTime = original * 0.75f;
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(_sample.Undo());
                Assert.AreEqual(100, hit.Hp);
                _sample.Seal();
                _sample.SetPaused(false);
                Assert.IsFalse(_sample.Redo());
                Assert.IsFalse(_sample.BeginPreview());
            }
            finally { Time.fixedDeltaTime = original; }
        }

        [Test]
        public void ObserverFailureLocksSharedHistory()
        {
            var hit = new Hit();
            var commands = new CommandHistory();
            var level = new LocalHistory<int>(commands, 4, () => hit.Hp, hp => hit.Hp = hp, true);
            level.Execute(hit);
            level.Record();
            level.Begin();
            level.Seek(1);
            commands.Changed += () => throw new System.InvalidOperationException();
            Assert.Throws<System.InvalidOperationException>(() => level.Commit());
            Assert.IsFalse(level.CanAct);
            Assert.IsFalse(level.Begin());
        }

        [UnityTest]
        public IEnumerator IndependentRewindRestoresVelocityAndPreservesRedo()
        {
            var hit = new Hit();
            _sample.Execute(hit);
            _sample.Execute(hit);
            _sample.Undo();
            _body.velocity = Vector3.right;
            _body.angularVelocity = Vector3.up;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            _body.velocity = Vector3.left;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_sample.BeginPreview());
            Assert.IsFalse(_sample.Redo());
            Assert.IsFalse(_sample.Execute(hit));
            Assert.IsTrue(_body.isKinematic);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_sample.FinishPreview(true));
            Assert.IsFalse(_body.isKinematic);
            Assert.IsTrue(_body.detectCollisions);
            Assert.Greater(_body.velocity.x, 0);
            Assert.Greater(_body.angularVelocity.y, 0);
            Assert.IsTrue(_sample.Redo());
            Assert.AreEqual(60, hit.Hp);
            Assert.IsFalse(_sample.Redo());
            _sample.Undo();
            _sample.Execute(hit);
            Assert.IsFalse(_sample.Redo());
        }

        [UnityTest]
        public IEnumerator BlockedLandingPauseAndDisableRestoreOriginalControl()
        {
            _body.isKinematic = true;
            _body.interpolation = RigidbodyInterpolation.Interpolate;
            _body.position = Vector3.up;
            yield return new WaitForFixedUpdate();
            _sample.CanOccupy = (_, __) => false;
            Assert.IsTrue(_sample.BeginPreview());
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_sample.FinishPreview(true));
            Assert.AreEqual(Vector3.up, _body.position);
            Assert.IsTrue(_sample.BeginPreview());
            _sample.SetPaused(true);
            Assert.IsFalse(_sample.Previewing);
            Assert.IsFalse(_sample.BeginPreview());
            _sample.SetPaused(false);
            Assert.IsTrue(_sample.BeginPreview());
            _player.SetActive(false);
            Assert.IsTrue(_body.isKinematic);
            Assert.AreEqual(RigidbodyInterpolation.Interpolate, _body.interpolation);
            _player.SetActive(true);
            Assert.IsFalse(_sample.BeginPreview());
        }
    }
}
