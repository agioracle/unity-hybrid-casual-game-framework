using System;
using System.Text;
using HCGF.Core.Storage;

namespace HCGF.Platform
{
    /// <summary>Separate host keys with a conservative per-record budget. No SDK cache or PlayerPrefs fallback.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class MiniGameSnapshotStore : ISaveSnapshotStore
    {
        [UnityEngine.Scripting.Preserve]
        public MiniGameSnapshotStore() { }
        public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
        public string Read(string recordKey) => MiniGameSyncStorage.GetString(recordKey);
        public SaveCommitStatus Write(string recordKey, string candidate)
        {
            if (string.IsNullOrWhiteSpace(recordKey)) throw new ArgumentException("Record key is required.", nameof(recordKey));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (Encoding.UTF8.GetByteCount(candidate) + Encoding.UTF8.GetByteCount(recordKey) > Capabilities.MaxRecordBytes)
                return SaveCommitStatus.NotCommitted;
            try
            {
                MiniGameSyncStorage.SetString(recordKey, candidate);
                return SaveCommitStatus.Committed;
            }
            catch { return SaveCommitStatus.Indeterminate; }
        }
    }
}
