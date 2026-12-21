# HCGF.Network

[简体中文](README.zh-CN.md)

WebGL- and mini-game-safe HTTP client built on `UnityWebRequest` and `UniTask`. Enforces origin-scoped credential protection, header validation, and safe retry defaults without using `System.Net.Http.HttpClient`.

| | |
|---|---|
| Assembly | `HCGF.Network` (namespace `HCGF.Network`) |
| Depends on | `HCGF.Core`, `UniTask`, `VContainer` |
| Installed by | `NetworkInstaller` (module `hcgf.network`); module ID `network` in Create Game (also included by `account`); `FrameworkLifetimeScope` |

## When to use

Use `IHttpService` for all REST/JSON calls to game backends or public CDNs across Android, iOS, WebGL, WeChat, and Douyin mini-games.

## Setup

`NetworkInstaller(settings)` registers `NetworkSettings` and `UnityWebRequestHttpService` as singleton `IHttpService`.

`NetworkSettings` fields:

| Field | Default | Purpose |
|---|---|---|
| `baseUrl` | `""` | Base origin for relative paths and the sole origin allowed for credential-bearing requests. |
| `sensitiveHeaders` | `["Authorization", "Cookie", "X-API-Key"]` | Additional header names treated as credentials (the three defaults are always enforced even if removed). |
| `timeoutSeconds` | `10` | Per-attempt `UnityWebRequest.timeout` (`1`–`60` s). |
| `maxRetries` | `2` | Extra attempts after the first when `allowRetry` is `true` (`0`–`5`). |
| `retryBaseDelaySeconds` | `0.75` | Base delay for linear backoff (`retryBaseDelaySeconds * attempt`, unscaled time). |

## Usage

| Type | Purpose |
|---|---|
| `IHttpService` / `UnityWebRequestHttpService` | `SetDefaultHeader`, `RemoveDefaultHeader`, `GetAsync`, `PostJsonAsync`, and typed `PostJsonAsync<TRequest, TResponse>` (uses `JsonUtility`; throws `InvalidOperationException` on non-2xx). |
| `HttpResponse` | `StatusCode`, `Body`, `Error`, and `IsSuccess` (`200`–`299` with empty `Error`). |
| `NetworkSettings` | Serializable endpoint, timeout, retry, and sensitive-header configuration. |

```csharp
_http.SetDefaultHeader("Authorization", $"Bearer {token}");

// GET retries transient failures by default (allowRetry = true)
var res = await _http.GetAsync("/v1/config", cancellationToken: ct);

// Non-idempotent POST disables retries by default (allowRetry = false)
var receipt = await _http.PostJsonAsync<VerifyReq, VerifyRes>("/v1/iap/verify", req, cancellationToken: ct);
```

## Rules

- Never use `System.Net.Http.HttpClient` in HCGF games; it is incompatible with single-threaded WebGL/mini-game WASM.
- Keep `allowRetry = false` on non-idempotent `POST` calls (e.g. IAP verification, gift claims). Enable retries only with an idempotent server protocol that reuses the saved operation ID and request body.
- Transient retries (`ConnectionError`, HTTP `429`, and `5xx`) use linear backoff (`retryBaseDelaySeconds * attempt`, unscaled time). Other `4xx` responses return immediately without retrying.
- Credential-bearing requests (`Authorization`, `Cookie`, `X-API-Key`, or any header in `sensitiveHeaders`) must target the exact `baseUrl` origin (`scheme`, `host`, `port`), must use `https://` (only loopback allows `http://` for local reference tests), and automatically set `redirectLimit = 0` so credentials are never forwarded across redirects.
- Public requests without credential headers may target external origins (e.g. a CDN).
- Each call snapshots the resolved URL and merged headers before the first `await`; retries keep the original credentials even if default headers change mid-flight. Always verify owner, session, and reset epoch before applying a response.
- URLs must be absolute `http://` or `https://` (after resolving against `baseUrl`) with no `UserInfo`, and headers cannot contain CR/LF characters.

## Tests

- [HttpRequestPolicyTests.cs](../../Tests/Editor/HttpRequestPolicyTests.cs): pre-retry credential snapshot, cross-origin and non-HTTPS credential rejection, loopback HTTP allowance, external public requests, and custom `sensitiveHeaders` enforcement.
