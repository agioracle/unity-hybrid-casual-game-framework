using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HCGF.Core.Storage;

namespace HCGF.Save
{
    /// <summary>Each record has its own file. Writing the inactive slot cannot truncate the active slot.</summary>
    public sealed class FileSnapshotStore : ISaveSnapshotStore
    {
        private readonly string _directory;
        public SnapshotStoreCapabilities Capabilities { get; }
        public FileSnapshotStore(string directory, int maxRecordBytes = 850 * 1024)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Snapshot directory is required.", nameof(directory));
            _directory = Path.GetFullPath(directory);
            Capabilities = new SnapshotStoreCapabilities(maxRecordBytes, true, true);
        }
        public string Read(string recordKey)
        {
            var path = RecordPath(recordKey);
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > Capabilities.MaxRecordBytes) throw new InvalidDataException("Snapshot exceeds its configured byte budget.");
                using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
                return reader.ReadToEnd();
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }
        public SaveCommitStatus Write(string recordKey, string candidate)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            var path = RecordPath(recordKey);
            var bytes = Encoding.UTF8.GetBytes(candidate);
            if (bytes.Length > Capabilities.MaxRecordBytes) return SaveCommitStatus.NotCommitted;
            try { Directory.CreateDirectory(_directory); }
            catch (IOException) { return SaveCommitStatus.NotCommitted; }
            catch (UnauthorizedAccessException) { return SaveCommitStatus.NotCommitted; }
            try
            {
                using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                return SaveCommitStatus.Committed;
            }
            catch (IOException) { return SaveCommitStatus.Indeterminate; }
            catch (UnauthorizedAccessException) { return SaveCommitStatus.Indeterminate; }
        }
        private string RecordPath(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Record key is required.", nameof(key));
            return Path.Combine(_directory, SnapshotHash.Of(key) + ".save");
        }
    }

    internal static class SnapshotHash
    {
        public static string Of(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }
    }
}
