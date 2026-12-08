using System;
using System.Collections.Generic;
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
            using var f = new Fixture(); f.Save.SaveDirty(); f.Store.Next = SaveCommitStatus.Indeterminate;
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(f.Source, f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Transport.Calls); Assert.IsTrue(f.Save.RecoveryRequired);
            f.Store.Next = SaveCommitStatus.Committed;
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
