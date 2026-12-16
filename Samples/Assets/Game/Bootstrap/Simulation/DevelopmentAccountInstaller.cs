#if UNITY_EDITOR
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Save;
using HCGF.Template.DebugTools;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    // A single-device sandbox. No production tokens, remote accounts or network requests.
    internal sealed class DevelopmentAccountInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            var backend = new DevelopmentAccount();
            builder.RegisterInstance(backend);
            new AccountSessionInstaller(backend).Install(builder);
            new AccountMigrationInstaller(backend).Install(builder);
            new CloudSaveInstaller(backend).Install(builder);
            builder.Register<DevelopmentLogin>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    internal sealed class DevelopmentLogin : IBootStep
    {
        private readonly IPlayerSession _session;
        private readonly ISaveService _save;
        private readonly AccountSessionCoordinator _accounts;
        private readonly AccountMigrationCoordinator _migration;
        private readonly DevelopmentAccount _backend;
        private readonly IDebugCommandRegistry _debug;
        private readonly System.Collections.Generic.IEnumerable<ICloudSaveCoordinator> _cloud;

        [UnityEngine.Scripting.Preserve]
        public DevelopmentLogin(IPlayerSession session, ISaveService save, AccountSessionCoordinator accounts,
            AccountMigrationCoordinator migration, DevelopmentAccount backend, ISaveSnapshotStore store,
            IDebugCommandRegistry debug, System.Collections.Generic.IEnumerable<ICloudSaveCoordinator> cloud)
        {
            _session = session;
            _save = save;
            _accounts = accounts;
            _migration = migration;
            _backend = backend;
            _backend.Store = store;
            _debug = debug;
            _cloud = cloud;
        }

        public int Order => BootOrder.Services;
        public string Description => "Connecting local test account";
        public bool Retryable => false;
        public float Weight => 1;

        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken ct)
        {
            var current = _session.Current;
            _backend.Scope = new SaveScope(current.Scope.GameId, current.Scope.PlatformId, "account:local-test");
            if (current.Scope != _backend.Scope)
            {
                if (!current.Scope.OwnerId.StartsWith("guest:", StringComparison.Ordinal))
                    throw new InvalidOperationException("A different account already owns this game.");
                var source = new CloudRequestContext(current, _save.CommittedSnapshot.epoch, current.Scope.StorageId);
                var target = new CloudRequestContext(new PlayerSessionSnapshot(_backend.Scope, 1, true, PlayerSessionState.Ready), 0, "test");
                var imported = await _migration.BeginAsync(source, target, ct);
                if (imported.Status == AccountMigrationStatus.PendingRecovery && imported.MigrationId != null)
                    imported = await _migration.ContinueAsync(source, target, AccountMigrationAction.Import, false, ct);
                if (imported.Status != AccountMigrationStatus.AccountReady)
                    throw new InvalidOperationException("Test import requires recovery: " + imported.Status);
            }
            var login = await _accounts.LoginAsync(ct);
            if (!login.Succeeded) throw new InvalidOperationException("Test login failed: " + login.Reason);
            foreach (var cloud in _cloud)
                _debug.Register("Simulation", "Sync test progress", () => SyncAsync(cloud).Forget());
            progress?.Report(1);
        }

        private async UniTask SyncAsync(ICloudSaveCoordinator cloud)
        {
            var result = await cloud.SyncAsync(_accounts.CaptureRequest());
            Log.Info("Simulation", "Cloud sync: " + result.Status);
        }
    }

    internal sealed class DevelopmentAccount : IAccountAuthenticator, IAccountMigrationTransport, ICloudSaveTransport
    {
        public ISaveSnapshotStore Store;
        public SaveScope Scope;
        private string Key => "test-cloud-" + Scope.StorageId;

        [Serializable] private sealed class Record
        {
            public RemoteCloudDocument document;
            public string migrationId;
            public string operationId;
        }

        private Record Read()
        {
            var raw = Store.Read(Key);
            return string.IsNullOrEmpty(raw) ? new Record() : JsonUtility.FromJson<Record>(raw);
        }

        private void Write(Record record)
        {
            if (Store.Write(Key, JsonUtility.ToJson(record)) != SaveCommitStatus.Committed)
                throw new InvalidOperationException("Unconfirmed test backend write.");
        }

        public UniTask<AuthenticatedAccount> AuthenticateAsync(CancellationToken ct = default)
            => UniTask.FromResult(new AuthenticatedAccount(Scope, "test"));
        public void ClearCredentials() { }

        public UniTask<AccountMigrationReceipt> SendAsync(CloudRequestContext target, AccountMigrationAction action,
            AccountMigrationRequest request, CancellationToken ct = default)
        {
            if (target.Scope != Scope || action != AccountMigrationAction.Import) throw new NotSupportedException();
            var record = Read();
            if (record.document == null)
            {
                record.migrationId = request.migrationId;
                record.document = new RemoteCloudDocument { scopeId = Scope.StorageId, exists = true,
                    content = request.content, contentId = request.contentId, version = 1 };
                Write(record);
            }
            return UniTask.FromResult(new AccountMigrationReceipt
            {
                migrationId = request.migrationId, sourceScope = request.sourceToken, targetScope = Scope.StorageId,
                contentId = request.contentId, remote = record.document,
                status = record.migrationId == request.migrationId ? "Applied" : "Conflict"
            });
        }

        public UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken ct = default)
        {
            if (context.Scope != Scope) throw new InvalidOperationException();
            return UniTask.FromResult(Read().document);
        }

        public UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken ct = default)
        {
            if (context.Scope != Scope) throw new InvalidOperationException();
            var record = Read();
            var doc = record.document;
            if (doc == null) throw new InvalidOperationException("Bind the test account first.");
            if (doc.version == request.baseVersion && record.operationId != request.operationId)
            {
                doc.contentId = request.contentId;
                doc.content = request.content;
                doc.version++;
                record.operationId = request.operationId;
                Write(record);
            }
            return UniTask.FromResult(new CloudPushReceipt
            {
                scopeId = Scope.StorageId, version = doc.version, current = doc, operationId = request.operationId,
                status = record.operationId == request.operationId && doc.contentId == request.contentId ? "Applied" : "Conflict",
                contentId = doc.contentId
            });
        }
    }
}
#endif
