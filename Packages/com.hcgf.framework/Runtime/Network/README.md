# HCGF.Network

[简体中文](README.zh-CN.md)

`NetworkInstaller` registers `NetworkSettings` and `IHttpService`. `UnityWebRequestHttpService` uses `UnityWebRequest` and `UniTask` on WebGL and mini-games. Do not use `System.Net.Http.HttpClient` on single-threaded WebAssembly.

## Send a request

Set the timeout in `NetworkSettings.timeoutSeconds`. Use `SetDefaultHeader` for shared headers. Choose `GetAsync`, `PostJsonAsync` or the typed `PostJsonAsync<TRequest, TResponse>` overload.

```csharp
_http.SetDefaultHeader("Authorization", $"Bearer {token}");

// GET with automatic retry
var res = await _http.GetAsync("/v1/config", cancellationToken: ct);

// Non-idempotent POST (allowRetry = false by default)
var receipt = await _http.PostJsonAsync<VerifyReq, VerifyRes>("/v1/iap/verify", req, cancellationToken: ct);
```

## Protect credentials

Each call captures the URL, default headers and request headers before the first await. Retries keep the original credentials even if another account changes the default token. Check the owner, session and epoch before applying a response.

Requests with `Authorization`, `Cookie`, `X-API-Key` or headers in `sensitiveHeaders` must use the `baseUrl` origin. The client disables automatic redirects for those requests. Credentials require HTTPS. Only local loopback tests permit HTTP. Public CDN requests without credentials can use other origins.

## Retry policy

GET defaults to `allowRetry = true`. The client increases the delay exponentially for transient errors such as `ConnectionError`, `429` and `5xx`. POST defaults to `allowRetry = false`. Keep this default for non-idempotent claims and receipt checks. Enable retries only with an idempotent protocol. Reuse the saved operation ID and request body.
