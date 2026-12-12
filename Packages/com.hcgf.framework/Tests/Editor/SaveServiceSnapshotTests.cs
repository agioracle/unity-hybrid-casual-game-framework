using System;
using System.Linq;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed partial class FrameworkEditModeTests
    {
        private SaveService SnapshotService(MemoryKeyValueStorage storage)
            => new SaveService(storage, new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, storage, new TestPlayerSession());
        [Serializable] private sealed class BenchData { public string text = ""; }
        private sealed class BenchModel : SaveableModel<BenchData>
        {
            public BenchModel(int id) => SaveKey = "bench_" + id;
            public override string SaveKey { get; }
            public int Length => Data.text.Length;
        }

        [TestCase(5, 10)]
        [TestCase(20, 100)]
        [TestCase(100, 1024)]
        public void CleanChecks_AreIndependentOfSnapshotBytes(int count, int kib)
        {
            // A synthetic store permits the 1 MiB stress case independently of host quotas.
            var storage = new MemoryKeyValueStorage { Limit = 4 * 1024 * 1024 };
            using var save = SnapshotService(storage);
            var models = new BenchModel[count];
            for (var i = 0; i < count; i++) save.Register(models[i] = new BenchModel(i));
            save.LoadAll();
            var batch = save.BeginBatch();
            var payload = new string('x', kib * 1024 / count);
            foreach (var model in models) batch.Edit(model).text = payload;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var start = GC.GetAllocatedBytesForCurrentThread();
            var result = save.Commit(batch);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            watch.Stop();
            Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
            save.SaveDirty();
            var clones = save.SnapshotCloneCount;
            start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 60; i++) save.SaveDirty();
            var idle = GC.GetAllocatedBytesForCurrentThread() - start;
            TestContext.WriteLine($"models={count} KiB={kib} commit_ms={watch.Elapsed.TotalMilliseconds:F2} allocated={(allocated > 0 ? allocated.ToString() : "unavailable")} cleanClones={save.SnapshotCloneCount - clones}");
            Assert.AreEqual(clones, save.SnapshotCloneCount);
            Assert.AreEqual(result.CommitId, save.CommittedSnapshot.commitId);
            Assert.Less(idle, 16384L, "Clean checks must not serialize the snapshot.");
            using var reopened = SnapshotService(storage);
            var last = new BenchModel(count - 1);
            reopened.Register(last);
            reopened.LoadAll();
            Assert.AreEqual(payload.Length, last.Length);
        }

        private sealed class OtherSaveModel : SaveableModel<SampleDto>
        {
            public override string SaveKey => "other";
            public int Value => Data.score;
            protected override SampleDto CreateDefaultData() => new SampleDto { score = 7 };
        }
        private sealed class ControlledModel : SaveableModel<SampleDto>
        {
            public override string SaveKey => "controlled";
            public int Value => Data.score;
            public void Change(int value) => Mutate(data => data.score = value);
            protected override void Validate(SampleDto data)
            { if (data.score < 0) throw new InvalidOperationException("Negative score."); }
        }
        [Serializable] private sealed class UnsupportedDto { public System.Collections.Generic.Dictionary<string, int> values = new System.Collections.Generic.Dictionary<string, int>(); }
        private sealed class UnsupportedModel : SaveableModel<UnsupportedDto>
        {
            public override string SaveKey => "unsupported";
            public int Value => Data.values.TryGetValue("coin", out var value) ? value : 0;
            public void Change(int value) => Mutate(data => data.values["coin"] = value);
        }
        // A fixed external-codec example: dictionary support is explicit and must survive non-default round trips.
        private sealed class DictionaryCodec : ISerializer
        {
            [Serializable] private sealed class Packed { public string[] keys; public int[] values; }
            public string Serialize<T>(T value)
            {
                if (value is UnsupportedDto data) return UnityEngine.JsonUtility.ToJson(new Packed { keys = data.values.Keys.ToArray(), values = data.values.Values.ToArray() });
                return UnityEngine.JsonUtility.ToJson(value);
            }
            public T Deserialize<T>(string payload)
            {
                if (typeof(T) != typeof(UnsupportedDto)) return UnityEngine.JsonUtility.FromJson<T>(payload);
                var packed = UnityEngine.JsonUtility.FromJson<Packed>(payload); var data = new UnsupportedDto();
                for (var i = 0; i < packed.keys.Length; i++) data.values.Add(packed.keys[i], packed.values[i]);
                return (T)(object)data;
            }
        }
        [Test]
        public void CustomDictionaryCodec_ModelSubclassAndLateRegistrationRoundTripNonDefaultValues()
        {
            var storage = new MemoryKeyValueStorage(); var codec = new DictionaryCodec();
            using (var save = new SaveService(storage, codec, new EventBus(), new SaveSettings { autoSaveInterval = 0 }, storage, new TestPlayerSession()))
            {
                save.LoadAll(); var model = new UnsupportedModel(); save.Register(model);
                model.Change(419); save.SaveDirty(); Assert.IsFalse(model.IsDirty);
            }
            using var reopened = new SaveService(storage, codec, new EventBus(), new SaveSettings { autoSaveInterval = 0 }, storage, new TestPlayerSession());
            var restored = new UnsupportedModel(); reopened.Register(restored); reopened.LoadAll(); Assert.AreEqual(419, restored.Value);
            var batch = reopened.BeginBatch(); batch.Edit(restored).values["coin"] = 421;
            Assert.AreEqual(SaveCommitStatus.Committed, reopened.Commit(batch).Status); Assert.AreEqual(421, restored.Value);
        }
        [Test]
        public void SnapshotService_DefaultSerializerRejectsLossyDictionaryBeforeImport()
        {
            var storage = new MemoryKeyValueStorage(); using var save = SnapshotService(storage);
            Assert.Throws<NotSupportedException>(() => save.Register(new UnsupportedModel()));
            Assert.IsFalse(storage.HasKey("unsupported"));
        }
        [Test]
        public void SnapshotService_ControlledMutationAndLegacyBypassAreGuarded()
        {
            var storage = new MemoryKeyValueStorage(); var save = SnapshotService(storage); var model = new ControlledModel();
            Assert.Throws<InvalidOperationException>(() => model.Change(1)); save.Register(model);
            Assert.Throws<InvalidOperationException>(() => model.Change(1)); save.LoadAll();
            var revision = model.Revision; model.Change(3);
            Assert.AreEqual(revision + 1, model.Revision); Assert.IsTrue(model.IsDirty);
            Assert.Throws<InvalidOperationException>(() => model.Change(-1)); Assert.AreEqual(3, model.Value);
            Assert.Throws<InvalidOperationException>(() => model.Save(storage, new JsonUtilitySerializer()));
            Assert.Throws<InvalidOperationException>(() => model.Load(storage, new JsonUtilitySerializer()));
            Assert.Throws<InvalidOperationException>(() => model.Reset());
            using var second = SnapshotService(new MemoryKeyValueStorage());
            Assert.Throws<InvalidOperationException>(() => second.Register(model));
            save.Dispose(); Assert.Throws<ObjectDisposedException>(() => model.Change(4)); Assert.AreEqual(3, model.Value);
        }
        [Test]
        public void SnapshotService_RepeatedLoadDoesNotDiscardDirtyProgress_AndLateRegisterOnlyLoadsAddedModel()
        {
            var storage = new MemoryKeyValueStorage();
            using var save = SnapshotService(storage); var model = new SampleSaveModel(); save.Register(model); save.LoadAll();
            model.Score = 91; save.LoadAll(); Assert.AreEqual(91, model.Score); Assert.IsTrue(model.IsDirty);
            var other = new OtherSaveModel(); save.Register(other); Assert.AreEqual(91, model.Score); Assert.AreEqual(7, other.Value);
            Assert.IsTrue(save.CommittedSnapshot.entries.Exists(e => e.saveKey == "other"));
            using var restarted = SnapshotService(storage); var restored = new SampleSaveModel(); restarted.Register(restored); restarted.LoadAll();
            Assert.AreEqual(91, restored.Score);
        }
        [Test]
        public void SnapshotService_ModuleRemovalAndReinstallation_PreservesUnknownPayload()
        {
            var storage = new MemoryKeyValueStorage();
            using (var save = SnapshotService(storage))
            { var model = new SampleSaveModel(); save.Register(model); save.LoadAll(); model.Score = 54; save.SaveAll(); }
            using (var removed = SnapshotService(storage))
            { removed.Register(new OtherSaveModel()); removed.LoadAll(); removed.SaveAll(); Assert.AreEqual(2, removed.CommittedSnapshot.entries.Count); }
            using var returned = SnapshotService(storage); var restored = new SampleSaveModel(); returned.Register(restored); returned.LoadAll();
            Assert.AreEqual(54, restored.Score);
        }
        [Test]
        public void SnapshotService_ResetPreservesWatermarkAndLegacySourceCannotResurrect()
        {
            var storage = new MemoryKeyValueStorage(); storage.SetString("test.reactive_score", "{\"score\":91}");
            string importId;
            using (var model = new ReactiveScoreSaveModel())
            using (var save = SnapshotService(storage))
            {
                save.Register(model); save.LoadAll(); Assert.AreEqual(91, model.Score.CurrentValue); importId = save.CommittedSnapshot.importId;
                var session = new TestPlayerSession(); save.ResetProgress(session.Current.Scope, 0);
                Assert.AreEqual(0, model.Score.CurrentValue); Assert.AreEqual(1, save.CommittedSnapshot.epoch);
                Assert.AreEqual(importId, save.CommittedSnapshot.importId); Assert.IsTrue(storage.HasKey(model.SaveKey));
                Assert.Throws<InvalidOperationException>(() => save.ResetProgress(session.Current.Scope, 0));
            }
            using var reset = new ReactiveScoreSaveModel(); using var restarted = SnapshotService(storage);
            restarted.Register(reset); restarted.LoadAll(); Assert.AreEqual(0, reset.Score.CurrentValue);
        }
        [Test]
        public void SnapshotService_ProtectedPendingRecordBlocksResetWithoutChangingSnapshot()
        {
            var storage = new MemoryKeyValueStorage();
            using (var save = SnapshotService(storage)) { save.Register(new SampleSaveModel()); save.LoadAll(); }
            var scope = new TestPlayerSession().Current.Scope;
            var journal = new SnapshotJournal(storage, scope, SaveSettings.DefaultIntegritySalt); journal.Load();
            var candidate = journal.CreateCandidate(); candidate.recovery.Add(new ProtectedSaveRecord { kind = "purchase", id = "pending", payload = "receipt", blocksReset = true });
            journal.Commit(candidate); var committedId = journal.Committed.commitId;
            using var reopened = SnapshotService(storage); reopened.Register(new SampleSaveModel()); reopened.LoadAll();
            Assert.Throws<InvalidOperationException>(() => reopened.ResetProgress(scope, 0));
            Assert.AreEqual(committedId, reopened.CommittedSnapshot.commitId); Assert.AreEqual(1, reopened.CommittedSnapshot.recovery.Count);
        }
        [Test]
        public void SnapshotService_PreLoadAndDisposedWritesAreRejected()
        {
            var save = SnapshotService(new MemoryKeyValueStorage()); save.Register(new SampleSaveModel());
            Assert.Throws<InvalidOperationException>(() => save.SaveAll()); Assert.Throws<InvalidOperationException>(() => save.BeginBatch());
            save.LoadAll(); save.Dispose();
            Assert.Throws<ObjectDisposedException>(() => save.SaveAll()); Assert.Throws<ObjectDisposedException>(() => save.LoadAll());
        }
    }
}
