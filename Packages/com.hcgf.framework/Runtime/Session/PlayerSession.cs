using System;
using HCGF.Core.Identity;
using HCGF.Core.Storage;

namespace HCGF.Session
{
    /// <summary>Local identity and callback fencing. A transition never publishes a new owner before its coordinator completes.</summary>
    public sealed class PlayerSession : IPlayerSessionController
    {
        private readonly IKeyValueStorage _storage;
        private readonly SessionSettings _settings;
        private readonly ISaveSnapshotStore _identityStore;
        private long _generation;
        private string _pendingGuestId;
        private bool _initialized;
        private bool _closing;
        public PlayerSessionSnapshot Current { get; private set; }

        [UnityEngine.Scripting.Preserve]
        public PlayerSession(IKeyValueStorage storage, SessionSettings settings, ISaveSnapshotStore identityStore = null)
        { _storage = storage ?? throw new ArgumentNullException(nameof(storage)); _settings = settings ?? throw new ArgumentNullException(nameof(settings)); _identityStore = identityStore; }

        public void InitializeLocal()
        {
            if (Current.IsReady) return;
            if (_closing || _initialized || Current.State == PlayerSessionState.Stopped || Current.State == PlayerSessionState.Transitioning)
                throw new InvalidOperationException("Session cannot initialize while transitioning or stopped.");
            var prefix = new SaveScope(_settings.GameId, _settings.PlatformId, "local-identity").StorageId;
            var key = "hcgf.identity." + prefix;
            try
            {
                var stored = _identityStore?.Read(key);
                var exists = _identityStore != null ? stored != null : _storage.HasKey(key);
                var id = _identityStore != null ? stored : exists ? _storage.GetString(key) : null;
                if (!exists && _identityStore != null && _storage.HasKey(key))
                {
                    // Switching from preference-backed identity to confirmed files must retain the same owner.
                    id = _storage.GetString(key);
                    exists = true;
                }
                if (!exists)
                {
                    id = _pendingGuestId ??= Guid.NewGuid().ToString("N");
                    if (_identityStore == null) _storage.SetString(key, id);
                }
                if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidOperationException("Stored guest identity is invalid; recovery is required. Do not create a new owner.");
                // Retry the same identity after an uncertain flush. A cached read alone cannot establish persistence.
                if (_identityStore == null) _storage.Flush();
                else
                {
                    if (!_identityStore.Capabilities.ConfirmsPersistence || !_identityStore.Capabilities.IndependentRecords ||
                        _identityStore.Write(key, id) != SaveCommitStatus.Committed)
                        throw new InvalidOperationException("Guest identity persistence is unconfirmed; retain the same candidate for recovery.");
                }
                Current = new PlayerSessionSnapshot(new SaveScope(_settings.GameId, _settings.PlatformId, "guest:" + id), checked(++_generation), false, PlayerSessionState.Ready);
                _pendingGuestId = null;
                _initialized = true;
            }
            catch
            {
                Current = new PlayerSessionSnapshot(Current.Scope, checked(++_generation), false, PlayerSessionState.RecoveryRequired);
                throw;
            }
        }

        public bool IsCurrent(PlayerSessionSnapshot captured) => captured.IsReady && Current.IsReady && captured.Generation == Current.Generation && captured.Scope == Current.Scope;

        /// <summary>Advanced coordination SPI. Caller first stops new work and drains the current scope.</summary>
        public PlayerSessionSnapshot BeginTransition()
        {
            HCGF.Core.MainThreadGuard.Require();
            if (_closing || !Current.IsReady) throw new InvalidOperationException("Session is not ready to transition.");
            Current = new PlayerSessionSnapshot(Current.Scope, checked(++_generation), Current.IsAuthenticated, PlayerSessionState.Transitioning);
            return Current;
        }

        /// <summary>Only after durable migration/switch evidence is confirmed by the owning coordinator.</summary>
        public void CompleteTransition(PlayerSessionSnapshot transition, SaveScope target, bool authenticated)
        {
            HCGF.Core.MainThreadGuard.Require();
            RequireTransition(transition);
            if (!target.IsValid || target.GameId != _settings.GameId || target.PlatformId != _settings.PlatformId)
                throw new ArgumentException("Target must belong to the same game and platform.", nameof(target));
            Current = new PlayerSessionSnapshot(target, checked(++_generation), authenticated, PlayerSessionState.Ready);
        }

        public void RequireRecovery(PlayerSessionSnapshot transition)
        {
            HCGF.Core.MainThreadGuard.Require();
            RequireTransition(transition);
            Current = new PlayerSessionSnapshot(Current.Scope, checked(++_generation), Current.IsAuthenticated, PlayerSessionState.RecoveryRequired);
        }

        // Keep the current identity valid for in-flight owners until persistence has drained.
        internal void StopTransitions() => _closing = true;

        public void Stop() => Current = new PlayerSessionSnapshot(Current.Scope, checked(++_generation), Current.IsAuthenticated, PlayerSessionState.Stopped);

        private void RequireTransition(PlayerSessionSnapshot transition)
        {
            if (Current.State != PlayerSessionState.Transitioning || transition.State != PlayerSessionState.Transitioning ||
                transition.Generation != Current.Generation || transition.Scope != Current.Scope)
                throw new InvalidOperationException("Stale or invalid session transition.");
        }
    }

    public sealed class SessionSettings
    {
        public string GameId { get; }
        public string PlatformId { get; }
        public SessionSettings(string gameId, string platformId)
        {
            var scope = new SaveScope(gameId, platformId, "validate");
            GameId = scope.GameId; PlatformId = scope.PlatformId;
        }
    }
}
