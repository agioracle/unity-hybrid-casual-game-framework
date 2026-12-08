using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HCGF.Core.Identity;

namespace HCGF.Save
{
    public enum SaveResetPolicy { Preserve = 0, ResetProgress = 1 }

    [Serializable]
    public sealed class SnapshotEntry
    {
        public string moduleId;
        public string saveKey;
        public int schemaVersion = 1;
        public SaveResetPolicy resetPolicy;
        public bool syncEligible = true;
        public string payload;
    }

    [Serializable]
    public sealed class ProtectedSaveRecord
    {
        public string kind;
        public string id;
        public string payload;
        public bool blocksReset;
        public bool blocksWrites;
    }

    [Serializable]
    public sealed class SnapshotSyncMetadata
    {
        public string remoteVersion;
        public string baseContentId;
        public string acknowledgedContentId;
        public string pendingOperationId;
        public string pendingRequest;
    }

    /// <summary>Versioned storage DTO. Not the mutable model used by game code.</summary>
    [Serializable]
    public sealed class SaveSnapshot
    {
        public int formatVersion = 1;
        public string scopeId;
        public long epoch;
        public long generation;
        public string commitId;
        public string importId;
        public string syncContentId;
        public List<SnapshotEntry> entries = new List<SnapshotEntry>();
        public List<ProtectedSaveRecord> recovery = new List<ProtectedSaveRecord>();
        public SnapshotSyncMetadata sync = new SnapshotSyncMetadata();

        internal void Validate(SaveScope scope)
        {
            if (formatVersion != 1) throw new NotSupportedException("Unsupported snapshot format; preserve both slots.");
            if (scopeId != scope.StorageId || epoch < 0 || generation < 1 || !Guid.TryParseExact(commitId, "N", out _))
                throw new InvalidOperationException("Snapshot ownership or generation is invalid.");
            if (entries == null || recovery == null || sync == null) throw new InvalidOperationException("Snapshot metadata is incomplete.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.moduleId) || string.IsNullOrWhiteSpace(entry.saveKey) ||
                    !keys.Add(entry.saveKey) || entry.schemaVersion < 1 || entry.payload == null ||
                    !Enum.IsDefined(typeof(SaveResetPolicy), entry.resetPolicy))
                    throw new InvalidOperationException("Invalid or duplicate snapshot model entry.");
            }
            keys.Clear();
            foreach (var record in recovery)
                if (record == null || string.IsNullOrWhiteSpace(record.kind) || string.IsNullOrWhiteSpace(record.id) ||
                    record.payload == null || !keys.Add(record.kind.Length + ":" + record.kind + record.id))
                    throw new InvalidOperationException("Invalid or duplicate protected recovery record.");
            if (syncContentId != ComputeContentId()) throw new InvalidOperationException("Snapshot content identity mismatch.");
        }

        public string ComputeContentId()
        {
            // Metadata-only acknowledgements leave this identity unchanged. Epoch represents a progress reset.
            var content = new StringBuilder().Append(epoch.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(':');
            foreach (var entry in entries.Where(e => e.syncEligible).OrderBy(e => e.saveKey, StringComparer.Ordinal))
            {
                foreach (var field in new[] { entry.moduleId, entry.saveKey, entry.schemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), entry.payload })
                    content.Append(field.Length).Append(':').Append(field);
            }
            return SnapshotHash.Of(content.ToString());
        }
    }
}
