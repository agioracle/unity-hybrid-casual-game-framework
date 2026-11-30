# HCGF.Network

[English](README.md) | 简体中文

基于 `UnityWebRequest` 与 `UniTask` 封装的 WebGL / 小游戏安全 HTTP 客户端，杜绝在单线程 WASM 环境下不可用的 `System.Net.Http.HttpClient`。

## 核心组件

- **`IHttpService` / `UnityWebRequestHttpService`**：
  - 提供 `GetAsync`、`PostJsonAsync` 与强类型 `PostJsonAsync<TRequest, TResponse>`。
  - 内置超时控制（`NetworkSettings.timeoutSeconds`）、统一鉴权 Header（`SetDefaultHeader`）与瞬态故障（`ConnectionError`、`429`、`5xx`）指数退避重试。
  - **幂等性防重**：`GetAsync` 默认 `allowRetry = true`；`PostJsonAsync` 默认 `allowRetry = false`，防止内购验单/兑换码等非幂等接口因超时重试导致重复提交。
- **`NetworkInstaller`**：一键注册 `NetworkSettings` 与 `IHttpService`。

## 快速示例

```csharp
_http.SetDefaultHeader("Authorization", $"Bearer {token}");
var res = await _http.GetAsync("/v1/config", cancellationToken: ct);
var receipt = await _http.PostJsonAsync<VerifyReq, VerifyRes>("/v1/iap/verify", req, cancellationToken: ct);
```
