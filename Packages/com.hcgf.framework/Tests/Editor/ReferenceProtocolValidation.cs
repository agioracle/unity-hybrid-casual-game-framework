using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Network;
using HCGF.Save;
using HCGF.Session;
using UnityEditor;
using UnityEngine;

namespace HCGF.Tests
{
    /// <summary>Invoked only by Tools/verification/verify_cloud_protocol.py against a private, ephemeral reference backend.</summary>
    public static partial class ReferenceProtocolValidation
    {
        [Serializable] private sealed class Login { public string gameId; public string platformId; public string ownerId; public bool guest; }
        [Serializable] private sealed class Token { public string token; public string scopeId; }
        [Serializable] private sealed class Data { public int coins; }
        private sealed class Model : SaveableModel<Data>
        {
            public override string SaveKey => "protocol.wallet";
            public int Coins => this.Data.coins;
            public void Grant(int amount) => Mutate(d => d.coins += amount);
        }
        private sealed class Store : ISaveSnapshotStore, IKeyValueStorage
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
            public string Read(string key) => GetString(key);
            public SaveCommitStatus Write(string key, string value) { SetString(key, value); return SaveCommitStatus.Committed; }
            public bool HasKey(string key) => _values.ContainsKey(key);
            public string GetString(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;
            public void SetString(string key, string value) => _values[key] = value;
            public int GetInt(string key, int fallback = 0) => fallback;
            public void SetInt(string key, int value) => SetString(key, value.ToString());
            public void Delete(string key) => _values.Remove(key);
            public void Flush() { }
        }
        private sealed class ReferenceAuthenticator : IAccountAuthenticator
        {
            private readonly IHttpService _http;
            public SaveScope Scope;
            public string AccessToken { get; private set; }
            public ReferenceAuthenticator(IHttpService http, SaveScope scope) { _http = http; Scope = scope; }
            public async UniTask<AuthenticatedAccount> AuthenticateAsync(System.Threading.CancellationToken cancellationToken = default)
            {
                var login = await _http.PostJsonAsync<Login, Token>("v1/test/login", new Login {
                    gameId = Scope.GameId, platformId = Scope.PlatformId, ownerId = Scope.OwnerId, guest = false }, cancellationToken: cancellationToken);
                if (login.scopeId != Scope.StorageId) throw new InvalidOperationException("Authentication owner mismatch.");
                AccessToken = login.token;
                return new AuthenticatedAccount(Scope, login.token);
            }
            public void ClearCredentials() { }
        }
        private static int _checks;
        public static void Run() { _checks = 0; ExecuteAsync().Forget(); }
        private static async UniTaskVoid ExecuteAsync()
        {
            var report = Environment.GetEnvironmentVariable("HCGF_PROTOCOL_REPORT");
            try
            {
                var url = Environment.GetEnvironmentVariable("HCGF_PROTOCOL_URL");
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.IsLoopback || string.IsNullOrEmpty(report))
                    throw new InvalidOperationException("Use the reference protocol runner with a private loopback server.");
                var http = new UnityWebRequestHttpService(new NetworkSettings { baseUrl = url, timeoutSeconds = 5 });
                var store = new Store(); var sessionSettings = new SessionSettings("protocol-" + Guid.NewGuid().ToString("N"), "editor");
                var session = new PlayerSession(store, sessionSettings, store); session.InitializeLocal();
                var targetScope = new SaveScope(sessionSettings.GameId, sessionSettings.PlatformId, "account:reference");
                var sourceLogin = await http.PostJsonAsync<Login, Token>("v1/test/login", new Login { gameId = sessionSettings.GameId,
                    platformId = sessionSettings.PlatformId, ownerId = session.Current.Scope.OwnerId, guest = true });
                var targetLogin = await http.PostJsonAsync<Login, Token>("v1/test/login", new Login { gameId = sessionSettings.GameId,
                    platformId = sessionSettings.PlatformId, ownerId = targetScope.OwnerId, guest = false });
                Check(sourceLogin.scopeId == session.Current.Scope.StorageId && targetLogin.scopeId == targetScope.StorageId, "login owner encoding");
                var source = new CloudRequestContext(session.Current, 0, sourceLogin.token);
                var target = new CloudRequestContext(new PlayerSessionSnapshot(targetScope, 1, true, PlayerSessionState.Ready), 0, targetLogin.token);
                var settings = new SaveSettings { autoSaveInterval = 0 };
                using var save = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, session);
                var model = new Model(); save.Register(model);
                var migration = new AccountMigrationCoordinator(save, session, store, new HttpAccountMigrationTransport(http, url), settings);
                migration.RestoreActiveSession(); save.LoadAll(); model.Grant(73);
                var transport = new HttpCloudSaveTransport(http, url);
                var cloud = new CloudSaveCoordinator(save, session, transport);
                Check((await cloud.SyncAsync(source)).Status == CloudSyncStatus.Synchronized, "cloud first upload");
                var remote = await transport.ReadAsync(source); Check(remote.contentId == save.CommittedSnapshot.syncContentId, "cloud hash parity");
                var conflict = new CloudPushRequest { operationId = Guid.NewGuid().ToString("N"), baseVersion = 0, contentId = remote.contentId, content = remote.content };
                var first = await transport.PushAsync(source, conflict); var retried = await transport.PushAsync(source, conflict);
                Check(first.status == "Conflict" && JsonUtility.ToJson(first) == JsonUtility.ToJson(retried), "conflict receipt exact retry");
                http.SetDefaultHeader("X-HCGF-Test-Fault", "drop-after-commit");
                http.SetDefaultHeader("X-HCGF-Test-Fault-Id", Guid.NewGuid().ToString("N"));
                AccountMigrationResult lost;
                try { lost = await migration.BeginAsync(source, target); }
                finally
                {
                    http.RemoveDefaultHeader("X-HCGF-Test-Fault");
                    http.RemoveDefaultHeader("X-HCGF-Test-Fault-Id");
                }
                Check(lost.Status == AccountMigrationStatus.PendingRecovery && !string.IsNullOrEmpty(lost.MigrationId) &&
                    session.Current.Scope == source.Scope && save.CommittedSnapshot.recovery.Exists(r => r.blocksWrites),
                    "lost import response freezes the original guest");
                var reconciled = await migration.ContinueAsync(source, target, AccountMigrationAction.Query);
                Check(reconciled.Status == AccountMigrationStatus.AccountReady && reconciled.MigrationId == lost.MigrationId,
                    "guest migration reconciles the committed operation");
                Check(session.Current.Scope == targetScope && model.Coins == 73, "target model installation");
                var targetRemote = await transport.ReadAsync(target); Check(targetRemote.contentId == remote.contentId, "target cloud read");
                var restartSession = new PlayerSession(store, sessionSettings, store); restartSession.InitializeLocal();
                using var restarted = new SaveService(store, new JsonUtilitySerializer(), new EventBus(), settings, store, restartSession);
                var restored = new Model(); restarted.Register(restored);
                var binding = new ActiveAccountBinding(store, settings); binding.Restore(restartSession, restarted);
                restarted.LoadAll(); Check(restartSession.Current.Scope == targetScope && restored.Coins == 73 && !restartSession.Current.IsAuthenticated, "durable offline account switch");
                var accounts = new AccountSessionCoordinator(restarted, restartSession, binding, new ReferenceAuthenticator(http, targetScope));
                Check((await accounts.LoginAsync()).Succeeded && accounts.CaptureRequest().Scope == targetScope, "reauthentication with stable owner");
                Check((await accounts.LogoutAsync()).Succeeded && restored.Coins == 0, "logout to fresh guest without reimport");
                Check((await accounts.LoginAsync()).Succeeded && restored.Coins == 73, "ordinary login restores account progress");
                await ValidatePurchasesAsync(http, targetScope, sessionSettings);
                File.WriteAllText(report, "{\"status\":\"Passed\",\"checks\":" + _checks + ",\"transport\":\"UnityWebRequest\",\"backend\":\"local SQLite reference\"}\n");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                // Log exception type only: a test failure must never dump captured credentials.
                if (!string.IsNullOrEmpty(report)) File.WriteAllText(report, "{\"status\":\"Failed\",\"error\":\"" + ex.GetType().Name + "\"}\n");
                Debug.LogError("Reference protocol validation failed: " + ex.GetType().Name + " at " + ex.StackTrace);
                EditorApplication.Exit(1);
            }
        }
        private static void Check(bool condition, string check)
        { if (!condition) throw new InvalidOperationException("Failed protocol check: " + check); _checks++; Debug.Log("[Protocol] Passed " + check); }
    }
}
