using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using UnityEngine;

namespace HCGF.Cloud
{
    public enum CloudSyncStatus { Unavailable, Synchronized, PendingRecovery, Conflict, Cancelled, PendingUpload }
    public enum CloudConflictResolution { KeepLocal, KeepRemote }
    public readonly struct CloudSyncResult
    {
        public CloudSyncStatus Status { get; }
        public string Receipt { get; }
        public CloudSyncResult(CloudSyncStatus status, string receipt = null) { Status = status; Receipt = receipt; }
    }
    public interface ICloudSaveCoordinator
    {
        UniTask<CloudSyncResult> SyncAsync(CloudRequestContext context, CancellationToken cancellationToken = default);
        UniTask<CloudSyncResult> ResolveConflictAsync(CloudRequestContext context, CloudConflictResolution resolution, CancellationToken cancellationToken = default);
    }

    /// <summary>Optional cloud coordinator. Persist intent before transport; acknowledge without changing content identity.</summary>
    public sealed class CloudSaveCoordinator : ICloudSaveCoordinator
    {
        private readonly ISaveService _save;
        private readonly OwnedSaveWriter _writer;
        private readonly IPlayerSession _session;
        private readonly ICloudSaveTransport _transport;
        private bool _busy;
        private bool _stopping;
        private CloudPushReceipt _conflict;
        private string _conflictLocalContentId;
        [UnityEngine.Scripting.Preserve]
        public CloudSaveCoordinator(ISaveService save, IPlayerSession session, ICloudSaveTransport transport)
        { _save = save; _session = session; _transport = transport; _writer = new OwnedSaveWriter(save, session); }

        public async UniTask<CloudSyncResult> SyncAsync(CloudRequestContext context, CancellationToken cancellationToken = default)
        {
            if (_stopping || _busy || !SameOwner(context)) return new CloudSyncResult(CloudSyncStatus.Unavailable);
            if (cancellationToken.IsCancellationRequested) return new CloudSyncResult(CloudSyncStatus.Cancelled);
            _busy = true;
            try
            {
                if (_writer.RetryPending() is SaveCommitResult retry && retry.Status != SaveCommitStatus.Committed)
                    return new CloudSyncResult(CloudSyncStatus.PendingRecovery, retry.CommitId);
                if (_stopping || !Current(context)) return new CloudSyncResult(CloudSyncStatus.Unavailable);
                _save.SaveDirty();
                var snapshot = _save.CommittedSnapshot;
                CloudPushRequest request;
                if (!string.IsNullOrEmpty(snapshot.sync.pendingRequest))
                {
                    request = JsonUtility.FromJson<CloudPushRequest>(snapshot.sync.pendingRequest);
                    if (request == null || request.operationId != snapshot.sync.pendingOperationId) throw new InvalidOperationException("Corrupt cloud recovery request.");
                }
                else
                {
                    if (snapshot.sync.acknowledgedContentId == snapshot.syncContentId) return new CloudSyncResult(CloudSyncStatus.Synchronized);
                    long version = 0;
                    if (!string.IsNullOrEmpty(snapshot.sync.remoteVersion) && !long.TryParse(snapshot.sync.remoteVersion, NumberStyles.None, CultureInfo.InvariantCulture, out version))
                        throw new InvalidOperationException("Invalid remote sync version.");
                    var entries = snapshot.entries.FindAll(e => e.syncEligible);
                    request = new CloudPushRequest { operationId = Guid.NewGuid().ToString("N"), baseVersion = version,
                        contentId = snapshot.syncContentId, content = new CloudContent { epoch = snapshot.epoch, entries = entries } };
                    var metadata = snapshot.sync;
                    metadata.pendingOperationId = request.operationId; metadata.pendingRequest = JsonUtility.ToJson(request);
                    var batch = _save.BeginBatch(); batch.SetSyncMetadata(metadata);
                    var stored = _writer.Commit(batch);
                    if (stored.Status != SaveCommitStatus.Committed) return new CloudSyncResult(CloudSyncStatus.PendingRecovery, stored.CommitId);
                }
                CloudPushReceipt receipt;
                try
                {
                    // A previous epoch's upload may still need acknowledgement after a local progress reset.
                    var requestContext = new CloudRequestContext(_session.Current, request.content.epoch, context.AccessToken);
                    receipt = await _transport.PushAsync(requestContext, JsonUtility.FromJson<CloudPushRequest>(JsonUtility.ToJson(request)), cancellationToken);
                }
                catch (Exception)
                {
                    // Includes cancellation after journaling; do not erase a possibly accepted request.
                    return new CloudSyncResult(CloudSyncStatus.PendingRecovery, request.operationId);
                }
                if (_stopping || !Current(context) || _save.CommittedSnapshot.sync.pendingOperationId != request.operationId)
                    return new CloudSyncResult(CloudSyncStatus.PendingRecovery, request.operationId);
                if (receipt == null || receipt.scopeId != context.Scope.StorageId) return new CloudSyncResult(CloudSyncStatus.PendingRecovery, request.operationId);
                if (receipt.status == "Conflict" && receipt.operationId == request.operationId && receipt.current?.scopeId == context.Scope.StorageId)
                {
                    _save.SaveDirty();
                    _conflict = JsonUtility.FromJson<CloudPushReceipt>(JsonUtility.ToJson(receipt)); _conflictLocalContentId = _save.CommittedSnapshot.syncContentId;
                    return new CloudSyncResult(CloudSyncStatus.Conflict, request.operationId);
                }
                if (receipt.status != "Applied" || receipt.operationId != request.operationId || receipt.contentId != request.contentId || receipt.version != request.baseVersion + 1)
                    return new CloudSyncResult(CloudSyncStatus.PendingRecovery, request.operationId);
                var latest = _save.CommittedSnapshot.sync;
                latest.remoteVersion = receipt.version.ToString(CultureInfo.InvariantCulture);
                latest.baseContentId = latest.acknowledgedContentId = request.contentId;
                latest.pendingOperationId = null; latest.pendingRequest = null;
                var acknowledgement = _save.BeginBatch(); acknowledgement.SetSyncMetadata(latest);
                var committed = _writer.Commit(acknowledgement);
                _conflict = null;
                return new CloudSyncResult(committed.Status != SaveCommitStatus.Committed ? CloudSyncStatus.PendingRecovery :
                    _save.CommittedSnapshot.syncContentId == request.contentId ? CloudSyncStatus.Synchronized : CloudSyncStatus.PendingUpload, committed.CommitId);
            }
            finally { _busy = false; }
        }

        public async UniTask<CloudSyncResult> ResolveConflictAsync(CloudRequestContext context, CloudConflictResolution resolution, CancellationToken cancellationToken = default)
        {
            if (_stopping || _busy || !Current(context) || _conflict?.current == null) return new CloudSyncResult(CloudSyncStatus.Unavailable);
            if (cancellationToken.IsCancellationRequested) return new CloudSyncResult(CloudSyncStatus.Cancelled);
            if (resolution != CloudConflictResolution.KeepLocal && resolution != CloudConflictResolution.KeepRemote) throw new ArgumentOutOfRangeException(nameof(resolution));
            var remote = _conflict.current;
            if (remote.scopeId != context.Scope.StorageId || !remote.exists || remote.version < 1 || remote.content == null || remote.contentId != HttpCloudSaveTransport.Hash(remote.content))
                throw new InvalidOperationException("Invalid conflict content.");
            _save.SaveDirty();
            var snapshot = _save.CommittedSnapshot;
            if (snapshot.syncContentId != _conflictLocalContentId) return new CloudSyncResult(CloudSyncStatus.Unavailable);
            if (remote.content.epoch < snapshot.epoch && resolution == CloudConflictResolution.KeepRemote)
                throw new InvalidOperationException("Remote content predates the local reset watermark.");
            if (remote.content.epoch > snapshot.epoch && resolution == CloudConflictResolution.KeepLocal)
                throw new InvalidOperationException("Local content predates the remote reset watermark.");
            var metadata = snapshot.sync;
            metadata.remoteVersion = remote.version.ToString(CultureInfo.InvariantCulture);
            metadata.baseContentId = remote.contentId;
            metadata.acknowledgedContentId = resolution == CloudConflictResolution.KeepRemote ? remote.contentId : null;
            metadata.pendingOperationId = null; metadata.pendingRequest = null;
            var batch = _save.BeginBatch(); batch.SetSyncMetadata(metadata);
            if (resolution == CloudConflictResolution.KeepRemote) batch.ApplyRemoteEntries(remote.content.entries, remote.content.epoch);
            SaveCommitResult result;
            _busy = true;
            try { result = _writer.Commit(batch); }
            finally { _busy = false; }
            if (result.Status != SaveCommitStatus.Committed) return new CloudSyncResult(CloudSyncStatus.PendingRecovery, result.CommitId);
            _conflict = null;
            return resolution == CloudConflictResolution.KeepRemote ? new CloudSyncResult(
                _save.CommittedSnapshot.syncContentId == remote.contentId ? CloudSyncStatus.Synchronized : CloudSyncStatus.PendingUpload, result.CommitId) : await SyncAsync(context, cancellationToken);
        }
        public void StopAccepting() => _stopping = true;
        public async UniTask DrainAsync() { while (_busy) await UniTask.Yield(); }
        private bool Current(CloudRequestContext context) => !_save.RecoveryRequired && SameOwner(context);
        private bool SameOwner(CloudRequestContext context)
        {
            var current = _session.Current;
            return _save.IsLoaded && current.IsReady && current.Scope == context.Scope && current.Generation == context.SessionGeneration;
        }
    }
}
