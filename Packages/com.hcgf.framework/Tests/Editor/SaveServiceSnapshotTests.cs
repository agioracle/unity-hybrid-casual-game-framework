using System;
using System.IO;
using System.Linq;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed partial class FrameworkEditModeTests
    {
        private SaveService SnapshotService(MemoryKeyValueStorage storage, bool importGuest = false)
            => new SaveService(storage, new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0, importUnscopedGuestSaves = importGuest }, storage, new TestPlayerSession());
        private sealed class FaultStore : ISaveSnapshotStore
        {
            private readonly MemoryKeyValueStorage _memory = new MemoryKeyValueStorage();
            public bool FailCapacityAfterWrite, FailCapacity;
            public SnapshotStoreCapabilities Capabilities => FailCapacity ? throw new IOException("offline") : _memory.Capabilities;
            public bool ReadFailure;
            public bool LostAck;
            public int Writes;
            public string Read(string key) => ReadFailure ? throw new IOException("read failed") : _memory.Read(key);
            public SaveCommitStatus Write(string key, string value)
            {
                Writes++;
                var result = _memory.Write(key, value);
                if (FailCapacityAfterWrite) FailCapacity = true;
                return LostAck ? SaveCommitStatus.Indeterminate : result;
            }
        }

        [Test]
        public void ReplacementStoreRecoversSameCommitAndNeverWritesOnReadFailure()
        {
            var store = new FaultStore();
            var legacy = new MemoryKeyValueStorage();
            SaveService Open() => new SaveService(legacy, new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, store, new TestPlayerSession());
            string commit;
            using (var save = Open())
            {
                var model = new SampleSaveModel();
                save.Register(model);
                save.LoadAll();
                var batch = save.BeginBatch();
                batch.Edit(model).score = 73;
                store.LostAck = true;
                Assert.AreEqual(SaveCommitStatus.Indeterminate, save.Commit(batch).Status);
                Assert.IsTrue(save.RecoveryRequired);
                Assert.AreNotEqual(73, model.Score);
                store.LostAck = false;
                Assert.AreEqual(SaveCommitStatus.Committed, save.RecoverPending().Status);
                Assert.AreEqual(73, model.Score);
                commit = save.CommittedSnapshot.commitId;
            }
            var writes = store.Writes;
            store.ReadFailure = true;
            var failed = Open();
            failed.Register(new SampleSaveModel());
            Assert.Throws<IOException>(failed.LoadAll);
            Assert.IsFalse(failed.IsLoaded);
            Assert.IsTrue(failed.RecoveryRequired);
            // A failed scope must report the unresolved load even during disposal.
            Assert.Throws<InvalidOperationException>(failed.Dispose);
            Assert.AreEqual(writes, store.Writes);
            store.ReadFailure = false;
            using var reopened = Open();
            var restored = new SampleSaveModel();
            reopened.Register(restored);
            reopened.LoadAll();
            Assert.AreEqual(commit, reopened.CommittedSnapshot.commitId);
            Assert.AreEqual(73, restored.Score);
        }

        [Serializable] private sealed class BenchData { public string text = ""; }
        private sealed class BenchModel : SaveableModel<BenchData>
        {
            public BenchModel(int id) => SaveKey = "bench_" + id;
            public override string SaveKey { get; }
            public int Length => Data.text.Length;
        }

        [Test]
        public void Timing_LostAckBlindControl()
        {
            var store = new FaultStore();
            using var save = new SaveService(new MemoryKeyValueStorage(), new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, store, new TestPlayerSession());
            var model = new BenchModel(0);
            save.Register(model);
            save.LoadAll();
            var lost = new Random().Next(5);
            var notifications = 0;
            var previous = Log.TimingsEnabled;
            Log.TimingsEnabled = false;
            try
            {
                Log.TimingsEnabled = true;
                for (var i = 0; i < 5; i++)
                {
                    var batch = save.BeginBatch();
                    batch.Edit(model).text = "canary:account/token/receipt/body" + i;
                    batch.NotifyAfterCommit(() => notifications++);
                    store.LostAck = i == lost;
                    var result = save.Commit(batch);
                    if (store.LostAck)
                    {
                        Assert.AreEqual(SaveCommitStatus.Indeterminate, result.Status);
                        Assert.AreEqual(i, notifications);
                        Assert.IsTrue(save.RecoveryRequired);
                        store.LostAck = false;
                        var recovered = save.RecoverPending();
                        Assert.AreEqual(SaveCommitStatus.Committed, recovered.Status);
                        Assert.AreEqual(result.CommitId, recovered.CommitId);
                    }
                    else Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
                    Assert.AreEqual(i + 1, notifications);
                    StringAssert.DoesNotContain(result.CommitId, Log.TimingReport());
                }
                var report = Log.TimingReport();
                StringAssert.DoesNotContain("test-owner", report);
                StringAssert.DoesNotContain("canary", report);
                StringAssert.Contains("dropped=0 missing=0", report);
                Assert.IsFalse(save.RecoveryRequired);
                TestContext.WriteLine(report);
                TestContext.WriteLine("fault_position=" + lost);
            }
            finally { Log.TimingsEnabled = false; Log.TimingsEnabled = previous; }
        }

        [Test]
        public void Timing_OffFullThrowAndRestartPreserveResults()
        {
            var previous = Log.TimingsEnabled;
            Log.TimingsEnabled = false;
            try
            {
                var memory = new MemoryKeyValueStorage();
                using var save = SnapshotService(memory);
                var model = new SampleSaveModel();
                save.Register(model);
                save.LoadAll();
                int completed = 0;
                void Submit()
                {
                    var batch = save.BeginBatch();
                    batch.Edit(model).score++;
                    batch.NotifyAfterCommit(() => completed++);
                    Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
                    Assert.AreEqual(completed, model.Score);
                }
                Submit();
                Assert.AreEqual("HCGF_TIMING disabled", Log.TimingReport());
                Log.TimingsEnabled = true;
                var id = Log.TimingReport().Split(' ')[2];
                OperationTiming.TestBeforeRecord = () => throw new Exception("secret-marker");
                Submit();
                StringAssert.Contains("count=0 dropped=0 missing=7", Log.TimingReport());
                OperationTiming.TestBeforeRecord = null;
                for (int i = 0; i < 20; i++) Submit();
                var report = Log.TimingReport();
                StringAssert.Contains("count=128 dropped=12 missing=7", report);
                Assert.AreEqual(129, report.Split('\n').Length);
                StringAssert.DoesNotContain("secret-marker", report);
                Log.TimingsEnabled = false;
                Log.TimingsEnabled = true;
                StringAssert.DoesNotContain(id, Log.TimingReport());
                StringAssert.Contains("count=0 dropped=0 missing=0", Log.TimingReport());
                Submit();
                Assert.AreEqual(23, model.Score);
                var stale = save.BeginBatch();
                stale.Edit(model).score = 99;
                model.Score = 24;
                Assert.Throws<InvalidOperationException>(() => save.Commit(stale));
                StringAssert.Contains(" Prepare Failed ", Log.TimingReport());
                Assert.AreEqual(24, model.Score);
                Assert.AreEqual(23, completed);
            }
            finally
            {
                OperationTiming.TestBeforeRecord = null;
                Log.TimingsEnabled = false;
                Log.TimingsEnabled = previous;
            }
        }

        [Test]
        public void Timing_RecoveryCannotCrossCaptureWindows()
        {
            var store = new FaultStore();
            using var save = new SaveService(new MemoryKeyValueStorage(), new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, store, new TestPlayerSession());
            var model = new SampleSaveModel();
            save.Register(model);
            save.LoadAll();
            var previous = Log.TimingsEnabled;
            try
            {
                Log.TimingsEnabled = true;
                store.LostAck = true;
                var batch = save.BeginBatch();
                batch.Edit(model).score = 42;
                var pending = save.Commit(batch);
                Assert.AreEqual(SaveCommitStatus.Indeterminate, pending.Status);
                Log.TimingsEnabled = false;
                Log.TimingsEnabled = true;
                store.LostAck = false;
                var result = save.RecoverPending();
                Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
                Assert.AreEqual(pending.CommitId, result.CommitId);
                Assert.AreEqual(42, model.Score);
                StringAssert.Contains("count=0 dropped=0 missing=0", Log.TimingReport());
            }
            finally { Log.TimingsEnabled = false; Log.TimingsEnabled = previous; }
        }

        private sealed class BadMessage : Exception
        {
            public override string Message => throw new InvalidOperationException("sensitive");
        }

        [Test]
        public void Timing_PostCommitObserverFaultCannotSkipNextNotification()
        {
            using var save = SnapshotService(new MemoryKeyValueStorage());
            var model = new SampleSaveModel();
            save.Register(model);
            save.LoadAll();
            var previous = Log.TimingsEnabled;
            try
            {
                Log.TimingsEnabled = true;
                int delivered = 0;
                var batch = save.BeginBatch();
                batch.Edit(model).score = 1;
                batch.NotifyAfterCommit(() => throw new BadMessage());
                batch.NotifyAfterCommit(() => delivered++);
                var result = save.Commit(batch);
                Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
                Assert.AreEqual(1, model.Score);
                Assert.AreEqual(1, delivered);
                StringAssert.Contains(" Notify Failed ", Log.TimingReport());
                StringAssert.DoesNotContain("sensitive", Log.TimingReport());
            }
            finally { Log.TimingsEnabled = false; Log.TimingsEnabled = previous; }
        }

        [Test]
        public void Snapshot_ConfirmedWriteNeverRequeriesAdapterToFinish()
        {
            var store = new FaultStore();
            using var save = new SaveService(new MemoryKeyValueStorage(), new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, store, new TestPlayerSession());
            var model = new SampleSaveModel();
            save.Register(model);
            save.LoadAll();
            var batch = save.BeginBatch();
            batch.Edit(model).score = 17;
            store.FailCapacityAfterWrite = true;
            var result = save.Commit(batch);
            Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
            Assert.AreEqual(result.CommitId, save.CommittedSnapshot.commitId);
            Assert.AreEqual(17, model.Score);
            Assert.IsFalse(save.RecoveryRequired);
            Assert.IsNull(save.PendingCommitId);
        }

        [Test]
        public void Timing_CaptureAndEncodingFaultsPreserveCommittedState()
        {
            using var save = SnapshotService(new MemoryKeyValueStorage());
            var model = new Projected();
            save.Register(model);
            save.LoadAll();
            var previous = Log.TimingsEnabled;
            try
            {
                Log.TimingsEnabled = true;
                var before = save.CommittedSnapshot.commitId;
                var batch = save.BeginBatch();
                model.Fail = true;
                Assert.Throws<IOException>(() => batch.Edit(model));
                model.Fail = false;
                batch.Edit(model).text = "private";
                batch.RecoveryRecord = new ProtectedSaveRecord();
                Assert.Throws<InvalidOperationException>(() => save.Commit(batch));
                Assert.AreEqual(before, save.CommittedSnapshot.commitId);
                Assert.AreNotEqual("private", model.Text);
                Assert.IsFalse(save.RecoveryRequired);
                var report = Log.TimingReport();
                StringAssert.Contains(" Edit Failed ", report);
                StringAssert.Contains(" Encode Failed ", report);
                StringAssert.DoesNotContain(" Write ", report);
                StringAssert.DoesNotContain("private", report);
                var next = save.BeginBatch();
                next.Edit(model).text = "next";
                Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(next).Status);
                Assert.AreEqual("next", model.Text);
            }
            finally { Log.TimingsEnabled = false; Log.TimingsEnabled = previous; }
        }

        private class Projected : SaveableModel<BenchData>
        {
            public override string SaveKey => "projection";
            public string Text => Data.text;
            public int Calls;
            public bool Fail;
            protected override void OnBeforeSave()
            {
                Calls++;
                Data.text = "projected";
                if (Fail) throw new IOException("private");
            }
        }
        private sealed class InheritedProjection : Projected { }

        [Serializable] private sealed class CallbackData : UnityEngine.ISerializationCallbackReceiver
        {
            public int decoded;
            public void OnBeforeSerialize() { }
            public void OnAfterDeserialize() => decoded++;
        }
        [Serializable] private sealed class NestedData { public CallbackData value = new CallbackData(); }
        private sealed class CallbackModel : SaveableModel<CallbackData>
        {
            public override string SaveKey => "callback";
        }
        private sealed class NestedModel : SaveableModel<NestedData>
        {
            public override string SaveKey => "nested";
        }

        private sealed class CountingSerializer : ISerializer
        {
            private readonly JsonUtilitySerializer _json = new JsonUtilitySerializer();
            public int Writes;
            public Action OnDecode;
            public string Serialize<T>(T value) { Writes++; return _json.Serialize(value); }
            public T Deserialize<T>(string text) { OnDecode?.Invoke(); return _json.Deserialize<T>(text); }
        }

        [Test]
        public void Capture_RejectsRevisionChangeDuringFinalDraftDecode()
        {
            var codec = new CountingSerializer();
            var memory = new MemoryKeyValueStorage();
            using var save = new SaveService(memory, codec, new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, memory, new TestPlayerSession());
            var model = new SampleSaveModel();
            save.Register(model);
            save.LoadAll();
            var batch = save.BeginBatch();
            int reads = 0;
            codec.OnDecode = () => { if (++reads == 2) model.Score = 7; };
            Assert.Throws<InvalidOperationException>(() => batch.Edit(model));
            codec.OnDecode = null;
            Assert.AreEqual(7, batch.Edit(model).score);
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
        }

        [Test]
        public void Capture_InheritedProjectionCustomCodecAndDraftIsolation()
        {
            var memory = new MemoryKeyValueStorage();
            using var save = SnapshotService(memory);
            var hooked = new InheritedProjection();
            var plain = new BenchModel(1);
            save.Register(hooked);
            save.Register(plain);
            save.LoadAll();
            var before = hooked.Calls;
            var batch = save.BeginBatch();
            var draft = batch.Edit(hooked);
            Assert.AreEqual("projected", draft.text);
            Assert.AreEqual(before + 1, hooked.Calls);
            draft.text = "changed";
            Assert.AreNotEqual("changed", hooked.Text);
            var other = batch.Edit(plain);
            other.text = "abc";
            Assert.Zero(plain.Length);
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
            draft.text = other.text = "retained";
            Assert.AreEqual("changed", hooked.Text);
            Assert.AreEqual(3, plain.Length);
            var codec = new CountingSerializer();
            ((ISnapshotSaveable)plain).Capture(codec);
            Assert.AreEqual(2, codec.Writes);
            var json = new JsonUtilitySerializer();
            var nested = ((ISnapshotSaveable)new NestedModel()).Capture(json);
            Assert.AreEqual(2, json.Deserialize<NestedData>(nested.Payload).value.decoded);
            var callback = ((ISnapshotSaveable)new CallbackModel()).Capture(json);
            Assert.AreEqual(2, json.Deserialize<CallbackData>(callback.Payload).decoded);
            var direct = ((ISnapshotSaveable)plain).Capture(json);
            Assert.AreEqual(json.Serialize(json.Deserialize<BenchData>(direct.Payload)), direct.Payload);
        }

        // Editor only. File cases include Flush(true) on both A/B slots. Measure target devices separately.
        [TestCase(64, false)]
        [TestCase(256, false)]
        [TestCase(64, true)]
        [TestCase(256, true)]
        public void Snapshot_EditAndCommitDistribution(int kib, bool file)
        {
            var directory = Path.Combine(Path.GetTempPath(), "hcgf-bench-" + Guid.NewGuid().ToString("N"));
            var memory = new MemoryKeyValueStorage();
            try
            {
                ISaveSnapshotStore store = file ? (ISaveSnapshotStore)new FileSnapshotStore(directory) : memory;
                MeasureCommits(kib, memory, store, file ? "file" : "memory");
            }
            finally { if (file && Directory.Exists(directory)) Directory.Delete(directory, true); }
        }

        private void MeasureCommits(int kib, MemoryKeyValueStorage memory, ISaveSnapshotStore store, string backend)
        {
            using var save = new SaveService(memory, new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, store, new TestPlayerSession());
            var model = new BenchModel(0);
            save.Register(model);
            save.LoadAll();
            var payloads = new[] { new string('a', kib * 1024), new string('b', kib * 1024) };
            var ms = new double[100];
            var allocations = new long[ms.Length];
            var timer = new System.Diagnostics.Stopwatch();
            for (var i = -4; i < ms.Length; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                var batch = save.BeginBatch();
                batch.Edit(model).text = payloads[i & 1];
                var result = save.Commit(batch);
                timer.Stop();
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
                if (i < 0) continue;
                ms[i] = timer.Elapsed.TotalMilliseconds;
                allocations[i] = bytes;
            }
            Array.Sort(ms);
            Array.Sort(allocations);
            TestContext.WriteLine(FormattableString.Invariant($"snapshot_kib={kib} backend={backend} samples={ms.Length} p50_ms={ms[49]:F3} p95_ms={ms[94]:F3} p99_ms={ms[98]:F3} median_bytes={(allocations[49] > 0 ? allocations[49].ToString() : "unavailable")}"));
            Assert.AreEqual(kib * 1024, model.Length);
        }

        [Test]
        public void DeferredCommit_IsBoundToEpochAndRunsOnceBeforeDrain()
        {
            var memory = new MemoryKeyValueStorage();
            using var save = SnapshotService(memory);
            var model = new BenchModel(0);
            save.Register(model);
            save.LoadAll();
            var old = save.DeferLocalCommit(_ => throw new Exception("stale plan"));
            var scope = new TestPlayerSession().Current.Scope;
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(scope, save.CommittedSnapshot.epoch).Status);
            Assert.AreEqual(HCGF.Core.OperationStatus.Cancelled, old().Status);
            var settle = save.DeferLocalCommit(batch => { batch.Edit(model).text += "a"; return true; });
            var late = save.DeferLocalCommit(_ => throw new Exception("already drained"));
            var between = save.BeginBatch();
            between.Edit(model).text = "b";
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(between).Status);
            save.StopAccepting();
            Assert.Throws<InvalidOperationException>(() => save.DeferLocalCommit(_ => true));
            Assert.IsTrue(settle().Succeeded);
            Assert.IsTrue(settle().Succeeded);
            Assert.AreEqual(2, model.Length);
            save.DrainAsync().GetAwaiter().GetResult();
            Assert.AreEqual(HCGF.Core.OperationStatus.Cancelled, late().Status);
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
#pragma warning disable CS0618 // Registered models must reject all three legacy entry points.
            Assert.Throws<InvalidOperationException>(() => model.Save(storage, new JsonUtilitySerializer()));
            Assert.Throws<InvalidOperationException>(() => model.Load(storage, new JsonUtilitySerializer()));
            Assert.Throws<InvalidOperationException>(() => model.Reset());
#pragma warning restore CS0618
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
        private sealed class OptionalProgress : SaveableModel<SampleDto>
        {
            public override string SaveKey => "test.sample";
            public override string ModuleId => "test.optional";
            public override int SchemaVersion => 2;
            public override SaveResetPolicy ResetPolicy => SaveResetPolicy.ResetProgress;
            public override bool SyncEligible => false;
            public int Score => Data.score;
        }

        [Test]
        public void SnapshotService_UnknownRecordSurvivesRecoveryResetAndWrongOwner()
        {
            var store = new FaultStore();
            var session = new TestPlayerSession();
            SaveService Open() => new SaveService(new MemoryKeyValueStorage(), new JsonUtilitySerializer(),
                new EventBus(), new SaveSettings { autoSaveInterval = 0 }, store, session);
            var codec = new JsonUtilitySerializer();
            string Record(SaveService save) => codec.Serialize(save.CommittedSnapshot.entries.Single(e => e.saveKey == "test.sample"));
            string original;
            using (var enabled = Open())
            {
                var progress = new OptionalProgress();
                enabled.Register(progress);
                enabled.LoadAll();
                var batch = enabled.BeginBatch();
                batch.Edit(progress).score = 54;
                Assert.AreEqual(SaveCommitStatus.Committed, enabled.Commit(batch).Status);
                original = Record(enabled);
            }
            using (var trimmed = Open())
            {
                var other = new OtherSaveModel();
                trimmed.Register(other);
                trimmed.LoadAll();
                var batch = trimmed.BeginBatch();
                batch.Edit(other).score = 91;
                store.LostAck = true;
                Assert.AreEqual(SaveCommitStatus.Indeterminate, trimmed.Commit(batch).Status);
                store.LostAck = false;
                Assert.AreEqual(SaveCommitStatus.Committed, trimmed.RecoverPending().Status);
                Assert.AreEqual(original, Record(trimmed));
                // Reset affects registered models only. Never invent a default for an absent kit.
                Assert.AreEqual(SaveCommitStatus.Committed,
                    trimmed.ResetProgress(session.Current.Scope, trimmed.CommittedSnapshot.epoch).Status);
                var writes = store.Writes;
                Assert.Throws<InvalidOperationException>(() => trimmed.Register(new SampleSaveModel()));
                Assert.AreEqual(writes, store.Writes);
                Assert.AreEqual(original, Record(trimmed));
            }
            using var restored = Open();
            var returned = new OptionalProgress();
            var retained = new OtherSaveModel();
            restored.Register(returned);
            restored.Register(retained);
            restored.LoadAll();
            Assert.AreEqual(1, restored.CommittedSnapshot.epoch);
            Assert.AreEqual(original, Record(restored));
            Assert.AreEqual(54, returned.Score);
            Assert.AreEqual(91, retained.Value);
        }

        [Test]
        public void SnapshotService_NewGuestIgnoresUnscopedKeysEvenWhenImportIsEnabledLater()
        {
            var storage = new MemoryKeyValueStorage();
            storage.SetString("test.reactive_score", "unrelated");
            storage.SetString("test.reactive_score.bak", "{\"score\":91}");
            using (var model = new ReactiveScoreSaveModel())
            using (var save = SnapshotService(storage))
            {
                save.Register(model); save.LoadAll();
                Assert.AreEqual(0, model.Score.CurrentValue);
            }
            using var reset = new ReactiveScoreSaveModel();
            using var restarted = SnapshotService(storage, importGuest: true);
            restarted.Register(reset); restarted.LoadAll();
            Assert.AreEqual(0, reset.Score.CurrentValue);
            Assert.AreEqual("unrelated", storage.GetString(reset.SaveKey));
        }

        [Test]
        public void SnapshotService_ResetPreservesWatermarkAndLegacySourceCannotResurrect()
        {
            var storage = new MemoryKeyValueStorage(); storage.SetString("test.reactive_score", "{\"score\":91}");
            string importId;
            using (var model = new ReactiveScoreSaveModel())
            using (var save = SnapshotService(storage, importGuest: true))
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
