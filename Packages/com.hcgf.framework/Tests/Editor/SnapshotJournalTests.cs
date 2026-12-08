using System;
using HCGF.Core.Storage;
using System.Collections.Generic;
using System.IO;
using HCGF.Core.Identity;
using HCGF.Save;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class SnapshotJournalTests
    {
        private static readonly SaveScope Scope = new SaveScope("game", "test", "guest:one");
        private static SnapshotJournal NewJournal(ISaveSnapshotStore store) => new SnapshotJournal(store, Scope, "test-integrity");
        private static SaveSnapshot WithValue(SnapshotJournal journal, string value)
        {
            var candidate = journal.CreateCandidate();
            candidate.entries.RemoveAll(e => e.saveKey == "wallet");
            candidate.entries.Add(new SnapshotEntry { moduleId = "economy", saveKey = "wallet", payload = value });
            return candidate;
        }
        [Test]
        public void CommitsWholeSnapshotAndRestartsAtHighestGeneration()
        {
            var store = new Store(); var journal = NewJournal(store); journal.Load();
            Assert.AreEqual(SaveCommitStatus.Committed, journal.Commit(WithValue(journal, "10")).Status);
            var firstKey = store.LastKey; var firstBytes = store.Values[firstKey];
            journal.Commit(WithValue(journal, "20"));
            Assert.AreNotEqual(firstKey, store.LastKey); Assert.AreEqual(firstBytes, store.Values[firstKey]);
            var restarted = NewJournal(store); restarted.Load();
            Assert.AreEqual(2, restarted.Committed.generation);
            Assert.AreEqual("20", restarted.Committed.entries[0].payload);
            var exposed = restarted.Committed; exposed.entries.Clear();
            Assert.AreEqual(1, restarted.Committed.entries.Count);
        }
        [Test]
        public void AmbiguousWriteFencesChangesAndRetriesExactCandidate()
        {
            var store = new Store(); var journal = NewJournal(store); journal.Load();
            store.Result = SaveCommitStatus.Indeterminate;
            var result = journal.Commit(WithValue(journal, "reward")); var bytes = store.LastRaw;
            Assert.IsTrue(journal.RecoveryRequired);
            Assert.Throws<InvalidOperationException>(() => journal.CreateCandidate());
            Assert.IsNull(journal.Committed);
            store.Result = SaveCommitStatus.NotCommitted;
            Assert.AreEqual(SaveCommitStatus.Indeterminate, journal.RecoverPending().Status);
            store.Result = SaveCommitStatus.Committed;
            var recovered = journal.RecoverPending();
            Assert.AreEqual(result.CommitId, recovered.CommitId); Assert.AreEqual(bytes, store.LastRaw);
            Assert.IsFalse(journal.RecoveryRequired); Assert.AreEqual(1, journal.Committed.generation);
        }
        [Test]
        public void ConfirmedFailureDoesNotAcknowledgeOrConsumeGeneration()
        {
            var store = new Store { Result = SaveCommitStatus.NotCommitted }; var journal = NewJournal(store); journal.Load();
            Assert.AreEqual(SaveCommitStatus.NotCommitted, journal.Commit(WithValue(journal, "1")).Status);
            Assert.IsNull(journal.Committed); Assert.IsFalse(journal.RecoveryRequired);
            store.Result = SaveCommitStatus.Committed;
            journal.Commit(WithValue(journal, "2")); Assert.AreEqual(1, journal.Committed.generation);
        }
        [Test]
        public void CorruptionDoesNotResetDefaultsOrSilentlyOverwriteEvidence()
        {
            var store = new Store(); var journal = NewJournal(store); journal.Load();
            journal.Commit(WithValue(journal, "1")); journal.Commit(WithValue(journal, "2"));
            store.Values[store.LastKey] = "truncated";
            var recovered = NewJournal(store); recovered.Load();
            Assert.IsTrue(recovered.RecoveredOlderSlot); Assert.IsTrue(recovered.RecoveryRequired);
            Assert.AreEqual("1", recovered.Committed.entries[0].payload);
            Assert.Throws<InvalidOperationException>(() => recovered.CreateCandidate());
            foreach (var key in new List<string>(store.Values.Keys)) store.Values[key] = "broken";
            Assert.Throws<InvalidOperationException>(() => NewJournal(store).Load());
        }
        [Test]
        public void ReadFailureIsNotAbsenceAndFutureVersionCannotFallback()
        {
            var store = new Store { FailRead = true };
            Assert.Throws<IOException>(() => NewJournal(store).Load());
            store.FailRead = false; var journal = NewJournal(store); journal.Load();
            journal.Commit(WithValue(journal, "1"));
            var snapshot = journal.Committed; snapshot.formatVersion = 9;
            store.Values[store.LastKey] = new IntegritySerializer(new JsonUtilitySerializer(), "test-integrity", false, false).Serialize(snapshot);
            Assert.Throws<NotSupportedException>(() => NewJournal(store).Load());
        }
        [Test]
        public void MetadataAcknowledgementPreservesBusinessIdentityAndUnknownRecords()
        {
            var store = new Store(); var journal = NewJournal(store); journal.Load();
            var candidate = WithValue(journal, "1");
            candidate.recovery.Add(new ProtectedSaveRecord { kind = "iap", id = "old-module", payload = "fulfilled" });
            journal.Commit(candidate);
            var content = journal.Committed.syncContentId;
            candidate = journal.CreateCandidate(); candidate.sync.acknowledgedContentId = content; candidate.sync.remoteVersion = "v1";
            journal.Commit(candidate);
            Assert.AreEqual(content, journal.Committed.syncContentId);
            Assert.AreEqual("fulfilled", journal.Committed.recovery[0].payload);
            Assert.AreEqual("1", journal.Committed.entries[0].payload);
            var stale = candidate;
            Assert.Throws<InvalidOperationException>(() => journal.Commit(stale));
        }
        [Test]
        public void OversizeAndUnsupportedStoreFailBeforeWrite()
        {
            var store = new Store { Capabilities = new SnapshotStoreCapabilities(8, true, true) };
            var journal = NewJournal(store); journal.Load();
            Assert.AreEqual(SaveCommitStatus.NotCommitted, journal.Commit(WithValue(journal, "x")).Status);
            Assert.AreEqual(0, store.Writes);
            store.Capabilities = new SnapshotStoreCapabilities(1000, true, false);
            Assert.Throws<NotSupportedException>(() => NewJournal(store));
        }
        [Test]
        public void FileStoreSeparatesRecordsAndRoundTripsUnicode()
        {
            var directory = Path.Combine(Path.GetTempPath(), "hcgf-snapshot-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSnapshotStore(directory);
                Assert.IsNull(store.Read("../a"));
                Assert.AreEqual(SaveCommitStatus.Committed, store.Write("../a", "中文"));
                Assert.AreEqual(SaveCommitStatus.Committed, store.Write("b", "candidate"));
                Assert.AreEqual("中文", store.Read("../a"));
                Assert.AreEqual(2, Directory.GetFiles(directory).Length);
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }
        private sealed class Store : ISaveSnapshotStore
        {
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
            public SnapshotStoreCapabilities Capabilities { get; set; } = new SnapshotStoreCapabilities(850 * 1024, true, true);
            public SaveCommitStatus Result = SaveCommitStatus.Committed;
            public bool FailRead;
            public string LastKey, LastRaw;
            public int Writes;
            public string Read(string key) => FailRead ? throw new IOException("read") : Values.TryGetValue(key, out var value) ? value : null;
            public SaveCommitStatus Write(string key, string value)
            {
                Writes++; LastKey = key; LastRaw = value;
                if (Result != SaveCommitStatus.NotCommitted) Values[key] = value;
                return Result;
            }
        }
    }
}
