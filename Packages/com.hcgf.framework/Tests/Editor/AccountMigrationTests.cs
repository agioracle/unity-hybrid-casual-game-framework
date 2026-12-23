using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;
using UnityEngine;

namespace HCGF.Tests
{
    public sealed partial class AccountMigrationTests
    {
        [Serializable] private sealed class Data { public int coins; }
        private sealed class Model : SaveableModel<Data>
        {
            public override string SaveKey => "coins";
            public int Coins => this.Data.coins;
            public void Earn(int coins) => Mutate(d => d.coins += coins);
        }
        private sealed class Session : IPlayerSessionController
        {
            public PlayerSessionSnapshot Current { get; private set; } = new PlayerSessionSnapshot(new SaveScope("migration-game", "test", "guest:source"), 1, false, PlayerSessionState.Ready);
            public bool IsCurrent(PlayerSessionSnapshot captured) => Current.IsReady && captured.Scope == Current.Scope && captured.Generation == Current.Generation;
            public PlayerSessionSnapshot BeginTransition() { Current = new PlayerSessionSnapshot(Current.Scope, Current.Generation + 1, Current.IsAuthenticated, PlayerSessionState.Transitioning); return Current; }
            public void CompleteTransition(PlayerSessionSnapshot transition, SaveScope target, bool authenticated)
            { Assert.AreEqual(Current.Generation, transition.Generation); Current = new PlayerSessionSnapshot(target, Current.Generation + 1, authenticated, PlayerSessionState.Ready); }
        }
        private sealed class Store : ISaveSnapshotStore, IKeyValueStorage
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
            public SaveCommitStatus Next = SaveCommitStatus.Committed;
            public Func<string, SaveCommitStatus> WriteResult;
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
            public string Read(string key) => GetString(key);
            public SaveCommitStatus Write(string key, string value) { var result = WriteResult?.Invoke(key) ?? Next; if (result != SaveCommitStatus.NotCommitted) _values[key] = value; return result; }
            public bool HasKey(string key) => _values.ContainsKey(key);
            public string GetString(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;
            public void SetString(string key, string value) => _values[key] = value;
            public int GetInt(string key, int fallback = 0) => fallback;
            public void SetInt(string key, int value) => SetString(key, value.ToString());
            public void Delete(string key) => _values.Remove(key);
            public void Flush() { }
        }
        private sealed class Transport : IAccountMigrationTransport
        {
            public int Calls;
            public string SourceId;
            public AccountMigrationReceipt Terminal;
            public Func<AccountMigrationAction, AccountMigrationRequest, AccountMigrationReceipt> Handler;
            public UniTask<AccountMigrationReceipt> SendAsync(CloudRequestContext target, AccountMigrationAction action, AccountMigrationRequest request, System.Threading.CancellationToken cancellationToken = default)
            {
                Calls++;
                if (Terminal != null) return UniTask.FromResult(Terminal);
                if (Handler != null) return UniTask.FromResult(Handler(action, request));
                Terminal = new AccountMigrationReceipt { status = action == AccountMigrationAction.Abort ? "Aborted" : "Applied", migrationId = request.migrationId,
                    sourceScope = SourceId, targetScope = target.Scope.StorageId, contentId = request.contentId,
                    remote = new RemoteCloudDocument { scopeId = target.Scope.StorageId, exists = true, version = 1, contentId = request.contentId, content = request.content } };
                return UniTask.FromResult(Terminal);
            }
        }
        private sealed class Fixture : IDisposable
        {
            public readonly Store Store;
            public readonly Session Session = new Session();
            public readonly Model Model = new Model();
            public readonly SaveService Save;
            public readonly Transport Transport;
            public readonly AccountMigrationCoordinator Migration;
            public readonly ActiveAccountBinding Binding;
            public readonly CloudRequestContext Source;
            public readonly CloudRequestContext Target;
            public Fixture(Store store = null, Transport transport = null, HCGF.Core.IPurchaseHistoryGuard history = null)
            {
                Store = store ?? new Store(); Transport = transport ?? new Transport();
                Source = new CloudRequestContext(Session.Current, 0, "source-proof");
                Target = new CloudRequestContext(new PlayerSessionSnapshot(new SaveScope("migration-game", "test", "account:A"), 1, true, PlayerSessionState.Ready), 0, "target-proof");
                Transport.SourceId = Source.Scope.StorageId;
                var settings = new SaveSettings { autoSaveInterval = 0 };
                Save = new SaveService(Store, new JsonUtilitySerializer(), new EventBus(), settings, Store, Session);
                Save.Register(Model);
                Binding = new ActiveAccountBinding(Store, settings);
                Migration = new AccountMigrationCoordinator(Save, Session, Store, Transport, settings, Binding, history == null ? null : new[] { history });
                Migration.RestoreActiveSession(); Save.LoadAll();
            }
            public void Dispose() { if (!Save.RecoveryRequired) Save.Dispose(); }
        }
        private sealed class UnreconciledHistory : HCGF.Core.IPurchaseHistoryGuard
        { public HCGF.Core.CapabilityReadiness HistoryReadiness => new HCGF.Core.CapabilityReadiness(HCGF.Core.CapabilityState.RecoveryRequired, "legacy"); }
        [Test]
        public void Migration_TargetPreflightFailureLeavesSourceWritableAndDoesNotImport()
        {
            using var f = new Fixture();
            f.Model.Earn(21); f.Save.SaveDirty();
            var before = f.Save.CommittedSnapshot.commitId;
            f.Store.WriteResult = key => key.Contains(f.Target.Scope.StorageId) ? SaveCommitStatus.NotCommitted : SaveCommitStatus.Committed;
            Assert.AreEqual(AccountMigrationStatus.Unavailable, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.Zero(f.Transport.Calls);
            Assert.AreEqual(before, f.Save.CommittedSnapshot.commitId);
            Assert.IsTrue(f.Session.Current.IsReady);
            f.Model.Earn(1);
            f.Store.WriteResult = null;
            Assert.AreEqual(AccountMigrationStatus.AccountReady, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(22, f.Model.Coins);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Migration_ProtectsUnsyncedTargetAndPendingOrders(bool order)
        {
            using var f = new Fixture();
            var target = new Session();
            target.CompleteTransition(target.BeginTransition(), f.Target.Scope, true);
            var settings = new SaveSettings { autoSaveInterval = 0 };
            var model = new Model();
            using var other = new SaveService(f.Store, new JsonUtilitySerializer(), new EventBus(), settings, f.Store, target);
            other.Register(model);
            other.LoadAll();
            if (order)
            {
                var batch = other.BeginBatch();
                batch.RecoveryRecords.Add(new ProtectedSaveRecord { kind = "order", id = "1", payload = "pending", blocksReset = true });
                Assert.AreEqual(SaveCommitStatus.Committed, other.Commit(batch).Status);
            }
            else { model.Earn(42); other.SaveDirty(); }
            var id = other.CommittedSnapshot.commitId;
            f.Model.Earn(7);
            Assert.AreEqual(AccountMigrationStatus.Unavailable, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.Zero(f.Transport.Calls);
            Assert.AreEqual(7, f.Model.Coins);
            var login = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, new Authenticator());
            Assert.IsTrue(login.LoginAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(id, f.Save.CommittedSnapshot.commitId);
            Assert.AreEqual(order ? 0 : 42, f.Model.Coins);
            Assert.AreEqual(order, f.Save.CommittedSnapshot.recovery.Exists(r => r.blocksReset));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Migration_ConflictRequiresExplicitChoiceAndPreservesBothBalances(bool keepRemote)
        {
            using var f = new Fixture();
            f.Model.Earn(12);
            var remote = new CloudContent();
            remote.entries.Add(new SnapshotEntry { moduleId = "game", saveKey = "coins", payload = "{\"coins\":53}" });
            var document = new RemoteCloudDocument { scopeId = f.Target.Scope.StorageId, version = 2, exists = true,
                contentId = new SaveSnapshot { entries = remote.entries }.ComputeContentId(), content = remote };
            f.Transport.Handler = (action, request) => new AccountMigrationReceipt
            {
                migrationId = request.migrationId, sourceScope = f.Source.Scope.StorageId, targetScope = f.Target.Scope.StorageId,
                contentId = request.contentId, remote = document,
                status = action == AccountMigrationAction.Abort ? "Aborted" : request.resolution == "keep_remote" ? "Applied" : "Conflict"
            };
            var first = f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult();
            Assert.AreEqual(AccountMigrationStatus.Conflict, first.Status);
            Assert.AreEqual(12, f.Model.Coins);
            Assert.Throws<InvalidOperationException>(() => f.Model.Earn(1));
            var result = f.Migration.ContinueAsync(f.Source, f.Target,
                keepRemote ? AccountMigrationAction.Import : AccountMigrationAction.Abort, keepRemote).GetAwaiter().GetResult();
            Assert.AreEqual(first.MigrationId, result.MigrationId);
            Assert.AreEqual(keepRemote ? AccountMigrationStatus.AccountReady : AccountMigrationStatus.GuestReady, result.Status);
            Assert.AreEqual(keepRemote ? 53 : 12, f.Model.Coins);
            Assert.AreEqual(53, JsonUtility.FromJson<Data>(document.content.entries[0].payload).coins);
        }

        [Test]
        public void Migration_CannotRecoverUnrelatedAmbiguousWrite()
        {
            using var f = new Fixture();
            f.Store.Next = SaveCommitStatus.Indeterminate;
            var batch = f.Save.BeginBatch();
            batch.Edit(f.Model).coins = 8;
            var candidate = f.Save.Commit(batch);
            Assert.AreEqual(SaveCommitStatus.Indeterminate, candidate.Status);
            f.Store.Next = SaveCommitStatus.Committed;
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.ContinueAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.IsTrue(f.Save.RecoveryRequired);
            Assert.Zero(f.Model.Coins);
            Assert.AreEqual(candidate.CommitId, f.Save.RecoverPending().CommitId);
            Assert.AreEqual(8, f.Model.Coins);
            Assert.Zero(f.Transport.Calls);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Migration_RetryStagingOrBindingNeverReimports(bool pointer)
        {
            using var f = new Fixture();
            f.Model.Earn(15);
            var bindingId = new SaveScope(f.Source.Scope.GameId, f.Source.Scope.PlatformId, "binding:" + f.Source.Scope.StorageId).StorageId;
            f.Store.WriteResult = key => f.Transport.Calls > 0 && key.Contains(pointer ? bindingId : f.Target.Scope.StorageId)
                ? SaveCommitStatus.Indeterminate : SaveCommitStatus.Committed;
            var first = f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult();
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, first.Status);
            Assert.AreEqual(f.Source.Scope, f.Session.Current.Scope);
            Assert.Throws<InvalidOperationException>(() => f.Model.Earn(1));
            f.Store.WriteResult = null;
            var replay = f.Migration.ContinueAsync(f.Source, f.Target).GetAwaiter().GetResult();
            Assert.AreEqual(first.MigrationId, replay.MigrationId);
            Assert.AreEqual(AccountMigrationStatus.AccountReady, replay.Status);
            Assert.AreEqual(1, f.Transport.Calls);
            Assert.AreEqual(15, f.Model.Coins);
            Assert.AreEqual(f.Target.Scope, f.Session.Current.Scope);
        }

        [Test]
        public void Migration_RejectedPreparationHasNoPhantomRecovery()
        {
            using var f = new Fixture();
            f.Store.WriteResult = key => key.Contains(f.Source.Scope.StorageId) ? SaveCommitStatus.NotCommitted : SaveCommitStatus.Committed;
            var rejected = f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult();
            Assert.AreEqual(AccountMigrationStatus.Unavailable, rejected.Status);
            Assert.IsNull(rejected.MigrationId);
            Assert.Zero(f.Transport.Calls);
            f.Store.WriteResult = null;
            f.Model.Earn(8);
            Assert.AreEqual(AccountMigrationStatus.AccountReady, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(8, f.Model.Coins);
        }

        [Test]
        public void Migration_UnapprovedRemoteDataCannotReplaceGuest()
        {
            using var f = new Fixture();
            f.Model.Earn(14);
            var other = new CloudContent();
            other.entries.Add(new SnapshotEntry { moduleId = "game", saveKey = "coins", payload = "{\"coins\":999}" });
            f.Transport.Handler = (_, request) => new AccountMigrationReceipt
            {
                migrationId = request.migrationId, sourceScope = f.Source.Scope.StorageId, targetScope = f.Target.Scope.StorageId,
                contentId = request.contentId, status = "Applied",
                remote = new RemoteCloudDocument { scopeId = f.Target.Scope.StorageId, version = 1, exists = true,
                    contentId = new SaveSnapshot { entries = other.entries }.ComputeContentId(), content = other }
            };
            var first = f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult();
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, first.Status);
            Assert.AreEqual(f.Source.Scope, f.Session.Current.Scope);
            Assert.AreEqual(14, f.Model.Coins);
            f.Transport.Handler = null;
            var result = f.Migration.ContinueAsync(f.Source, f.Target).GetAwaiter().GetResult();
            Assert.AreEqual(first.MigrationId, result.MigrationId);
            Assert.AreEqual(AccountMigrationStatus.AccountReady, result.Status);
            Assert.AreEqual(14, f.Model.Coins);
        }

        [Test]
        public void Migration_AbortedImportCannotTakeOverPendingLogin()
        {
            using var f = new Fixture();
            f.Transport.Handler = (_, __) => throw new InvalidOperationException("offline");
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            f.Transport.Handler = null;
            Assert.AreEqual(AccountMigrationStatus.GuestReady, f.Migration.ContinueAsync(f.Source, f.Target, AccountMigrationAction.Abort).GetAwaiter().GetResult().Status);
            var bindingId = new SaveScope(f.Source.Scope.GameId, f.Source.Scope.PlatformId, "binding:" + f.Source.Scope.StorageId).StorageId;
            var accounts = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, new Authenticator());
            f.Store.WriteResult = key => key.Contains(bindingId) ? SaveCommitStatus.Indeterminate : SaveCommitStatus.Committed;
            Assert.AreEqual(OperationStatus.PendingRecovery, accounts.LoginAsync().GetAwaiter().GetResult().Status);
            var transition = f.Session.Current;
            Assert.AreEqual(AccountMigrationStatus.Unavailable, f.Migration.ContinueAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(transition.Generation, f.Session.Current.Generation);
            Assert.IsFalse(f.Session.Current.IsReady);
            f.Store.WriteResult = null;
            Assert.IsTrue(accounts.RecoverSwitch().Succeeded);
            Assert.AreEqual(f.Target.Scope, f.Session.Current.Scope);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Migration_TargetEditedDuringImportIsNeverOverwritten(bool synced)
        {
            using var f = new Fixture();
            f.Model.Earn(14);
            f.Transport.Handler = (_, request) =>
            {
                var target = new Session();
                target.CompleteTransition(target.BeginTransition(), f.Target.Scope, true);
                using var other = new SaveService(f.Store, new JsonUtilitySerializer(), new EventBus(),
                    new SaveSettings { autoSaveInterval = 0 }, f.Store, target);
                var model = new Model();
                other.Register(model);
                other.LoadAll();
                model.Earn(51);
                other.SaveDirty();
                if (synced)
                {
                    var updated = new SnapshotJournal(f.Store, f.Target.Scope, SaveSettings.DefaultIntegritySalt);
                    updated.Load();
                    var candidate = updated.CreateCandidate();
                    candidate.sync.remoteVersion = "2";
                    candidate.sync.baseContentId = candidate.sync.acknowledgedContentId = candidate.syncContentId;
                    Assert.AreEqual(SaveCommitStatus.Committed, updated.Commit(candidate).Status);
                }
                return new AccountMigrationReceipt { status = "Applied", migrationId = request.migrationId, sourceScope = f.Source.Scope.StorageId,
                    targetScope = f.Target.Scope.StorageId, contentId = request.contentId,
                    remote = new RemoteCloudDocument { scopeId = f.Target.Scope.StorageId, exists = true, version = 1, contentId = request.contentId, content = request.content } };
            };
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(f.Source.Scope, f.Session.Current.Scope);
            Assert.AreEqual(14, f.Model.Coins);
            var journal = new SnapshotJournal(f.Store, f.Target.Scope, SaveSettings.DefaultIntegritySalt);
            journal.Load();
            Assert.AreEqual(51, JsonUtility.FromJson<Data>(journal.Committed.entries.Find(e => e.saveKey == "coins").payload).coins);
        }

        [Test]
        public void Migration_StaleGuestEpochCannotImportResetProgress()
        {
            using var f = new Fixture();
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.ResetProgress(f.Source.Scope, f.Source.Epoch).Status);
            Assert.AreEqual(AccountMigrationStatus.Unavailable, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.Zero(f.Transport.Calls);
        }

        [Test]
        public void Migration_UnreconciledCommercialHistoryCannotBeBypassedByGuestBinding()
        {
            using var f = new Fixture(history: new UnreconciledHistory());
            f.Model.Earn(42); f.Save.SaveDirty(); var commit = f.Save.CommittedSnapshot.commitId;
            Assert.AreEqual(AccountMigrationStatus.Unavailable, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Transport.Calls); Assert.AreEqual(commit, f.Save.CommittedSnapshot.commitId);
            Assert.AreEqual(f.Source.Scope, f.Session.Current.Scope); Assert.AreEqual(42, f.Model.Coins);
        }
        [Test]
        public void Migration_AppliedStagesTargetBeforeSwitchAndRestoresItAfterRestart()
        {
            var store = new Store();
            using (var f = new Fixture(store))
            {
                f.Model.Earn(42);
                Assert.AreEqual(AccountMigrationStatus.AccountReady, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
                Assert.AreEqual(f.Target.Scope, f.Session.Current.Scope); Assert.AreEqual(42, f.Model.Coins);
                f.Model.Earn(3); f.Save.SaveDirty();
            }
            using var restarted = new Fixture(store);
            Assert.AreEqual(restarted.Target.Scope, restarted.Session.Current.Scope); Assert.AreEqual(45, restarted.Model.Coins);
            Assert.AreEqual(0, restarted.Transport.Calls);
        }
        [Test]
        public void Migration_ResponseLossFreezesAcrossRestartAndAbortReturningAppliedCompletesTarget()
        {
            var store = new Store(); var transport = new Transport(); AccountMigrationReceipt applied = null;
            using (var f = new Fixture(store, transport))
            {
                f.Model.Earn(31);
                transport.Handler = (_, request) => {
                    applied = new AccountMigrationReceipt { status = "Applied", migrationId = request.migrationId, sourceScope = f.Source.Scope.StorageId,
                        targetScope = f.Target.Scope.StorageId, contentId = request.contentId,
                        remote = new RemoteCloudDocument { scopeId = f.Target.Scope.StorageId, exists = true, version = 1, contentId = request.contentId, content = request.content } };
                    throw new InvalidOperationException("response lost"); };
                Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
                Assert.Throws<InvalidOperationException>(() => f.Model.Earn(1));
            }
            transport.Terminal = applied;
            using var restarted = new Fixture(store, transport);
            Assert.Throws<InvalidOperationException>(() => restarted.Model.Earn(1));
            Assert.AreEqual(AccountMigrationStatus.AccountReady, restarted.Migration.ContinueAsync(restarted.Source, restarted.Target, AccountMigrationAction.Abort).GetAwaiter().GetResult().Status);
            Assert.AreEqual(31, restarted.Model.Coins);
        }
        [Test]
        public void Migration_NotFoundNeverUnfreezesButPersistedAbortDoes()
        {
            using var f = new Fixture(); f.Model.Earn(7);
            f.Transport.Handler = (_, request) => new AccountMigrationReceipt { status = "NotFound", migrationId = request.migrationId };
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.ContinueAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.Throws<InvalidOperationException>(() => f.Model.Earn(1));
            f.Transport.Handler = null;
            Assert.AreEqual(AccountMigrationStatus.GuestReady, f.Migration.ContinueAsync(f.Source, f.Target, AccountMigrationAction.Abort).GetAwaiter().GetResult().Status);
            f.Model.Earn(2); Assert.AreEqual(9, f.Model.Coins);
            Assert.IsFalse(f.Session.Current.IsAuthenticated);
        }
        [Test]
        public void Migration_UnknownPreparedWriteDoesNotCallNetworkAndRecoversSameId()
        {
            using var f = new Fixture(); f.Save.SaveDirty();
            f.Store.WriteResult = key => key.Contains(f.Source.Scope.StorageId) ? SaveCommitStatus.Indeterminate : SaveCommitStatus.Committed;
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Transport.Calls); Assert.IsTrue(f.Save.RecoveryRequired);
            f.Store.WriteResult = null;
            var other = new CloudRequestContext(new PlayerSessionSnapshot(new SaveScope("migration-game", "test", "account:B"), 1, true, PlayerSessionState.Ready), 0, "other");
            Assert.Throws<InvalidOperationException>(() => f.Migration.ContinueAsync(f.Source, other).GetAwaiter().GetResult());
            Assert.IsTrue(f.Save.RecoveryRequired, "Wrong target must not retry the original prepared write");
            Assert.AreEqual(AccountMigrationStatus.GuestReady, f.Migration.ContinueAsync(f.Source, f.Target, AccountMigrationAction.Abort).GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, f.Transport.Calls);
        }
        [Test]
        public void Migration_DifferentTargetCannotResolveFrozenAttempt()
        {
            using var f = new Fixture(); f.Transport.Handler = (_, __) => throw new InvalidOperationException("offline");
            f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult();
            var other = new CloudRequestContext(new PlayerSessionSnapshot(new SaveScope("migration-game", "test", "account:B"), 1, true, PlayerSessionState.Ready), 0, "other");
            Assert.Throws<InvalidOperationException>(() => f.Migration.ContinueAsync(f.Source, other).GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => f.Model.Earn(1)); Assert.AreEqual(1, f.Transport.Calls);
        }
    }
}
