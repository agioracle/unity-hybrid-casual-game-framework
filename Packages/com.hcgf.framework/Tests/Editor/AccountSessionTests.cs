using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed partial class AccountMigrationTests
    {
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
            var transition = f.Session.BeginTransition(); f.Session.CompleteTransition(transition, f.Source.Scope, false); f.Save.RebindCurrentSession();
            auth.Delayed.TrySetResult(new AuthenticatedAccount(f.Target.Scope, "test-token"));
            Assert.AreEqual(OperationStatus.Unavailable, pending.GetAwaiter().GetResult().Status); Assert.AreEqual(f.Source.Scope, f.Session.Current.Scope);
            f.Transport.Handler = (_, req) => new AccountMigrationReceipt { migrationId = req.migrationId, status = "NotFound" };
            Assert.AreEqual(AccountMigrationStatus.PendingRecovery, f.Migration.BeginAsync(new CloudRequestContext(f.Session.Current, 0, "source"), f.Target).GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.Unavailable, accounts.LogoutAsync().GetAwaiter().GetResult().Status);
        }
    }
}
