# HCGF.Session

[English](README.md)

Session 管理当前玩家身份（`SaveScope`）与单调递增的会话代际（`Generation`），确保存档按游戏、平台与归属者严格隔离，并在账号切换或关闭后拒绝过期的异步回调。

| | |
|---|---|
| 程序集 | `HCGF.Session`（命名空间 `HCGF.Session`；核心契约位于 `HCGF.Core.Identity`） |
| 依赖 | `HCGF.Core`、`UniTask`、`VContainer`；组合时依赖 `IKeyValueStorage`（若已注册 `ISaveSnapshotStore` 则优先用于身份持久化确认） |
| 安装方式 | `SessionInstaller`（模块 ID `hcgf.session`；由 `FrameworkLifetimeScope` 自动安装） |

## 适用场景

使用 [HCGF.Save](../Save/README.zh-CN.md) 或任何异步流程（广告、内购、云存档、网络请求）时必需，用于在落地异步结果前确认玩家身份未发生变化。

## 接入配置

在 `FrameworkLifetimeScope` 中，框架会自动根据 `SessionGameId` 与 `SessionPlatformId(platform.Kind)` 注册 `SessionSettings`，并通过 `SessionInstaller.InstallWithRegisteredSettings(builder)` 完成装配。

在 `MinimalFrameworkLifetimeScope` 中，先注册 `IKeyValueStorage`（及可选的 `ISaveSnapshotStore`），再安装 `SessionInstaller`：

```csharp
new SessionInstaller(new SessionSettings("com.studio.mygame", "Android")).Install(builder);
```

`SessionInstaller` 会注册：

- `PlayerSession`（同时暴露自身、`IPlayerSession` 与 `IPlayerSessionController`）
- `SessionBootStep`（`Order = BootOrder.Platform + 10`，即 `10`）
- `ShutdownStep("hcgf.session", 600, ...)`

上线前请在 `FrameworkSettings.gameId` 中配置稳定 ID（模板默认 `"hcgf.sample"`）。小游戏环境下 `Application.identifier` 可能为空，切勿将其作为存档命名空间。

## 核心用法

**存档作用域**（`SaveScope`）是由 `(GameId, PlatformId, OwnerId)` 组成的不可变三元组，通过 SHA-256 哈希生成 `StorageId`。每个平台（`Editor`、`Android`、`iOS`、`WebGL`、`WeChatMiniGame`、`DouyinMiniGame`）拥有独立命名空间，不会自动互通账号。

**会话快照**（`PlayerSessionSnapshot`）将当前 `SaveScope` 与运行时 `Generation` 计数、`IsAuthenticated` 以及 `PlayerSessionState`（`Uninitialized`、`Ready`、`Transitioning`、`RecoveryRequired`、`Stopped`）绑定在一起。

| 类型 | 命名空间 | 用途 |
|---|---|---|
| `IPlayerSession` | `HCGF.Core.Identity` | 只读游戏层契约，提供 `Current` 与 `IsCurrent(captured)`。 |
| `IPlayerSessionController` | `HCGF.Core.Identity` | 协调器 SPI，提供 `BeginTransition()` 与 `CompleteTransition(...)`。 |
| `SaveScope` | `HCGF.Core.Identity` | 经校验的 `(GameId, PlatformId, OwnerId)` 身份与确定性 `StorageId`。 |
| `PlayerSessionSnapshot` | `HCGF.Core.Identity` | 不可变的瞬时会话状态；`IsReady` 要求 `State == Ready` 且 `Scope` 有效。 |
| `PlayerSession` | `HCGF.Session` | 本地游客身份初始化、持久化确认、切换围栏与关闭处理。 |
| `SessionSettings` | `HCGF.Session` | 经校验的 `GameId` 与 `PlatformId` 配置。 |
| `SessionInstaller` / `SessionBootStep` | `HCGF.Session` | DI 注册与启动期 `InitializeLocal()` 步骤。 |

```csharp
// Capture the session snapshot before starting async work
var owner = _session.Current;
if (!owner.IsReady) return;

var response = await _api.FetchProfileAsync(ct);

// Reject stale callbacks if an account switch or shutdown occurred in flight
if (!_session.IsCurrent(owner)) return;
ApplyProfile(response);
```

## 约束与避坑

- **禁止将 `Generation` 或临时登录码用作存储键。** `Generation` 仅用于运行时围栏校验；持久化归属必须使用 `SaveScope`。
- **跨异步边界前必须捕获 `IPlayerSession.Current`。** 落地结果前调用 `IsCurrent(captured)`；一旦发起身份切换，旧快照会立即失效。
- **禁止在 Presenter 中调用 `BeginTransition` 或 `CompleteTransition`。** `IPlayerSessionController` 仅供账号/迁移协调器使用；登录与游客转正请使用 [HCGF.Cloud](../Cloud/README.zh-CN.md)。
- **不可忽略 `RecoveryRequired`。** `InitializeLocal()` 首次会生成 `"guest:<guid>"` 身份，并必须确认落盘（优先通过 `ISaveSnapshotStore`，否则调用 `IKeyValueStorage.Flush()`）后才进入 `Ready`。若存储的身份损坏或写入未确认，会进入 `RecoveryRequired` 并保留同一候选 ID 等待恢复，绝不新建归属者。
- **让有序关闭先排空 Save 再停止 Session。** 关闭期间，`StopTransitions()` 会阻止新切换，同时让 Save（顺序 `650`）为当前归属者完成排空，随后在顺序 `600` 执行 `Stop()`。直接调用 `PlayerSession.Stop()` 会立即令 `IsCurrent` 失效。
- **保持 `GameId` 与 `PlatformId` 长期稳定。** 两者长度均需为 1–256 个非空白字符；变更会导致 `StorageId` 变化。

## 测试覆盖

- [SessionAndShutdownTests.cs](../../Tests/Editor/SessionAndShutdownTests.cs) — 游客身份持久化、`RecoveryRequired` 处理、代际围栏、切换守卫与关闭顺序。
- [AccountSessionTests.cs](../../Tests/Editor/AccountSessionTests.cs) — 由 [HCGF.Cloud](../Cloud/README.zh-CN.md) 协调的已认证会话切换。
