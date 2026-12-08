using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Identity;
using HCGF.Network;
using HCGF.Save;
using UnityEngine;

namespace HCGF.Cloud
{
    /// <summary>Immutable credentials captured for one owner/session. Never put tokens in URLs or logs.</summary>
    public readonly struct CloudRequestContext
    {
        public SaveScope Scope { get; }
        public long SessionGeneration { get; }
        public long Epoch { get; }
        internal string AccessToken { get; }
        public CloudRequestContext(PlayerSessionSnapshot session, long epoch, string accessToken)
        {
            if (!session.IsReady || epoch < 0 || string.IsNullOrWhiteSpace(accessToken)) throw new ArgumentException("A ready session, epoch and token are required.");
            Scope = session.Scope; SessionGeneration = session.Generation; Epoch = epoch; AccessToken = accessToken;
        }
    }
    [Serializable]
    public sealed class CloudContent
    {
        public long epoch;
        public List<SnapshotEntry> entries = new List<SnapshotEntry>();
    }
    [Serializable]
    public sealed class RemoteCloudDocument
    {
        public string scopeId;
        public bool exists;
        public long version;
        public string contentId;
        public CloudContent content;
    }
    [Serializable]
    public sealed class CloudPushRequest
    {
        public string operationId;
        public long baseVersion;
        public string contentId;
        public CloudContent content;
    }
    [Serializable]
    public sealed class CloudPushReceipt
    {
        public string scopeId;
        public string status;
        public string reason;
        public string operationId;
        public long version;
        public string contentId;
        public RemoteCloudDocument current;
    }
    public interface ICloudSaveTransport
    {
        UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken cancellationToken = default);
        UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken cancellationToken = default);
    }

    /// <summary>Protocol v1 adapter. Installation is explicit; local IAA has no Cloud assembly dependency.</summary>
    public sealed class HttpCloudSaveTransport : ICloudSaveTransport
    {
        private readonly IHttpService _http;
        private readonly string _endpoint;
        [UnityEngine.Scripting.Preserve]
        public HttpCloudSaveTransport(IHttpService http, string baseUrl)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var origin) ||
                (origin.Scheme != Uri.UriSchemeHttps && !(origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)) ||
                !string.IsNullOrEmpty(origin.UserInfo) || !string.IsNullOrEmpty(origin.Query) || !string.IsNullOrEmpty(origin.Fragment))
                throw new ArgumentException("Cloud origin requires HTTPS (loopback HTTP for reference tests only).", nameof(baseUrl));
            _endpoint = baseUrl.TrimEnd('/') + "/v1/cloud";
        }
        public async UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken cancellationToken = default)
        {
            var response = await _http.GetAsync(_endpoint, Headers(context), allowRetry: true, cancellationToken: cancellationToken);
            if (!response.IsSuccess) throw new InvalidOperationException("Cloud read failed: " + response.StatusCode);
            var result = JsonUtility.FromJson<RemoteCloudDocument>(response.Body);
            if (result == null || result.scopeId != context.Scope.StorageId) throw new InvalidOperationException("Cloud response owner mismatch.");
            Validate(result);
            return result;
        }
        public async UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.operationId) || request.baseVersion < 0 ||
                request.content == null || request.content.epoch != context.Epoch || request.contentId != Hash(request.content))
                throw new ArgumentException("Invalid cloud push request.", nameof(request));
            // Capture caller-owned DTOs before the first await, and never retry an unjournaled POST here.
            var operationId = request.operationId; var contentId = request.contentId; var baseVersion = request.baseVersion;
            var response = await _http.PostJsonAsync(_endpoint, JsonUtility.ToJson(request), Headers(context), allowRetry: false, cancellationToken: cancellationToken);
            if (!response.IsSuccess) throw new InvalidOperationException("Cloud push result is unresolved: " + response.StatusCode);
            var result = JsonUtility.FromJson<CloudPushReceipt>(response.Body);
            if (result == null || result.scopeId != context.Scope.StorageId) throw new InvalidOperationException("Cloud receipt owner mismatch.");
            if (result.status == "Applied")
            {
                if (result.operationId != operationId || result.contentId != contentId || result.version != baseVersion + 1)
                    throw new InvalidOperationException("Cloud receipt does not match the captured request.");
            }
            else if (result.status == "Conflict")
            {
                if (result.operationId != operationId || result.current?.scopeId != context.Scope.StorageId)
                    throw new InvalidOperationException("Conflict receipt ownership mismatch.");
                Validate(result.current);
            }
            else if (result.status != "Rejected") throw new InvalidOperationException("Unknown cloud receipt status.");
            return result;
        }
        internal static string Hash(CloudContent content)
        {
            if (content == null || content.epoch < 0 || content.entries == null) throw new InvalidOperationException("Invalid cloud content.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in content.entries)
                if (entry == null || !entry.syncEligible || string.IsNullOrWhiteSpace(entry.saveKey) ||
                    string.IsNullOrWhiteSpace(entry.moduleId) || entry.schemaVersion < 1 || entry.payload == null || !keys.Add(entry.saveKey) ||
                    !Enum.IsDefined(typeof(SaveResetPolicy), entry.resetPolicy))
                    throw new InvalidOperationException("Invalid cloud entry.");
            return new SaveSnapshot { epoch = content.epoch, entries = content.entries }.ComputeContentId();
        }
        private static void Validate(RemoteCloudDocument document)
        {
            if (document == null || document.version < 0 || (!document.exists && document.version != 0) ||
                (document.exists && (document.version < 1 || document.content == null || document.content.epoch < 0 || document.contentId != Hash(document.content))))
                throw new InvalidOperationException("Malformed cloud document.");
        }
        private static IReadOnlyDictionary<string, string> Headers(CloudRequestContext context)
        {
            if (!context.Scope.IsValid || string.IsNullOrEmpty(context.AccessToken)) throw new InvalidOperationException("Cloud context is uninitialized.");
            return new Dictionary<string, string> { ["Authorization"] = "Bearer " + context.AccessToken };
        }
    }
}
