# HCGF.Network

[English](README.md)

基于 `UnityWebRequest` 与 `UniTask` 的 WebGL/小游戏安全 HTTP 客户端。内置同源凭据保护、请求头校验与安全重试默认值，不依赖 `System.Net.Http.HttpClient`。

| | |
|---|---|
| 程序集 | `HCGF.Network`（命名空间 `HCGF.Network`） |
| 依赖 | `HCGF.Core`、`UniTask`、`VContainer` |
| 安装方式 | `NetworkInstaller`（模块 `hcgf.network`）；Create Game 模块 ID `network`（`account` 模块亦会引入）；`FrameworkLifetimeScope` |

## 适用场景

适用于 Android、iOS、WebGL、微信与抖音小游戏中所有游戏后端 REST/JSON 请求及公共 CDN 访问。

## 配置与安装

`NetworkInstaller(settings)` 注册 `NetworkSettings` 并将 `UnityWebRequestHttpService` 注册为单例 `IHttpService`。

`NetworkSettings` 字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `baseUrl` | `""` | 相对路径的基准地址，也是允许携带凭据请求的唯一源（origin）。 |
| `sensitiveHeaders` | `["Authorization", "Cookie", "X-API-Key"]` | 视为凭据的额外请求头名称（上述三个默认头始终受保护，即使从数组移除也生效）。 |
| `timeoutSeconds` | `10` | 单次请求 `UnityWebRequest.timeout`（`1`–`60` 秒）。 |
| `maxRetries` | `2` | `allowRetry` 为 `true` 时在首次失败后的额外重试次数（`0`–`5`）。 |
| `retryBaseDelaySeconds` | `0.75` | 线性退避基准延迟（`retryBaseDelaySeconds * attempt`，非缩放时间）。 |

## 用法

| 类型 | 用途 |
|---|---|
| `IHttpService` / `UnityWebRequestHttpService` | 提供 `SetDefaultHeader`、`RemoveDefaultHeader`、`GetAsync`、`PostJsonAsync` 及泛型 `PostJsonAsync<TRequest, TResponse>`（使用 `JsonUtility`，非 2xx 时抛出 `InvalidOperationException`）。 |
| `HttpResponse` | 包含 `StatusCode`、`Body`、`Error` 与 `IsSuccess`（`200`–`299` 且 `Error` 为空）。 |
| `NetworkSettings` | 可序列化的端点、超时、重试与敏感头配置。 |

```csharp
_http.SetDefaultHeader("Authorization", $"Bearer {token}");

// GET 默认对瞬态错误自动重试（allowRetry = true）
var res = await _http.GetAsync("/v1/config", cancellationToken: ct);

// 非幂等 POST 默认关闭重试（allowRetry = false）
var receipt = await _http.PostJsonAsync<VerifyReq, VerifyRes>("/v1/iap/verify", req, cancellationToken: ct);
```

## 规则

- 禁止在 HCGF 游戏中使用 `System.Net.Http.HttpClient`，它不兼容单线程 WebGL/小游戏 WASM。
- 非幂等 `POST` 请求（如内购验单、兑换码领取）保持 `allowRetry = false`。仅在服务端协议幂等且复用已保存的操作 ID 与请求体时开启重试。
- 瞬态错误重试（`ConnectionError`、HTTP `429` 与 `5xx`）采用线性退避（`retryBaseDelaySeconds * attempt`，非缩放时间）；其余 `4xx` 响应立即返回不重试。
- 携带凭据头（`Authorization`、`Cookie`、`X-API-Key` 或 `sensitiveHeaders` 中的任意项）的请求必须指向与 `baseUrl` 完全一致的源（`scheme`、`host`、`port`），必须使用 `https://`（仅本地回环测试允许 `http://`），并自动设置 `redirectLimit = 0` 以防重定向泄露凭据。
- 不含凭据头的公开请求（如公共 CDN）可访问其他源。
- 每次调用都会在首次 `await` 前快照目标 URL 与合并后的请求头；即使中途切换账号修改了默认头，重试仍保留原始凭据。应用响应前务必核对归属账号、会话与重置代次（epoch）。
- 解析后的 URL 必须为不含 `UserInfo` 的绝对 `http://` 或 `https://` 地址，且请求头键值不得包含换行符（CR/LF）。

## 测试

- [HttpRequestPolicyTests.cs](../../Tests/Editor/HttpRequestPolicyTests.cs)：重试前凭据快照、跨源与非 HTTPS 凭据拦截、回环 HTTP 例外、公开外部请求与自定义 `sensitiveHeaders` 限制。
