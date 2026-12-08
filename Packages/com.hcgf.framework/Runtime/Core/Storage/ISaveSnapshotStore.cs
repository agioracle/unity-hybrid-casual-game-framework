using System;

namespace HCGF.Core.Storage
{
    public enum SaveCommitStatus { Committed, NotCommitted, Indeterminate }

    /// <summary>Only confirmed host persistence or independent flushed files qualify. Cached reads do not.</summary>
    public readonly struct SnapshotStoreCapabilities
    {
        public int MaxRecordBytes { get; }
        public bool IndependentRecords { get; }
        public bool ConfirmsPersistence { get; }
        public SnapshotStoreCapabilities(int maxRecordBytes, bool independentRecords, bool confirmsPersistence)
        {
            if (maxRecordBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxRecordBytes));
            MaxRecordBytes = maxRecordBytes;
            IndependentRecords = independentRecords;
            ConfirmsPersistence = confirmsPersistence;
        }
    }

    /// <summary>Persistence SPI for snapshot slots and small recovery records. Null means proven absence; read errors must throw.</summary>
    public interface ISaveSnapshotStore
    {
        SnapshotStoreCapabilities Capabilities { get; }
        string Read(string recordKey);
        SaveCommitStatus Write(string recordKey, string candidate);
    }

}
