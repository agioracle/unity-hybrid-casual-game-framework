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
        internal SnapshotEntry Copy() => (SnapshotEntry)MemberwiseClone();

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
        internal ProtectedSaveRecord Copy() => (ProtectedSaveRecord)MemberwiseClone();

        public string kind;
        public string id;
        public string payload;
        public bool blocksReset;
        public bool blocksWrites;
        /// <summary>Minimum space for this record and its eventual effects, including its current encoded bytes.</summary>
        public int reservationBytes;
    }

    [Serializable]
    public sealed class SnapshotSyncMetadata
    {
        internal SnapshotSyncMetadata Copy() => (SnapshotSyncMetadata)MemberwiseClone();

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

        // Leaf DTOs contain only values and immutable strings. In particular, large payloads
        // can be shared without round-tripping the whole snapshot through JsonUtility.
        internal SaveSnapshot Copy()
        {
            var copy = (SaveSnapshot)MemberwiseClone();
            copy.entries = entries?.ConvertAll(entry => entry?.Copy());
            copy.recovery = recovery?.ConvertAll(record => record?.Copy());
            copy.sync = sync?.Copy();
            return copy;
        }

        internal void Validate(SaveScope scope) => ValidateContent(scope, false);
        internal void Seal(SaveScope scope) => ValidateContent(scope, true);

        private void ValidateContent(SaveScope scope, bool newCommit)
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
                    record.payload == null || record.reservationBytes < 0 || !keys.Add(record.kind.Length + ":" + record.kind + record.id))
                    throw new InvalidOperationException("Invalid or duplicate protected recovery record.");
            var contentId = ComputeContentId();
            if (newCommit) syncContentId = contentId;
            else if (syncContentId != contentId) throw new InvalidOperationException("Snapshot content identity mismatch.");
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
