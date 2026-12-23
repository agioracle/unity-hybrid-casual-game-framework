using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HCGF.Core.Identity;
using HCGF.Core.Storage;

namespace HCGF.Save
{
    [Serializable]
    internal sealed class FormatImportRecord
    {
        public int version = 1;
        public string scopeId;
        public string importId;
        public string sourceHash;
        public string candidateHash;
        public string commitId;
        public bool committed;
        public SaveSnapshot candidate;
        public List<string> sourceKeys = new List<string>();
    }

    /// <summary>One-way legacy import. Its permanent watermark survives progress resets and module removal.</summary>
    internal sealed class FormatImport
    {
        private readonly ISaveSnapshotStore _store;
        private readonly SaveScope _scope;
        private readonly IKeyValueStorage _legacy;
        private readonly ISerializer _legacyCodec;
        private readonly ISerializer _payloadCodec;
        private readonly JsonUtilitySerializer _json = new JsonUtilitySerializer();
        private readonly IntegritySerializer _recordCodec;
        private readonly string _integrityKey;
        private string Key => "hcgf.format-import." + _scope.StorageId;
        internal FormatImport(ISaveSnapshotStore store, SaveScope scope, IKeyValueStorage legacy,
            ISerializer legacyCodec, ISerializer payloadCodec, string integrityKey)
        {
            _store = store; _scope = scope; _legacy = legacy; _legacyCodec = legacyCodec; _payloadCodec = payloadCodec;
            _integrityKey = integrityKey; _recordCodec = new IntegritySerializer(_json, integrityKey, false, false);
        }
        internal SnapshotJournal Open(IReadOnlyList<ISnapshotSaveable> models)
        {
            var raw = _store.Read(Key);
            FormatImportRecord record = null;
            if (raw != null)
            {
                record = _recordCodec.Deserialize<FormatImportRecord>(raw) ?? throw new InvalidOperationException("Empty import record.");
                Validate(record);
            }
            var journal = new SnapshotJournal(_store, _scope, _integrityKey);
            if (record?.committed == true)
            {
                journal.Load();
                if (journal.Committed == null || journal.Committed.importId != record.importId)
                    throw new InvalidOperationException("Completed import watermark has no matching snapshot. Never reimport legacy data.");
                return journal;
            }
            var resuming = record != null;
            if (record == null)
            {
                journal.Load();
                if (journal.Committed != null || journal.RecoveryRequired)
                    throw new InvalidOperationException("Snapshot exists without its import watermark; preserve and reconcile it.");
                record = Prepare(models, _legacyCodec != null);
                Persist(record); // No candidate write or gameplay defaults are exposed until Prepared is durable.
                journal = new SnapshotJournal(_store, _scope, _integrityKey);
            }
            else if (HashSource(record.sourceKeys) != record.sourceHash)
                throw new InvalidOperationException("Legacy sources changed after import preparation; recovery is required.");

            var result = journal.ResumeInitialImport(record.candidate, resuming);
            if (result.Status != SaveCommitStatus.Committed)
                throw new InvalidOperationException("Initial snapshot persistence is " + result.Status + "; retry the same prepared import.");
            record.committed = true; record.candidate = null;
            Persist(record);
            return journal;
        }
        private FormatImportRecord Prepare(IReadOnlyList<ISnapshotSaveable> models, bool importLegacy)
        {
            var record = new FormatImportRecord { scopeId = _scope.StorageId, importId = Guid.NewGuid().ToString("N") };
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in models)
                if (importLegacy && (!keys.Add(model.SaveKey) || !keys.Add(model.SaveKey + ".bak")))
                    throw new InvalidOperationException("Ambiguous legacy primary/backup key mapping; provide a corrected migration mapping.");
            record.sourceKeys = keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            record.sourceHash = HashSource(record.sourceKeys);
            var candidate = new SaveSnapshot { scopeId = record.scopeId, importId = record.importId,
                generation = 1, commitId = Guid.NewGuid().ToString("N") };
            foreach (var model in models)
            {
                var primaryPresent = importLegacy && _legacy.HasKey(model.SaveKey);
                var backupPresent = importLegacy && _legacy.HasKey(model.SaveKey + ".bak");
                string payload = null;
                if (primaryPresent) payload = TryNormalize(model, _legacy.GetString(model.SaveKey));
                if (payload == null && backupPresent) payload = TryNormalize(model, _legacy.GetString(model.SaveKey + ".bak"));
                if (payload == null && (primaryPresent || backupPresent))
                    throw new InvalidOperationException("Legacy primary and backup are unreadable: " + model.SaveKey);
                candidate.entries.Add(new SnapshotEntry { moduleId = model.ModuleId, saveKey = model.SaveKey,
                    schemaVersion = model.SchemaVersion, resetPolicy = model.ResetPolicy, syncEligible = model.SyncEligible,
                    payload = payload ?? model.DefaultPayload(_payloadCodec) });
            }
            if (record.sourceHash != HashSource(record.sourceKeys)) throw new InvalidOperationException("Legacy source changed during capture.");
            candidate.syncContentId = candidate.ComputeContentId(); candidate.Validate(_scope);
            record.candidate = candidate; record.commitId = candidate.commitId;
            record.candidateHash = SnapshotHash.Of(_json.Serialize(candidate));
            return record;
        }
        private string TryNormalize(ISnapshotSaveable model, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try { return model.NormalizeLegacy(raw, _legacyCodec, _payloadCodec); }
            catch (NotSupportedException) { throw; }
            catch { return null; }
        }
        private string HashSource(IEnumerable<string> keys)
        {
            var text = new StringBuilder();
            foreach (var key in keys)
            {
                var exists = _legacy.HasKey(key);
                var raw = exists ? _legacy.GetString(key) : null;
                if (exists && raw == null) throw new InvalidOperationException("Legacy storage could not read an existing key.");
                text.Append(key.Length).Append(':').Append(key).Append(exists ? '1' : '0');
                if (raw != null) text.Append(raw.Length).Append(':').Append(raw);
            }
            return SnapshotHash.Of(text.ToString());
        }
        private void Validate(FormatImportRecord record)
        {
            if (record.version != 1) throw new NotSupportedException("Unsupported import record version.");
            if (record.scopeId != _scope.StorageId || !Guid.TryParseExact(record.importId, "N", out _) ||
                !Guid.TryParseExact(record.commitId, "N", out _) || record.sourceKeys == null ||
                string.IsNullOrWhiteSpace(record.sourceHash) || string.IsNullOrWhiteSpace(record.candidateHash))
                throw new InvalidOperationException("Malformed import watermark.");
            if (!record.committed)
            {
                if (record.candidate == null || record.candidate.importId != record.importId || record.candidate.commitId != record.commitId ||
                    SnapshotHash.Of(_json.Serialize(record.candidate)) != record.candidateHash)
                    throw new InvalidOperationException("Prepared import candidate mismatch.");
                record.candidate.Validate(_scope);
            }
        }
        private void Persist(FormatImportRecord record)
        {
            var raw = _recordCodec.Serialize(record);
            if (Encoding.UTF8.GetByteCount(raw) > _store.Capabilities.MaxRecordBytes)
                throw new InvalidOperationException("Import record exceeds the storage budget.");
            var status = _store.Write(Key, raw);
            if (status != SaveCommitStatus.Committed) throw new InvalidOperationException("Import watermark persistence is " + status + ".");
        }
    }
}
