using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Network;
using UnityEngine;

namespace HCGF.Cloud
{
    [Serializable]
    public sealed class AccountMigrationRequest
    {
        public string migrationId;
        public string contentId;
        public CloudContent content;
        public string resolution;
        // Short-lived proof is added only to the outbound body; never stored in the journal.
        public string sourceToken;
    }
    [Serializable]
    public sealed class AccountMigrationReceipt
    {
        public string status;
        public string migrationId;
        public string sourceScope;
        public string targetScope;
        public string contentId;
        public RemoteCloudDocument remote;
    }
    public enum AccountMigrationAction { Import, Query, Abort }
    public interface IAccountMigrationTransport
    {
        UniTask<AccountMigrationReceipt> SendAsync(CloudRequestContext target, AccountMigrationAction action,
            AccountMigrationRequest request, CancellationToken cancellationToken = default);
    }
    public sealed class HttpAccountMigrationTransport : IAccountMigrationTransport
    {
        private readonly IHttpService _http;
        private readonly string _endpoint;
        [UnityEngine.Scripting.Preserve]
        public HttpAccountMigrationTransport(IHttpService http, string baseUrl)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var origin) ||
                (origin.Scheme != Uri.UriSchemeHttps && !(origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)) ||
                !string.IsNullOrEmpty(origin.UserInfo) || !string.IsNullOrEmpty(origin.Query) || !string.IsNullOrEmpty(origin.Fragment))
                throw new ArgumentException("Migration origin requires HTTPS (loopback HTTP for tests).", nameof(baseUrl));
            _endpoint = baseUrl.TrimEnd('/') + "/v1/migration/";
        }
        public async UniTask<AccountMigrationReceipt> SendAsync(CloudRequestContext target, AccountMigrationAction action,
            AccountMigrationRequest request, CancellationToken cancellationToken = default)
        {
            if (!Enum.IsDefined(typeof(AccountMigrationAction), action) || request == null ||
                string.IsNullOrWhiteSpace(request.sourceToken) || string.IsNullOrWhiteSpace(target.AccessToken))
                throw new ArgumentException("Migration requires both authenticated proofs and a known action.");
            var response = await _http.PostJsonAsync(_endpoint + action.ToString().ToLowerInvariant(), JsonUtility.ToJson(request),
                new Dictionary<string, string> { ["Authorization"] = "Bearer " + target.AccessToken }, false, cancellationToken);
            if (!response.IsSuccess) throw new InvalidOperationException("Migration result unresolved: " + response.StatusCode);
            return JsonUtility.FromJson<AccountMigrationReceipt>(response.Body);
        }
    }
}
