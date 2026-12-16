# HCGF.Network

[English](README.md)

`NetworkInstaller` 注册 `NetworkSettings` 与 `IHttpService`。`UnityWebRequestHttpService` 在 WebGL 和小游戏中使用 `UnityWebRequest` 与 `UniTask`。单线程 WebAssembly 环境禁止使用 `System.Net.Http.HttpClient`。

## 发送请求

在 `NetworkSettings.timeoutSeconds` 设置超时时间。使用 `SetDefaultHeader` 设置公共请求头。按需调用 `GetAsync`、`PostJsonAsync` 或泛型重载 `PostJsonAsync<TRequest, TResponse>`。

```csharp
_http.SetDefaultHeader("Authorization", $"Bearer {token}");

// GET with automatic retry
var res = await _http.GetAsync("/v1/config", cancellationToken: ct);

// Non-idempotent POST (allowRetry = false by default)
var receipt = await _http.PostJsonAsync<VerifyReq, VerifyRes>("/v1/iap/verify", req, cancellationToken: ct);
```

## 保护凭证

每次调用在首次异步等待前保存 URL、默认请求头和本次请求头。即使切换账号后默认令牌改变，重试仍使用原凭证。应用响应前核对主体、会话和重置代次。

携带 `Authorization`、`Cookie`、`X-API-Key` 或 `sensitiveHeaders` 所列请求头时，请求必须与 `baseUrl` 同源。客户端对这些请求禁用自动重定向。传输凭证必须使用 HTTPS，仅本机回环测试允许 HTTP。不含凭证的公共 CDN 请求可访问其他源。

## 重试策略

GET 默认使用 `allowRetry = true`。遇到 `ConnectionError`、`429` 或 `5xx` 等暂时性错误时，客户端按指数增加重试间隔。POST 默认使用 `allowRetry = false`。非幂等的领取和验单请求应保留默认值。仅当协议支持幂等时才启用重试，并复用已保存的操作 ID 和请求体。
