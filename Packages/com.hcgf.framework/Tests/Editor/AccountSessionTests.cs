using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using NUnit.Framework;
using HCGF.Core.Modules;
using HCGF.Core.Lifecycle;
using HCGF.Core.Events;
using HCGF.Save;
using System.Linq;
using VContainer;

namespace HCGF.Tests
{
    public sealed partial class AccountMigrationTests
    {
        // Legacy saves have no account capability.
        private sealed class OtherSave : ISaveService
        {
            public bool IsLoaded => false;
            public bool RecoveryRequired => false;
            public SaveSnapshot CommittedSnapshot => throw new NotSupportedException();
            public void Register(ISaveable saveable) => throw new NotSupportedException();
            public void LoadAll() => throw new NotSupportedException();
            public void SaveDirty() => throw new NotSupportedException();
            public void SaveAll() => throw new NotSupportedException();
            public SaveBatch BeginBatch() => throw new NotSupportedException();
            public SaveCommitResult Commit(SaveBatch batch) => throw new NotSupportedException();
            public SaveCommitResult RecoverPending() => throw new NotSupportedException();
            public SaveCommitResult ResetProgress(SaveScope scope, long epoch) => throw new NotSupportedException();
            public void DeleteAll() => throw new NotSupportedException();
        }

        [Test]
        public void PrebuiltBindingNeedsNoStoreForLoginButMigrationStillRequiresStoreAndSettings()
        {
            var store = new Store();
            var settings = new SaveSettings { autoSaveInterval = 0 };
            var session = new Session();
            using var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session);
            ContainerBuilder Compose()
            {
                var builder = new ContainerBuilder();
                builder.RegisterInstance<IPlayerSessionController>(session);
                builder.RegisterInstance(save).AsSelf().As<ISaveService>();
                builder.RegisterInstance(new ActiveAccountBinding(store, settings));
                new AccountSessionInstaller(new Authenticator()).Install(builder);
                return builder;
            }
            using var login = Compose().Build();
            Assert.IsNotNull(login.Resolve<AccountSessionCoordinator>());
            Assert.AreEqual(1, login.Resolve<System.Collections.Generic.IEnumerable<IBootStep>>().OfType<AccountBindingBootStep>().Count());
            var both = Compose();
            new AccountMigrationInstaller(new Transport()).Install(both);
            var error = Assert.Throws<InvalidOperationException>(() => both.ValidateModules());
            StringAssert.Contains("hcgf.account-migration", error.Message);
            StringAssert.Contains(typeof(ISaveSnapshotStore).FullName, error.Message);
            both.RegisterInstance<ISaveSnapshotStore>(store);
            StringAssert.Contains(typeof(SaveSettings).FullName,
                Assert.Throws<InvalidOperationException>(() => both.ValidateModules()).Message);
            both.RegisterInstance(settings);
            using var root = both.Build();
            Assert.IsNotNull(root.Resolve<AccountMigrationCoordinator>());
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void AccountCompositionChecksDeclaredAndSelectedSave(bool login, bool migration)
        {
            var store = new Store();
            var session = new Session();
            var settings = new SaveSettings { autoSaveInterval = 0 };
            using var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session);
            int factories = 0;
            ContainerBuilder Compose(bool concrete, bool custom)
            {
                var b = new ContainerBuilder();
                b.RegisterInstance<IPlayerSessionController>(session);
                b.RegisterInstance<ISaveSnapshotStore>(store);
                b.RegisterInstance(settings);
                if (concrete) b.RegisterInstance(save).AsSelf().As<ISaveService>();
                if (custom) b.Register<ISaveService>(_ => { factories++; return new OtherSave(); }, Lifetime.Singleton);
                if (login) new AccountSessionInstaller(new Authenticator()).Install(b);
                if (migration) new AccountMigrationInstaller(new Transport()).Install(b);
                return b;
            }

            var module = login ? "hcgf.account-session" : "hcgf.account-migration";
            var missing = Compose(false, true);
            missing.ValidateModules();
            Assert.Zero(factories);
            var error = Assert.Throws<InvalidOperationException>(() => missing.Build());
            StringAssert.Contains(module, error.Message);
            StringAssert.Contains(nameof(IAccountSaveService), error.Message);
            Assert.AreEqual(1, factories);
            factories = 0;
            using var mismatch = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session);
            var twoSaves = Compose(true, false);
            twoSaves.Register<ISaveService>(_ => mismatch, Lifetime.Singleton);
            StringAssert.Contains("shared account save", Assert.Throws<InvalidOperationException>(() => twoSaves.Build()).Message);
            Assert.IsFalse(mismatch.IsLoaded);
            var split = Compose(true, true);
            split.ValidateModules();
            Assert.Zero(factories);
            StringAssert.Contains(module, Assert.Throws<InvalidOperationException>(() => split.Build()).Message);
            Assert.AreEqual(1, factories);
            Assert.IsFalse(save.IsLoaded);

            using var root = Compose(true, false).Build();
            Assert.AreSame(save, root.Resolve<ISaveService>());
            if (login) Assert.IsNotNull(root.Resolve<AccountSessionCoordinator>());
            if (migration) Assert.IsNotNull(root.Resolve<AccountMigrationCoordinator>());
            var step = root.Resolve<System.Collections.Generic.IEnumerable<IBootStep>>().OfType<AccountBindingBootStep>().Single();
            Assert.Greater(step.Order, BootOrder.Platform + 10);
            Assert.Less(step.Order, BootOrder.Save);
            step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            Assert.IsFalse(save.IsLoaded);
        }

        private sealed class Authenticator : IAccountAuthenticator
        {
            public string Owner = "account:A";
            public UniTaskCompletionSource<AuthenticatedAccount> Delayed;
            public int Clears;
            public UniTask<AuthenticatedAccount> AuthenticateAsync(CancellationToken cancellationToken = default)
                => Delayed?.Task ?? UniTask.FromResult(new AuthenticatedAccount(new SaveScope("migration-game", "test", Owner), "test-token"));
            public void ClearCredentials() => Clears++;
        }
        [Test]
        public void Account_LoginSwitchLogoutDoNotImportGuestAssets_AndRestartRequiresFreshAuthentication()
        {
            var store = new Store();
            using (var f = new Fixture(store))
            {
                f.Model.Earn(70);
                var auth = new Authenticator(); var accounts = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, auth);
                Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(0, f.Model.Coins); Assert.IsTrue(f.Session.Current.IsAuthenticated);
                Assert.AreEqual(f.Session.Current.Scope, accounts.CaptureRequest().Scope);
                f.Model.Earn(11); auth.Owner = "account:B";
                Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded); Assert.AreEqual(0, f.Model.Coins);
                f.Model.Earn(22); auth.Owner = "account:A";
                Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded); Assert.AreEqual(11, f.Model.Coins);
                Assert.IsTrue(accounts.LogoutAsync().GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(0, f.Model.Coins); Assert.IsFalse(f.Session.Current.IsAuthenticated); Assert.AreEqual(1, auth.Clears);
                Assert.Throws<InvalidOperationException>(() => accounts.CaptureRequest());
                Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded); Assert.AreEqual(11, f.Model.Coins);
            }
            using var restart = new Fixture(store);
            Assert.AreEqual("account:A", restart.Session.Current.Scope.OwnerId); Assert.AreEqual(11, restart.Model.Coins);
            Assert.IsFalse(restart.Session.Current.IsAuthenticated, "Persisted owner is not fresh authentication.");
        }
        [TestCase(SaveCommitStatus.Indeterminate)]
        [TestCase(SaveCommitStatus.NotCommitted)]
        public void Account_ActivePointerFailureNeverExposesMixedOwners_AndSameCandidateCanRecover(SaveCommitStatus fault)
        {
            using var f = new Fixture(); var original = f.Session.Current;
            var bindingId = new SaveScope(original.Scope.GameId, original.Scope.PlatformId, "binding:" + original.Scope.StorageId).StorageId;
            f.Store.WriteResult = key => key.Contains(bindingId) ? fault : SaveCommitStatus.Committed;
            var accounts = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, new Authenticator());
            var result = accounts.LoginAsync().GetAwaiter().GetResult();
            Assert.AreEqual(original.Scope, f.Session.Current.Scope); Assert.IsFalse(f.Session.IsCurrent(original));
            if (fault == SaveCommitStatus.Indeterminate)
            {
                Assert.AreEqual(OperationStatus.PendingRecovery, result.Status);
                Assert.Throws<InvalidOperationException>(() => f.Model.Earn(1));
                f.Store.WriteResult = null;
                Assert.IsTrue(accounts.RecoverSwitch().Succeeded); Assert.AreEqual("account:A", f.Session.Current.Scope.OwnerId);
            }
            else { Assert.AreEqual(OperationStatus.Rejected, result.Status); Assert.IsTrue(f.Session.Current.IsReady); }
        }
        [Test]
        public void Account_RejectedSwitchPreservesPreviouslyAuthenticatedOwner()
        {
            using var f = new Fixture();
            var auth = new Authenticator();
            var accounts = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, auth);
            Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded);
            var first = accounts.CaptureRequest();
            auth.Owner = "account:B";
            var bindingId = new SaveScope(f.Source.Scope.GameId, f.Source.Scope.PlatformId, "binding:" + f.Source.Scope.StorageId).StorageId;
            f.Store.WriteResult = key => key.Contains(bindingId) ? SaveCommitStatus.NotCommitted : SaveCommitStatus.Committed;
            Assert.AreEqual(OperationStatus.Rejected, accounts.LoginAsync().GetAwaiter().GetResult().Status);
            Assert.AreEqual(first.Scope, accounts.CaptureRequest().Scope);
            Assert.AreNotEqual(first.SessionGeneration, accounts.CaptureRequest().SessionGeneration);
        }

        [Test]
        public void Account_UnknownActivePointerRestartUsesCommittedOwnerWithoutDuplicatingGuestBalance()
        {
            var store = new Store();
            using (var f = new Fixture(store))
            {
                f.Model.Earn(35);
                var bindingId = new SaveScope(f.Source.Scope.GameId, f.Source.Scope.PlatformId, "binding:" + f.Source.Scope.StorageId).StorageId;
                store.WriteResult = key => key.Contains(bindingId) ? SaveCommitStatus.Indeterminate : SaveCommitStatus.Committed;
                var accounts = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, new Authenticator());
                Assert.AreEqual(OperationStatus.PendingRecovery, accounts.LoginAsync().GetAwaiter().GetResult().Status);
            }
            store.WriteResult = null;
            using var restarted = new Fixture(store);
            Assert.AreEqual("account:A", restarted.Session.Current.Scope.OwnerId); Assert.AreEqual(0, restarted.Model.Coins);
            Assert.IsFalse(restarted.Session.Current.IsAuthenticated);
        }
        [Test]
        public void Account_LateAuthenticationCannotOverrideAnotherTransition_AndFrozenMigrationCannotBeBypassed()
        {
            using var f = new Fixture(); var auth = new Authenticator { Delayed = new UniTaskCompletionSource<AuthenticatedAccount>() };
            var accounts = new AccountSessionCoordinator(f.Save, f.Session, f.Binding, auth);
            var pending = accounts.LoginAsync();
            var transition = f.Session.BeginTransition(); f.Session.CompleteTransition(transition, f.Source.Scope, false); ((IAccountSaveService)f.Save).RebindCurrentSession();
            auth.Delayed.TrySetResult(new AuthenticatedAccount(f.Target.Scope, "test-token"));
            Assert.AreEqual(OperationStatus.Unavailable, pending.GetAwaiter().GetResult().Status); Assert.AreEqual(f.Source.Scope, f.Session.Current.Scope);
            f.Transport.Handler = (_, req) => new AccountMigrationReceipt { migrationId = req.migrationId, status = "NotFound" };
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(new CloudRequestContext(f.Session.Current, 0, "source"), f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.Unavailable, accounts.LogoutAsync().GetAwaiter().GetResult().Status);
        }
    }
}
