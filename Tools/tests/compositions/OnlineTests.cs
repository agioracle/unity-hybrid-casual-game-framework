using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Save;
using HCGF.Session;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class OnlineCompositionTests
    {
        private sealed class Backend : IAccountAuthenticator, ICloudSaveTransport, IAccountMigrationTransport
        {
            public string Owner = "account:A";
            public string Source;
            public int Imports;
            private AccountMigrationReceipt _receipt;
            public UniTask<AccountMigrationReceipt> SendAsync(CloudRequestContext target, AccountMigrationAction action,
                AccountMigrationRequest request, CancellationToken cancellationToken = default)
            {
                if (action == AccountMigrationAction.Import)
                {
                    Imports++;
                    _receipt = new AccountMigrationReceipt { status = "Applied", migrationId = request.migrationId,
                        sourceScope = Source, targetScope = target.Scope.StorageId, contentId = request.contentId,
                        remote = new RemoteCloudDocument { scopeId = target.Scope.StorageId, exists = true, version = 1,
                            contentId = request.contentId, content = request.content } };
                    throw new InvalidOperationException("lost response");
                }
                return UniTask.FromResult(_receipt);
            }

            public int Pushes;
            public bool Cleared;
            public UniTask<AuthenticatedAccount> AuthenticateAsync(CancellationToken ct = default) =>
                UniTask.FromResult(new AuthenticatedAccount(new SaveScope("composition", "test", Owner), "fixture"));
            public void ClearCredentials() => Cleared = true;
            public UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken ct = default)
                => throw new NotSupportedException();
            public UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken ct = default)
            {
                Pushes++;
                return UniTask.FromResult(new CloudPushReceipt
                {
                    status = "Applied", scopeId = context.Scope.StorageId, contentId = request.contentId,
                    version = request.baseVersion + 1, operationId = request.operationId
                });
            }
        }

        // HCGF.Tests.Combinations has no friend access. Never expose the delegated save to DI.
        private sealed class CustomSave : IAccountSaveService, IDisposable
        {
            private readonly IAccountSaveService _inner;
            public CustomSave(SaveService inner) => _inner = inner;
            public bool IsLoaded => _inner.IsLoaded;
            public bool RecoveryRequired => _inner.RecoveryRequired;
            public SaveSnapshot CommittedSnapshot => _inner.CommittedSnapshot;
            public void Register(ISaveable model) => _inner.Register(model);
            public void LoadAll() => _inner.LoadAll();
            public void SaveAll() => _inner.SaveAll();
            public void SaveDirty() => _inner.SaveDirty();
            public SaveBatch BeginBatch() => _inner.BeginBatch();
            public SaveCommitResult Commit(SaveBatch batch) => _inner.Commit(batch);
            public SaveCommitResult RecoverPending() => _inner.RecoverPending();
            public SaveCommitResult ResetProgress(SaveScope scope, long epoch) => _inner.ResetProgress(scope, epoch);
            public void DeleteAll() => throw new NotSupportedException();
            public void PrepareAccountScope(SaveScope target, bool forMigration) => _inner.PrepareAccountScope(target, forMigration);
            public void RebindCurrentSession() => _inner.RebindCurrentSession();
            public SaveCommitResult CommitMigration(SaveScope source, ProtectedSaveRecord record) => _inner.CommitMigration(source, record);
            public SaveCommitResult RecoverMigration(SaveScope source) => _inner.RecoverMigration(source);
            public void StageMigratedScope(SaveScope target, IEnumerable<SnapshotEntry> entries, long epoch,
                SnapshotSyncMetadata metadata, ProtectedSaveRecord receipt) => _inner.StageMigratedScope(target, entries, epoch, metadata, receipt);
            public void Dispose() => ((IDisposable)_inner).Dispose();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AccountSaveSubstitutionSurvivesLostReceiptSwitchAndRestart(bool custom)
        {
            var backend = new Backend();
            var store = new CompositionStore();
            var settings = new SaveSettings { autoSaveInterval = 0 };
            IObjectResolver Boot()
            {
                var b = new ContainerBuilder();
                new CoreInstaller().Install(b);
                b.RegisterInstance<IKeyValueStorage>(store);
                b.RegisterInstance<ISaveSnapshotStore>(store);
                new SessionInstaller(new SessionSettings("composition", "test")).Install(b);
                if (custom)
                {
                    b.RegisterInstance(settings);
                    b.Register<ISaveService>(r => new CustomSave(new SaveService(store, new JsonUtilitySerializer(),
                        r.Resolve<IEventBus>(), settings, store, r.Resolve<IPlayerSession>())), Lifetime.Singleton);
                    b.Register<SaveBootStep>(Lifetime.Singleton).As<IBootStep>();
                }
                else new SaveInstaller(settings).Install(b);
                new AccountMigrationInstaller(backend).Install(b);
                new AccountSessionInstaller(backend).Install(b);
                b.RegisterSaveable<Balance>();
                var root = b.Build();
                Assert.AreEqual(!custom, root.TryResolve<SaveService>(out _));
                var steps = root.Resolve<IEnumerable<IBootStep>>().OrderBy(step => step.Order).ToList();
                Assert.Less(steps.Single(x => x is SessionBootStep).Order, steps.Single(x => x is AccountBindingBootStep).Order);
                Assert.Less(steps.Single(x => x is AccountBindingBootStep).Order, steps.Single(x => x is SaveBootStep).Order);
                foreach (var step in steps) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
                return root;
            }

            var target = new CloudRequestContext(new PlayerSessionSnapshot(new SaveScope("composition", "test", backend.Owner),
                1, true, PlayerSessionState.Ready), 0, "test");
            string id;
            using (var root = Boot())
            {
                var save = root.Resolve<ISaveService>();
                var batch = save.BeginBatch();
                batch.Edit(root.Resolve<Balance>()).amount = 73;
                Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
                var source = new CloudRequestContext(root.Resolve<IPlayerSession>().Current, 0, "guest");
                backend.Source = source.Scope.StorageId;
                var lost = root.Resolve<AccountMigrationCoordinator>().BeginAsync(source, target).GetAwaiter().GetResult();
                Assert.AreEqual(AccountMigrationStatus.PendingRecovery, lost.Status);
                id = lost.MigrationId;
                Assert.Throws<InvalidOperationException>(() => save.BeginBatch());
            }
            using (var root = Boot())
            {
                var source = new CloudRequestContext(root.Resolve<IPlayerSession>().Current, 0, "guest");
                var result = root.Resolve<AccountMigrationCoordinator>().ContinueAsync(source, target).GetAwaiter().GetResult();
                Assert.AreEqual(id, result.MigrationId);
                Assert.AreEqual(AccountMigrationStatus.AccountReady, result.Status);
                Assert.AreEqual(73, root.Resolve<Balance>().Amount);
                Assert.AreEqual(target.Scope.StorageId, root.Resolve<ISaveService>().CommittedSnapshot.scopeId);
            }
            using (var root = Boot())
            {
                var session = root.Resolve<IPlayerSession>();
                Assert.AreEqual(target.Scope, session.Current.Scope);
                Assert.IsFalse(session.Current.IsAuthenticated);
                var accounts = root.Resolve<AccountSessionCoordinator>();
                backend.Owner = "account:B";
                Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded);
                Assert.Zero(root.Resolve<Balance>().Amount);
                backend.Owner = "account:A";
                Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(73, root.Resolve<Balance>().Amount);
                Assert.AreEqual(1, backend.Imports);
            }
        }

        [Serializable] private sealed class BalanceData { public int amount; }
        private sealed class Balance : SaveableModel<BalanceData>
        {
            [UnityEngine.Scripting.Preserve] public Balance() { }
            public override string SaveKey => "balance";
            public int Amount => Data.amount;
        }

        [Test]
        public void LoginSyncAndLogoutFenceOldCredentialsWithoutCommerceOrPlatform()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            var store = new CompositionStore();
            builder.RegisterInstance<IKeyValueStorage>(store);
            builder.RegisterInstance<ISaveSnapshotStore>(store);
            new SessionInstaller(new SessionSettings("composition", "test")).Install(builder);
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(builder);
            var backend = new Backend();
            new AccountSessionInstaller(backend).Install(builder);
            new CloudSaveInstaller(backend).Install(builder);
            using var root = builder.Build();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>().OrderBy(step => step.Order))
                step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var accounts = root.Resolve<AccountSessionCoordinator>();
            var cloud = root.Resolve<ICloudSaveCoordinator>();
            Assert.Throws<InvalidOperationException>(() => accounts.CaptureRequest());
            Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded);
            var context = accounts.CaptureRequest();
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(context).GetAwaiter().GetResult().Status);
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(context).GetAwaiter().GetResult().Status);
            Assert.IsTrue(accounts.LogoutAsync().GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(backend.Cleared);
            Assert.AreEqual(CloudSyncStatus.Unavailable, cloud.SyncAsync(context).GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, backend.Pushes);
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
