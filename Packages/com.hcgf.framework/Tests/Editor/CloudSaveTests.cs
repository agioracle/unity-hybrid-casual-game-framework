using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;
using UnityEngine;

namespace HCGF.Tests
{
    public sealed class CloudSaveTests
    {
        [Serializable] private sealed class Dto { public int score; }
        private sealed class Model : SaveableModel<Dto>
        {
            public override string SaveKey => "score";
            public int Value => Data.score;
            public void Change(int value) => Mutate(data => data.score = value);
        }
        private sealed class Session : IPlayerSession
        {
            public PlayerSessionSnapshot Current { get; set; } = new PlayerSessionSnapshot(new SaveScope("cloud-test", "test", "owner"), 1, true, PlayerSessionState.Ready);
            public bool IsCurrent(PlayerSessionSnapshot captured) => Current.IsReady && Current.Scope == captured.Scope && Current.Generation == captured.Generation;
        }
        private sealed class Store : ISaveSnapshotStore, IKeyValueStorage
        {
            private readonly Dictionary<string, string> _data = new Dictionary<string, string>();
            public SaveCommitStatus Next = SaveCommitStatus.Committed;
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
            public string Read(string key) => GetString(key);
            public SaveCommitStatus Write(string key, string value) { if (Next != SaveCommitStatus.NotCommitted) _data[key] = value; return Next; }
            public bool HasKey(string key) => _data.ContainsKey(key);
            public string GetString(string key, string defaultValue = null) => _data.TryGetValue(key, out var value) ? value : defaultValue;
            public void SetString(string key, string value) => _data[key] = value;
            public int GetInt(string key, int defaultValue = 0) => int.TryParse(GetString(key), out var value) ? value : defaultValue;
            public void SetInt(string key, int value) => SetString(key, value.ToString());
            public void Delete(string key) => _data.Remove(key);
            public void Flush() { }
        }
        private sealed class Transport : ICloudSaveTransport
        {
            public readonly List<string> Bodies = new List<string>();
            public Func<CloudRequestContext, CloudPushRequest, UniTask<CloudPushReceipt>> Send;
            public UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken cancellationToken = default)
            { Bodies.Add(JsonUtility.ToJson(request)); return Send != null ? Send(context, request) : UniTask.FromResult(Applied(context, request)); }
            public static CloudPushReceipt Applied(CloudRequestContext context, CloudPushRequest request)
                => new CloudPushReceipt { scopeId = context.Scope.StorageId, status = "Applied", operationId = request.operationId, contentId = request.contentId, version = request.baseVersion + 1 };
        }
        private SaveService Open(Store store, Session session, out Model model)
        {
            var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), new SaveSettings { autoSaveInterval = 0 }, store, session);
            model = new Model(); save.Register(model); save.LoadAll(); return save;
        }
        private CloudRequestContext Context(Session session, long epoch = 0) => new CloudRequestContext(session.Current, epoch, "test-token");
        [Test]
        public void Cloud_MetadataAcknowledgementDoesNotCreateBusinessChange()
        {
            var store = new Store(); var session = new Session(); using var save = Open(store, session, out var model);
            model.Change(9); save.SaveDirty(); var contentId = save.CommittedSnapshot.syncContentId;
            var transport = new Transport(); var cloud = new CloudSaveCoordinator(save, session, transport);
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.AreEqual(contentId, save.CommittedSnapshot.syncContentId); Assert.AreEqual(contentId, save.CommittedSnapshot.sync.acknowledgedContentId);
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, transport.Bodies.Count);
        }
        [Test]
        public void Cloud_ResponseLossAndRestartRepeatExactPersistedRequest()
        {
            var store = new Store(); var session = new Session(); string body;
            using (var save = Open(store, session, out var model))
            {
                model.Change(6);
                var transport = new Transport { Send = (_, __) => throw new InvalidOperationException("lost response") };
                var cloud = new CloudSaveCoordinator(save, session, transport);
                Assert.AreEqual(CloudSyncStatus.PendingRecovery, cloud.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
                body = transport.Bodies[0]; Assert.AreEqual(body, save.CommittedSnapshot.sync.pendingRequest);
            }
            using var restarted = Open(store, session, out var restored);
            var retryTransport = new Transport(); var retry = new CloudSaveCoordinator(restarted, session, retryTransport);
            Assert.AreEqual(CloudSyncStatus.Synchronized, retry.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.AreEqual(body, retryTransport.Bodies[0]); Assert.AreEqual(6, restored.Value);
        }
        [Test]
        public void Cloud_LocalChangeWhileRequestInFlightStaysPendingUpload()
        {
            var store = new Store(); var session = new Session(); using var save = Open(store, session, out var model);
            var source = new UniTaskCompletionSource<CloudPushReceipt>(); CloudPushRequest sent = null; CloudRequestContext sentContext = default;
            var transport = new Transport { Send = (ctx, request) => { sent = request; sentContext = ctx; return source.Task; } };
            var cloud = new CloudSaveCoordinator(save, session, transport); var task = cloud.SyncAsync(Context(session));
            model.Change(20); source.TrySetResult(Transport.Applied(sentContext, sent));
            Assert.AreEqual(CloudSyncStatus.PendingUpload, task.GetAwaiter().GetResult().Status);
            Assert.AreEqual(20, model.Value); Assert.AreNotEqual(save.CommittedSnapshot.syncContentId, save.CommittedSnapshot.sync.acknowledgedContentId);
        }
        [Test]
        public void Cloud_OldSessionResponseCannotAcknowledgeNewOwner()
        {
            var store = new Store(); var session = new Session(); using var save = Open(store, session, out _);
            var source = new UniTaskCompletionSource<CloudPushReceipt>(); CloudPushRequest sent = null; CloudRequestContext sentContext = default;
            var transport = new Transport { Send = (ctx, request) => { sent = request; sentContext = ctx; return source.Task; } };
            var task = new CloudSaveCoordinator(save, session, transport).SyncAsync(Context(session));
            session.Current = new PlayerSessionSnapshot(new SaveScope("cloud-test", "test", "other"), 2, true, PlayerSessionState.Ready);
            source.TrySetResult(Transport.Applied(sentContext, sent));
            Assert.AreEqual(CloudSyncStatus.PendingRecovery, task.GetAwaiter().GetResult().Status);
            Assert.IsNotEmpty(save.CommittedSnapshot.sync.pendingOperationId); Assert.IsTrue(string.IsNullOrEmpty(save.CommittedSnapshot.sync.acknowledgedContentId));
        }
        [Test]
        public void Cloud_AmbiguousAcknowledgementRecoversSameSnapshotWithoutAnotherUpload()
        {
            var store = new Store(); var session = new Session(); using var save = Open(store, session, out _);
            var transport = new Transport { Send = (ctx, request) => { store.Next = SaveCommitStatus.Indeterminate; return UniTask.FromResult(Transport.Applied(ctx, request)); } };
            var cloud = new CloudSaveCoordinator(save, session, transport);
            Assert.AreEqual(CloudSyncStatus.PendingRecovery, cloud.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.IsTrue(save.RecoveryRequired);
            store.Next = SaveCommitStatus.Committed;
            var other = new CloudSaveCoordinator(save, session, transport);
            Assert.AreEqual(CloudSyncStatus.Unavailable, other.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.IsTrue(save.RecoveryRequired);
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, transport.Bodies.Count);
        }
        [Test]
        public void Cloud_ExplicitRemoteResolutionAppliesDataAndBaselineAtomically()
        {
            var store = new Store(); var session = new Session(); using var save = Open(store, session, out var model);
            var content = new CloudContent { epoch = 4, entries = new List<SnapshotEntry> { new SnapshotEntry { saveKey = "score", moduleId = "game", schemaVersion = 1, payload = "{\"score\":77}" } } };
            var id = new SaveSnapshot { epoch = content.epoch, entries = content.entries }.ComputeContentId();
            var transport = new Transport { Send = (ctx, _) => UniTask.FromResult(new CloudPushReceipt { scopeId = ctx.Scope.StorageId, status = "Conflict", operationId = _.operationId, current = new RemoteCloudDocument { scopeId = ctx.Scope.StorageId, exists = true, version = 3, contentId = id, content = content } }) };
            var cloud = new CloudSaveCoordinator(save, session, transport);
            Assert.AreEqual(CloudSyncStatus.Conflict, cloud.SyncAsync(Context(session)).GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, model.Value);
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.ResolveConflictAsync(Context(session), CloudConflictResolution.KeepRemote).GetAwaiter().GetResult().Status);
            Assert.AreEqual(77, model.Value); Assert.AreEqual(4, save.CommittedSnapshot.epoch); Assert.AreEqual(id, save.CommittedSnapshot.sync.baseContentId);
            using var restarted = Open(store, session, out var restored); Assert.AreEqual(77, restored.Value); Assert.AreEqual(id, restarted.CommittedSnapshot.sync.acknowledgedContentId);
        }
    }
}
