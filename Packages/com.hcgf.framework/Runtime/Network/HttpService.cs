using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using UnityEngine;
using UnityEngine.Networking;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Tests")]

namespace HCGF.Network
{
    [Serializable]
    public sealed class NetworkSettings
    {
        public string baseUrl = "";
        public string[] sensitiveHeaders = { "Authorization", "Cookie", "X-API-Key" };
        [Range(1, 60)] public int timeoutSeconds = 10;
        [Range(0, 5)] public int maxRetries = 2;
        [Range(0.2f, 5f)] public float retryBaseDelaySeconds = 0.75f;
    }

    public readonly struct HttpResponse
    {
        public readonly long StatusCode;
        public readonly string Body;
        public readonly string Error;
        public bool IsSuccess => StatusCode >= 200 && StatusCode < 300 && string.IsNullOrEmpty(Error);

        public HttpResponse(long statusCode, string body, string error = null)
        {
            StatusCode = statusCode;
            Body = body;
            Error = error;
        }
    }

    /// <summary>
    /// WebGL / Mini-Game safe HTTP client built on <see cref="UnityWebRequest"/> + <see cref="UniTask"/>.
    /// Never uses <c>System.Net.Http.HttpClient</c> (incompatible with single-threaded WebGL WASM).
    /// </summary>
    public interface IHttpService
    {
        void SetDefaultHeader(string key, string value);
        void RemoveDefaultHeader(string key);

        UniTask<HttpResponse> GetAsync(string urlOrPath, IReadOnlyDictionary<string, string> headers = null,
            bool allowRetry = true, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends a JSON POST. <paramref name="allowRetry"/> defaults to <c>false</c> to avoid duplicate side effects
        /// on non-idempotent endpoints (e.g. IAP verification or gift code claims) after a timeout.
        /// </summary>
        UniTask<HttpResponse> PostJsonAsync(string urlOrPath, string jsonBody, IReadOnlyDictionary<string, string> headers = null,
            bool allowRetry = false, CancellationToken cancellationToken = default);

        UniTask<TResponse> PostJsonAsync<TRequest, TResponse>(string urlOrPath, TRequest payload,
            IReadOnlyDictionary<string, string> headers = null, bool allowRetry = false,
            CancellationToken cancellationToken = default);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class UnityWebRequestHttpService : IHttpService
    {
        private readonly NetworkSettings _settings;
        private readonly Dictionary<string, string> _defaultHeaders = new Dictionary<string, string>(8, StringComparer.OrdinalIgnoreCase);

        [UnityEngine.Scripting.Preserve]
        public UnityWebRequestHttpService(NetworkSettings settings) => _settings = settings ?? new NetworkSettings();

        public void SetDefaultHeader(string key, string value)
        {
            if (!string.IsNullOrEmpty(key)) _defaultHeaders[key] = value ?? string.Empty;
        }

        public void RemoveDefaultHeader(string key) => _defaultHeaders.Remove(key);

        public UniTask<HttpResponse> GetAsync(string urlOrPath, IReadOnlyDictionary<string, string> headers = null,
            bool allowRetry = true, CancellationToken cancellationToken = default)
        {
            var request = Prepare(urlOrPath, headers);
            return SendWithRetryAsync(
                () => UnityWebRequest.Get(request.Url),
                request,
                allowRetry,
                cancellationToken);
        }

        public UniTask<HttpResponse> PostJsonAsync(string urlOrPath, string jsonBody, IReadOnlyDictionary<string, string> headers = null,
            bool allowRetry = false, CancellationToken cancellationToken = default)
        {
            var request = Prepare(urlOrPath, headers);
            return SendWithRetryAsync(() =>
            {
                var req = new UnityWebRequest(request.Url, UnityWebRequest.kHttpVerbPOST);
                var bytes = Encoding.UTF8.GetBytes(jsonBody ?? "{}");
                req.uploadHandler = new UploadHandlerRaw(bytes) { contentType = "application/json" };
                req.downloadHandler = new DownloadHandlerBuffer();
                return req;
            }, request, allowRetry, cancellationToken);
        }

        public async UniTask<TResponse> PostJsonAsync<TRequest, TResponse>(string urlOrPath, TRequest payload,
            IReadOnlyDictionary<string, string> headers = null, bool allowRetry = false,
            CancellationToken cancellationToken = default)
        {
            var json = JsonUtility.ToJson(payload);
            var response = await PostJsonAsync(urlOrPath, json, headers, allowRetry, cancellationToken);
            if (!response.IsSuccess)
                throw new InvalidOperationException($"HTTP POST failed ({response.StatusCode}).");

            return string.IsNullOrEmpty(response.Body) ? default : JsonUtility.FromJson<TResponse>(response.Body);
        }

        private async UniTask<HttpResponse> SendWithRetryAsync(
            Func<UnityWebRequest> factory,
            RequestSnapshot request,
            bool allowRetry,
            CancellationToken ct)
        {
            var attempt = 0;
            var timeout = _settings.timeoutSeconds;
            var delayBase = _settings.retryBaseDelaySeconds;
            var maxAttempts = allowRetry ? Math.Max(1, _settings.maxRetries + 1) : 1;
            HttpResponse lastResponse = default;

            while (attempt < maxAttempts)
            {
                ct.ThrowIfCancellationRequested();
                attempt++;
                using var req = factory();
                req.timeout = timeout;
                if (request.HasCredentials) req.redirectLimit = 0;

                foreach (var kv in request.Headers) req.SetRequestHeader(kv.Key, kv.Value);

                try
                {
                    await req.SendWebRequest().ToUniTask(cancellationToken: ct);
                    return new HttpResponse(req.responseCode, req.downloadHandler?.text);
                }
                catch (UnityWebRequestException ex)
                {
                    lastResponse = new HttpResponse(ex.ResponseCode, ex.Text, ex.Message);
                    // Only retry transient network/server/rate-limit failures; 4xx client errors fail immediately.
                    var transient = ex.Result == UnityWebRequest.Result.ConnectionError || ex.ResponseCode >= 500 || ex.ResponseCode == 429;
                    if (!transient || attempt >= maxAttempts)
                    {
                        Log.Warning("Network", $"Request failed ({ex.ResponseCode}).");
                        return lastResponse;
                    }

                    var delay = delayBase * attempt;
                    await UniTask.Delay(TimeSpan.FromSeconds(delay), ignoreTimeScale: true, cancellationToken: ct);
                }
            }

            return lastResponse;
        }

        internal sealed class RequestSnapshot
        {
            internal string Url;
            internal Dictionary<string, string> Headers;
            internal bool HasCredentials;
        }
        internal RequestSnapshot Prepare(string urlOrPath, IReadOnlyDictionary<string, string> headers)
        {
            var url = ResolveUrl(urlOrPath);
            if (!Uri.TryCreate(url, UriKind.Absolute, out var destination) ||
                (destination.Scheme != Uri.UriSchemeHttps && destination.Scheme != Uri.UriSchemeHttp) || !string.IsNullOrEmpty(destination.UserInfo))
                throw new ArgumentException("HTTP requests require an absolute HTTP(S) destination without user info.");
            var copy = new Dictionary<string, string>(_defaultHeaders, StringComparer.OrdinalIgnoreCase);
            if (headers != null) foreach (var header in headers) copy[header.Key] = header.Value;
            var credentials = false;
            foreach (var header in copy)
            {
                if (string.IsNullOrWhiteSpace(header.Key) || header.Key.IndexOfAny(new[] { '\r', '\n' }) >= 0 ||
                    header.Value == null || header.Value.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    throw new ArgumentException("Invalid HTTP header.");
                if (string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(header.Key, "Cookie", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(header.Key, "X-API-Key", StringComparison.OrdinalIgnoreCase)) credentials = true;
                foreach (var name in _settings.sensitiveHeaders ?? Array.Empty<string>())
                    if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)) credentials = true;
            }
            if (credentials)
            {
                if (!Uri.TryCreate(_settings.baseUrl, UriKind.Absolute, out var origin) ||
                    origin.Scheme != destination.Scheme || !string.Equals(origin.Host, destination.Host, StringComparison.OrdinalIgnoreCase) || origin.Port != destination.Port)
                    throw new InvalidOperationException("Credential-bearing requests must use the configured baseUrl origin.");
                if (destination.Scheme != Uri.UriSchemeHttps && !destination.IsLoopback)
                    throw new InvalidOperationException("Credentials require HTTPS; HTTP is allowed only for loopback reference tests.");
            }
            return new RequestSnapshot { Url = destination.AbsoluteUri, Headers = copy, HasCredentials = credentials };
        }

        private string ResolveUrl(string urlOrPath)
        {
            if (string.IsNullOrEmpty(urlOrPath)) return _settings.baseUrl;
            if (urlOrPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                urlOrPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return urlOrPath;
            }

            var baseTrimmed = (_settings.baseUrl ?? string.Empty).TrimEnd('/');
            var pathTrimmed = urlOrPath.TrimStart('/');
            return string.IsNullOrEmpty(baseTrimmed) ? pathTrimmed : $"{baseTrimmed}/{pathTrimmed}";
        }
    }
}
