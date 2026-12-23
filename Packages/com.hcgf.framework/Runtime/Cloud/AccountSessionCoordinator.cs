using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;

namespace HCGF.Cloud
{
    /// <summary>Fresh backend-authenticated identity. OwnerId uses account: plus a stable ID, never a platform login code.</summary>
    public sealed class AuthenticatedAccount
    {
        public SaveScope Scope { get; }
        internal string AccessToken { get; }
        public AuthenticatedAccount(SaveScope scope, string accessToken)
        {
            if (!scope.IsValid || !scope.OwnerId.StartsWith("account:", StringComparison.Ordinal) || scope.OwnerId.Length <= 8 || string.IsNullOrWhiteSpace(accessToken))
                throw new ArgumentException("A stable account scope and authenticated access token are required.");
            Scope = scope; AccessToken = accessToken;
        }
    }
    /// <summary>Adapter exchanges platform credentials with its backend; tokens must never be logged or persisted by the framework.</summary>
    public interface IAccountAuthenticator
    {
        UniTask<AuthenticatedAccount> AuthenticateAsync(CancellationToken cancellationToken = default);
        void ClearCredentials();
    }
    /// <summary>Ordinary login/switch/logout. Guest asset import remains an explicit AccountMigrationCoordinator operation.</summary>
    public sealed class AccountSessionCoordinator
    {
        private readonly IAccountSaveService _save;
        private readonly IPlayerSessionController _session;
        private readonly ActiveAccountBinding _binding;
        private readonly IAccountAuthenticator _authenticator;
        private AuthenticatedAccount _credentials;
        private PlayerSessionSnapshot _credentialSession;
        private PlayerSessionSnapshot _transition;
        private SaveScope _target;
        private AuthenticatedAccount _pendingCredentials;
        private string _switchId;
        private bool _busy, _stopping;
        [UnityEngine.Scripting.Preserve]
        public AccountSessionCoordinator(SaveService save, IPlayerSessionController session, ActiveAccountBinding binding, IAccountAuthenticator authenticator)
            : this((IAccountSaveService)save, session, binding, authenticator) { }
        internal AccountSessionCoordinator(IAccountSaveService save, IPlayerSessionController session, ActiveAccountBinding binding, IAccountAuthenticator authenticator)
        { _save = save ?? throw new ArgumentNullException(nameof(save)); _session = session ?? throw new ArgumentNullException(nameof(session));
          _binding = binding ?? throw new ArgumentNullException(nameof(binding)); _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator)); }
        public async UniTask<OperationResult> LoginAsync(CancellationToken cancellationToken = default)
        {
            if (!CanStart()) return new OperationResult(OperationStatus.Unavailable, "account_not_ready");
            if (cancellationToken.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            _busy = true; var owner = _session.Current;
            try
            {
                var account = await _authenticator.AuthenticateAsync(cancellationToken);
                if (cancellationToken.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
                if (_stopping || !_session.IsCurrent(owner) || account == null) return new OperationResult(OperationStatus.Unavailable, "stale_authentication");
                if (account.Scope.GameId != owner.Scope.GameId || account.Scope.PlatformId != owner.Scope.PlatformId)
                    return new OperationResult(OperationStatus.Rejected, "foreign_account");
                return Switch(account.Scope, account);
            }
            catch (OperationCanceledException) { return new OperationResult(OperationStatus.Cancelled); }
            catch (Exception) { return new OperationResult(_switchId == null ? OperationStatus.Unavailable : OperationStatus.PendingRecovery, "account_recovery", _switchId); }
            finally { _busy = false; }
        }
        public UniTask<OperationResult> LogoutAsync(CancellationToken cancellationToken = default)
        {
            if (!CanStart()) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "account_not_ready"));
            if (cancellationToken.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            var owner = _session.Current.Scope;
            // Never reopen an imported/frozen guest balance after logout. Persist a fresh empty guest scope first.
            return UniTask.FromResult(Switch(new SaveScope(owner.GameId, owner.PlatformId, "guest:" + Guid.NewGuid().ToString("N")), null));
        }
        private bool CanStart() => !_busy && !_stopping && _switchId == null && _session.Current.IsReady && _save.IsLoaded &&
            !_save.RecoveryRequired && _binding.Journal != null && !_save.CommittedSnapshot.recovery.Exists(r => r.blocksWrites);
        private OperationResult Switch(SaveScope target, AuthenticatedAccount account)
        {
            try
            {
                _save.SaveDirty();
                _save.PrepareAccountScope(target, false); // No source mutation or owner publication before target validation succeeds.
                var hadCredentials = _credentials != null && _session.IsCurrent(_credentialSession);
                _transition = _session.BeginTransition(); // Fence all old callbacks before the active-owner write.
                _target = target; _pendingCredentials = account; _switchId = Guid.NewGuid().ToString("N");
                var result = _binding.CommitOwner(target, _switchId);
                if (result.Status == SaveCommitStatus.NotCommitted)
                {
                    _session.CompleteTransition(_transition, _transition.Scope, _transition.IsAuthenticated);
                    _save.RebindCurrentSession();
                    if (hadCredentials) _credentialSession = _session.Current;
                    _switchId = null; _pendingCredentials = null;
                    return result.ToOperationResult();
                }
                if (result.Status != SaveCommitStatus.Committed) return new OperationResult(OperationStatus.PendingRecovery, "account_switch", _switchId);
                return FinishSwitch();
            }
            catch (Exception) { return new OperationResult(_switchId == null ? OperationStatus.Unavailable : OperationStatus.PendingRecovery, "account_recovery", _switchId); }
        }
        public OperationResult RecoverSwitch()
        {
            if (_busy || _switchId == null || _stopping) return new OperationResult(OperationStatus.Unavailable, "no_pending_switch");
            try
            {
                if (!_binding.RecoverOwner(_target, _switchId))
                    return new OperationResult(OperationStatus.PendingRecovery, "account_switch", _switchId);
                return FinishSwitch();
            }
            catch (Exception) { return new OperationResult(OperationStatus.PendingRecovery, "account_recovery", _switchId); }
        }
        private OperationResult FinishSwitch()
        {
            if (_session.Current.State == PlayerSessionState.Transitioning)
                _session.CompleteTransition(_transition, _target, _pendingCredentials != null);
            if (_session.Current.Scope != _target) throw new InvalidOperationException("Switch owner changed.");
            _save.RebindCurrentSession();
            _credentials = _pendingCredentials; _credentialSession = _session.Current;
            var id = _switchId; _switchId = null; _pendingCredentials = null;
            if (_credentials == null)
                try { _authenticator.ClearCredentials(); } catch (Exception e) { Log.Warning("Account", "Credential cleanup failed: " + e.GetType().Name); }
            return new OperationResult(OperationStatus.Completed, receipt: id);
        }
        public CloudRequestContext CaptureRequest()
        {
            if (_credentials == null || !_session.IsCurrent(_credentialSession) || !_session.Current.IsAuthenticated || !_save.IsLoaded || _save.RecoveryRequired)
                throw new InvalidOperationException("Authenticate the current account before online operations.");
            return new CloudRequestContext(_session.Current, _save.CommittedSnapshot.epoch, _credentials.AccessToken);
        }
        public void StopAccepting() => _stopping = true;
        public async UniTask DrainAsync() { while (_busy) await UniTask.Yield(); }
    }
}
