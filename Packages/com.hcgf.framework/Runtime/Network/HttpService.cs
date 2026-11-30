using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using UnityEngine;
using UnityEngine.Networking;
using VContainer;
using VContainer.Unity;

namespace HCGF.Network
{
    [Serializable]
    public sealed class NetworkSettings
    {
        public string baseUrl = "";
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
        private readonly Dictionary<string, string> _defaultHeaders = new Dictionary<string, string>(8);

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
            return SendWithRetryAsync(
                () => UnityWebRequest.Get(ResolveUrl(urlOrPath)),
                headers,
                allowRetry,
                cancellationToken);
        }

        public UniTask<HttpResponse> PostJsonAsync(string urlOrPath, string jsonBody, IReadOnlyDictionary<string, string> headers = null,
            bool allowRetry = false, CancellationToken cancellationToken = default)
        {
            return SendWithRetryAsync(() =>
            {
                var req = new UnityWebRequest(ResolveUrl(urlOrPath), UnityWebRequest.kHttpVerbPOST);
                var bytes = Encoding.UTF8.GetBytes(jsonBody ?? "{}");
                req.uploadHandler = new UploadHandlerRaw(bytes) { contentType = "application/json" };
                req.downloadHandler = new DownloadHandlerBuffer();
                return req;
            }, headers, allowRetry, cancellationToken);
        }

        public async UniTask<TResponse> PostJsonAsync<TRequest, TResponse>(string urlOrPath, TRequest payload,
            IReadOnlyDictionary<string, string> headers = null, bool allowRetry = false,
            CancellationToken cancellationToken = default)
        {
            var json = JsonUtility.ToJson(payload);
            var response = await PostJsonAsync(urlOrPath, json, headers, allowRetry, cancellationToken);
            if (!response.IsSuccess)
                throw new InvalidOperationException($"HTTP POST {urlOrPath} failed ({response.StatusCode}): {response.Error}");

            return string.IsNullOrEmpty(response.Body) ? default : JsonUtility.FromJson<TResponse>(response.Body);
        }

        private async UniTask<HttpResponse> SendWithRetryAsync(
            Func<UnityWebRequest> factory,
            IReadOnlyDictionary<string, string> headers,
            bool allowRetry,
            CancellationToken ct)
        {
            var attempt = 0;
            var maxAttempts = allowRetry ? Math.Max(1, _settings.maxRetries + 1) : 1;
            HttpResponse lastResponse = default;

            while (attempt < maxAttempts)
            {
                attempt++;
                using var req = factory();
                req.timeout = _settings.timeoutSeconds;

                foreach (var kv in _defaultHeaders) req.SetRequestHeader(kv.Key, kv.Value);
                if (headers != null)
                {
                    foreach (var kv in headers) req.SetRequestHeader(kv.Key, kv.Value);
                }

                try
                {
                    await req.SendWebRequest().ToUniTask(cancellationToken: ct);
                    return new HttpResponse(req.responseCode, req.downloadHandler?.text);
                }
                catch (UnityWebRequestException ex)
                {
                    lastResponse = new HttpResponse(ex.ResponseCode, ex.Text, ex.Message);
                    var transient = ex.Result == UnityWebRequest.Result.ConnectionError || ex.ResponseCode >= 500 || ex.ResponseCode == 429;
                    if (!transient || attempt >= maxAttempts)
                    {
                        Log.Warning("Network", $"Request failed ({ex.ResponseCode}): {ex.Message}");
                        return lastResponse;
                    }

                    var delay = _settings.retryBaseDelaySeconds * attempt;
                    await UniTask.Delay(TimeSpan.FromSeconds(delay), ignoreTimeScale: true, cancellationToken: ct);
                }
            }

            return lastResponse;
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

    public sealed class NetworkInstaller : IInstaller
    {
        private readonly NetworkSettings _settings;

        public NetworkInstaller(NetworkSettings settings = null) => _settings = settings ?? new NetworkSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.Register<UnityWebRequestHttpService>(Lifetime.Singleton).As<IHttpService>();
        }
    }
}
