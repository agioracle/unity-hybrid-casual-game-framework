using System;
using System.Collections.Generic;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class SaveBatchTests
    {
        [Serializable] private sealed class Dto { public int amount; }
        private sealed class Model : SaveableModel<Dto>
        {
            private readonly string _key;
            public Model(string key) { _key = key; }
            public override string SaveKey => _key;
            public int Amount => Data.amount;
            public Action Published;
            public void Set(int amount) { Data.amount = amount; MarkDirty(); }
            protected override void OnLoaded() => Published?.Invoke();
        }
        private sealed class Store : ISaveSnapshotStore
        {
            public readonly Dictionary<string, string> Disk = new Dictionary<string, string>();
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(100000, true, true);
            public SaveCommitStatus Next = SaveCommitStatus.Committed;
            public Action AfterWrite;
            public int Writes;
            public string Read(string key) => Disk.TryGetValue(key, out var value) ? value : null;
            public SaveCommitStatus Write(string key, string value)
            {
                Writes++;
                if (Next != SaveCommitStatus.NotCommitted) Disk[key] = value;
                AfterWrite?.Invoke();
                return Next;
            }
        }
        private readonly SaveScope _scope = new SaveScope("batch-test", "test", "owner");
        private SaveCommitCoordinator Create(Store store, out SnapshotJournal journal, params Model[] models)
        {
            journal = new SnapshotJournal(store, _scope, "test"); journal.Load();
            var registered = new List<ISnapshotSaveable>(); registered.AddRange(models);
            return new SaveCommitCoordinator(journal, new JsonUtilitySerializer(), registered);
        }
        [Test]
        public void Batch_InstallsAllModelsBeforeNotifications_AndPreservesOrdinaryDirtyProgress()
        {
            var store = new Store(); var flag = new Model("flag"); var wallet = new Model("wallet"); var progress = new Model("progress");
            var save = Create(store, out var journal, flag, wallet, progress);
            progress.Set(8);
            var batch = save.BeginBatch(); batch.Edit(flag).amount = 1; batch.Edit(wallet).amount = 100;
            Assert.AreEqual(0, flag.Amount); Assert.AreEqual(0, wallet.Amount);
            var observed = 0; flag.Published = () => { Assert.AreEqual(100, wallet.Amount); observed++; };
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
            Assert.AreEqual(1, observed); Assert.IsFalse(progress.IsDirty); Assert.AreEqual(8, progress.Amount);
            var restarted = new SnapshotJournal(store, _scope, "test"); restarted.Load();
            Assert.AreEqual(journal.Committed.commitId, restarted.Committed.commitId);
            Assert.AreEqual(3, restarted.Committed.entries.Count);
        }
        [Test]
        public void Batch_UnknownWrite_RetriesSameCandidate_WithoutReapplyingIncrement()
        {
            var store = new Store { Next = SaveCommitStatus.Indeterminate }; var wallet = new Model("wallet");
            var save = Create(store, out var journal, wallet); var batch = save.BeginBatch(); batch.Edit(wallet).amount += 10;
            var pending = save.Commit(batch);
            Assert.AreEqual(SaveCommitStatus.Indeterminate, pending.Status); Assert.AreEqual(0, wallet.Amount);
            Assert.Throws<InvalidOperationException>(() => save.BeginBatch());
            Assert.Throws<InvalidOperationException>(() => batch.Edit(wallet)); // consumed drafts are never reusable
        }
        [Test]
        public void Batch_AmbiguousRecoveryInstallsOnce_AndRetainsCommitId()
        {
            var store = new Store { Next = SaveCommitStatus.Indeterminate }; var model = new Model("wallet");
            var save = Create(store, out var journal, model); var batch = save.BeginBatch(); batch.Edit(model).amount = 10;
            var first = save.Commit(batch); store.Next = SaveCommitStatus.Committed;
            var recovered = save.Recover();
            Assert.AreEqual(first.CommitId, recovered.CommitId); Assert.AreEqual(10, model.Amount);
            Assert.Throws<InvalidOperationException>(() => save.Recover());
            Assert.AreEqual(2, store.Writes);
        }
        [Test]
        public void Batch_ConfirmedFailureAndStaleDraft_HaveNoLiveMutation()
        {
            var store = new Store { Next = SaveCommitStatus.NotCommitted }; var model = new Model("wallet");
            var save = Create(store, out _, model); var batch = save.BeginBatch(); batch.Edit(model).amount = 10;
            Assert.AreEqual(SaveCommitStatus.NotCommitted, save.Commit(batch).Status); Assert.AreEqual(0, model.Amount);
            var stale = save.BeginBatch(); stale.Edit(model).amount = 20; model.Set(2);
            Assert.Throws<InvalidOperationException>(() => save.Commit(stale)); Assert.AreEqual(2, model.Amount);
            Assert.IsTrue(model.IsDirty); Assert.AreEqual(1, store.Writes);
        }
        [Test]
        public void Save_ClearsOnlyCapturedRevision_AndRejectsReentrantCommit()
        {
            var store = new Store(); var model = new Model("progress"); var save = Create(store, out _, model);
            model.Set(4);
            store.AfterWrite = () => { model.Set(5); Assert.Throws<InvalidOperationException>(() => save.BeginBatch()); };
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(null).Status);
            Assert.IsTrue(model.IsDirty); Assert.AreEqual(5, model.Amount);
            store.AfterWrite = null; save.Commit(null); Assert.IsFalse(model.IsDirty);
        }
        [Test]
        public void Batch_NotificationFailureCannotUndoCommittedData_AndForeignModelsAreRejected()
        {
            var store = new Store(); var model = new Model("wallet"); var save = Create(store, out _, model);
            var batch = save.BeginBatch(); Assert.Throws<InvalidOperationException>(() => batch.Edit(new Model("foreign")));
            batch.Edit(model).amount = 10; model.Published = () => throw new Exception("presentation failed");
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status); Assert.AreEqual(10, model.Amount);
            Assert.Throws<InvalidOperationException>(() => save.Commit(batch)); Assert.AreEqual(1, store.Writes);
        }
    }
}
