# HCGF.Network

English | [简体中文](README.zh-CN.md)

WebGL & Mini-Game safe HTTP client built on `UnityWebRequest` and `UniTask`. Never uses `System.Net.Http.HttpClient` (which is incompatible with single-threaded WASM runtimes).

## Key Components

- **`IHttpService` / `UnityWebRequestHttpService`**:
  - Supports `GetAsync`, `PostJsonAsync`, and strongly typed `PostJsonAsync<TRequest, TResponse>`.
  - Automatic timeout (`NetworkSettings.timeoutSeconds`), default auth headers (`SetDefaultHeader`), and exponential retry on transient errors (`ConnectionError`, `429`, `5xx`).
  - **Idempotency safety**: `GetAsync` defaults to `allowRetry = true`; `PostJsonAsync` defaults to `allowRetry = false` so non-idempotent endpoints (IAP receipt validation, gift claims) never double-submit on timeout.
- **`NetworkInstaller`**: Registers `NetworkSettings` and `IHttpService`.

## Quick Usage

```csharp
_http.SetDefaultHeader("Authorization", $"Bearer {token}");

// GET with automatic retry
var res = await _http.GetAsync("/v1/config", cancellationToken: ct);

// Non-idempotent POST (allowRetry = false by default)
var receipt = await _http.PostJsonAsync<VerifyReq, VerifyRes>("/v1/iap/verify", req, cancellationToken: ct);
```
