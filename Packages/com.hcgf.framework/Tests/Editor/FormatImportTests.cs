using System;
using System.Collections.Generic;
using System.Linq;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class FormatImportTests
    {
        private sealed class MemoryKeyValueStorage : IKeyValueStorage
        {
            private readonly Dictionary<string,string> _values = new Dictionary<string,string>();
            public bool HasKey(string key) => _values.ContainsKey(key);
            public string GetString(string key, string defaultValue = null) => _values.TryGetValue(key, out var value) ? value : defaultValue;
            public void SetString(string key, string value) => _values[key] = value;
            public int GetInt(string key, int defaultValue = 0) => int.TryParse(GetString(key), out var value) ? value : defaultValue;
            public void SetInt(string key, int value) => SetString(key, value.ToString());
            public void Delete(string key) => _values.Remove(key);
            public void Flush() { }
        }
        [Serializable] private sealed class Dto { public int amount; }
        private sealed class Model : SaveableModel<Dto>
        {
            private readonly string _key;
            public Model(string key = "wallet") { _key = key; }
            public override string SaveKey => _key;
            protected override Dto CreateDefaultData() => new Dto { amount = 7 };
        }
        private sealed class Store : ISaveSnapshotStore
        {
            public readonly Dictionary<string,string> Disk = new Dictionary<string,string>();
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(100000, true, true);
            public int Writes;
            public int FailAt;
            public bool Truncate;
            public string Read(string key) => Disk.TryGetValue(key, out var raw) ? raw : null;
            public SaveCommitStatus Write(string key, string raw)
            {
                Writes++;
                Disk[key] = Writes == FailAt && Truncate ? "truncated" : raw;
                return Writes == FailAt ? SaveCommitStatus.Indeterminate : SaveCommitStatus.Committed;
            }
        }
        private readonly SaveScope _scope = new SaveScope("import", "test", "owner");
        private SnapshotJournal Open(Store store, MemoryKeyValueStorage legacy, params ISnapshotSaveable[] models)
            => new FormatImport(store, _scope, legacy, new JsonUtilitySerializer(), new JsonUtilitySerializer(), "test").Open(models.Length == 0 ? new ISnapshotSaveable[] { new Model() } : models);
        [TestCase(false)] [TestCase(true)]
        public void MissingOrEmptyPrimary_UsesValidBackup(bool empty)
        {
            var legacy = new MemoryKeyValueStorage(); if (empty) legacy.SetString("wallet", "");
            legacy.SetString("wallet.bak", "{\"amount\":42}");
            var journal = Open(new Store(), legacy);
            Assert.AreEqual(42, new JsonUtilitySerializer().Deserialize<Dto>(journal.Committed.entries[0].payload).amount);
        }
        [Test]
        public void CorruptBothLegacySources_NeverCreatesDefaultsOrWritesMetadata()
        {
            var legacy = new MemoryKeyValueStorage(); legacy.SetString("wallet", "invalid-json");
            var store = new Store(); Assert.Throws<InvalidOperationException>(() => Open(store, legacy)); Assert.AreEqual(0, store.Writes);
        }
        [Test]
        public void Timing_InitialWriteAndResumedImportAreDistinct()
        {
            var store = new Store { FailAt = 2 };
            var legacy = new MemoryKeyValueStorage();
            var previous = Log.TimingsEnabled;
            Log.TimingsEnabled = false;
            try
            {
                Log.TimingsEnabled = true;
                Assert.Throws<InvalidOperationException>(() => Open(store, legacy));
                StringAssert.Contains(" Write Indeterminate ", Log.TimingReport());
                StringAssert.DoesNotContain(" Recover ", Log.TimingReport());
                Open(store, legacy);
                StringAssert.Contains(" Recover Committed ", Log.TimingReport());
            }
            finally { Log.TimingsEnabled = false; Log.TimingsEnabled = previous; }
        }

        [TestCase(1,false)] [TestCase(2,false)] [TestCase(2,true)] [TestCase(3,false)]
        public void EveryAmbiguousBoundary_ResumesSameImportWithoutReapplyingDefaults(int boundary, bool truncate)
        {
            var store = new Store { FailAt = boundary, Truncate = truncate }; var legacy = new MemoryKeyValueStorage();
            Assert.Throws<InvalidOperationException>(() => Open(store, legacy));
            var preparedRaw = store.Disk.Single(e => e.Key.StartsWith("hcgf.format-import.")).Value;
            var codec = new IntegritySerializer(new JsonUtilitySerializer(), "test", false, false);
            var record = codec.Deserialize<FormatImportRecord>(preparedRaw);
            store.FailAt = 0;
            var recovered = Open(store, legacy);
            Assert.AreEqual(record.importId, recovered.Committed.importId); Assert.AreEqual(record.commitId, recovered.Committed.commitId);
            Assert.AreEqual(7, new JsonUtilitySerializer().Deserialize<Dto>(recovered.Committed.entries[0].payload).amount);
            var before = store.Writes; Open(store, legacy); Assert.AreEqual(before, store.Writes);
        }
        [Test]
        public void CommittedWatermark_BlocksReimportWhenSnapshotsAreMissingOrCorrupt()
        {
            var store = new Store(); var legacy = new MemoryKeyValueStorage(); legacy.SetString("wallet", "{\"amount\":42}");
            Open(store, legacy);
            foreach (var key in store.Disk.Keys.Where(k => k.StartsWith("hcgf.snapshot.")).ToArray()) store.Disk.Remove(key);
            var before = store.Writes; Assert.Throws<InvalidOperationException>(() => Open(store, legacy)); Assert.AreEqual(before, store.Writes);
        }
        [Test]
        public void PreparedRecord_RejectsChangedSourcesAndAmbiguousPrimaryBackupMapping()
        {
            var store = new Store { FailAt = 1 }; var legacy = new MemoryKeyValueStorage();
            Assert.Throws<InvalidOperationException>(() => Open(store, legacy)); legacy.SetString("wallet", "{\"amount\":3}");
            store.FailAt = 0; Assert.Throws<InvalidOperationException>(() => Open(store, legacy));
            var other = new Store();
            Assert.Throws<InvalidOperationException>(() => Open(other, legacy, new Model("player"), new Model("player.bak")));
            Assert.AreEqual(0, other.Writes);
        }
        [Test]
        public void CorruptPreparedRecord_NeverFallsBackToLegacy()
        {
            var store = new Store { FailAt = 1, Truncate = true }; var legacy = new MemoryKeyValueStorage();
            Assert.Throws<InvalidOperationException>(() => Open(store, legacy));
            store.FailAt = 0; Assert.Throws<InvalidOperationException>(() => Open(store, legacy)); Assert.AreEqual(1, store.Writes);
        }
    }
}
