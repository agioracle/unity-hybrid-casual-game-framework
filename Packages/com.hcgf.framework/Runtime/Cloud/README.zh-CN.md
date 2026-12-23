# HCGF.Cloud

[English](README.md)

账号会话切换、持久化当前账号绑定、一次性 App 游客转账号迁移，以及面向普通进度的比较并交换（CAS）云存档同步。

| | |
|---|---|
| Assembly | `HCGF.Cloud`（命名空间 `HCGF.Cloud`） |
| Depends on | `HCGF.Core`, `HCGF.Save`, `HCGF.Network`, `UniTask`, `VContainer` |
| Installed by | `AccountSessionInstaller`, `AccountMigrationInstaller`, `CloudSaveInstaller`（Create Game 模块 ID `account` 与 `cloud`；`iap` 依赖 `account`） |

## 适用场景

当游戏需要实名/平台账号登录、账号切换、一次性游客进度导入或云端进度同步时安装 `HCGF.Cloud`。纯本地广告游戏无需安装这些安装器。

**自定义装配。** 登录和迁移都需要 `IPlayerSessionController`。将实现 `IAccountSaveService` 的单例注册为 `ISaveService` 即可。两个安装器从游戏选用的同一实例获取账号能力，并共享一个绑定启动步骤。预建 `ActiveAccountBinding` 仅可省去登录对 `ISaveSnapshotStore` 和 `SaveSettings` 的依赖。迁移仍需两者。`ValidateModules` 仅读取注册声明。构建容器时，缺少账号能力、瞬态存档或额外注册指向不同实例都会被拒绝。

游客导入前先检查来源、重置代次、未决交易和目标存档。目标有未同步进度时先登录该账号并对账，保留游客档。响应丢失后用原双方的凭证调用 `ContinueAsync` 查询同一迁移。冲突时显式选择保留远端或中止。

## 配置与安装

在 `ConfigureGame` 中于 Session 和 Save 之后按需安装：

- `new AccountSessionInstaller(IAccountAuthenticator).Install(builder)` — 启用登录、切号与登出；注册 `ShutdownStep`（顺序 `960`）。
- `new AccountMigrationInstaller(IAccountMigrationTransport).Install(builder)` — 仅在需要显式导入 App 游客进度时安装；注册 `ShutdownStep`（顺序 `950`）。两个账号安装器共享同一个 `ActiveAccountBinding` 与 `AccountBindingBootStep`（`BootOrder.Platform + 20`，在本地 Session 与 Save 启动步骤之间执行）。
- `new CloudSaveInstaller(ICloudSaveTransport).Install(builder)` — 为 `SyncEligible` 存档模型启用 `ICloudSaveCoordinator`；注册 `ShutdownStep`（顺序 `900`）。

`HttpCloudSaveTransport(IHttpService, baseUrl)`（`/v1/cloud`）与 `HttpAccountMigrationTransport(IHttpService, baseUrl)`（`/v1/migration/{import|query|abort}`）基于 HTTPS 实现 Protocol v1（仅本地回环测试允许 HTTP）。

### 开发模拟与生产适配器

- **开发模拟**：在 Create Game 勾选 `account`（及可选 `cloud`）会生成 `DevelopmentAccountInstaller`（受 `#if UNITY_EDITOR || DEVELOPMENT_BUILD` 保护），它在单设备 `ISaveSnapshotStore` 中运行本地沙盒（`account:local-test`，令牌 `"test"`），不发网络请求。
- **参考测试后端**：`Tools/reference_backend/server.py` 提供本地 SQLite Protocol v1 服务用于自动化验证。本地沙盒与参考适配器均不声明 `[ProductionAdapter]`。
- **生产环境**：发布前必须将 `DevelopmentAccountInstaller` 替换为真实的 `IAccountAuthenticator`、`ICloudSaveTransport` 及（若启用）`IAccountMigrationTransport`，为对应目标标注 `[ProductionAdapter("<Platform>")]`，并移除 `DevelopmentAdapterGuard`。

## 使用方法

| 类型 | 用途 |
|---|---|
| `IAccountAuthenticator` / `AuthenticatedAccount` | 将平台登录凭证提交给后端，返回稳定的 `account:<id>` `SaveScope` 与访问令牌。 |
| `AccountSessionCoordinator` | `LoginAsync`、`LogoutAsync`、`RecoverSwitch` 以及 `CaptureRequest()`（为在线请求捕获 `CloudRequestContext`）。 |
| `ActiveAccountBinding` | 在 `AccountBindingBootStep` 中恢复的持久化归属指针（仅恢复离线归属，绝不恢复令牌）。 |
| `ICloudSaveCoordinator` / `CloudSaveCoordinator` | `SyncAsync` 与 `ResolveConflictAsync(context, KeepLocal \| KeepRemote)`，返回 `CloudSyncResult`（`Synchronized`、`PendingUpload`、`Conflict`、`PendingRecovery`、`Cancelled`、`Unavailable`）。 |
| `ICloudSaveTransport` / `HttpCloudSaveTransport` | Protocol v1 的 `ReadAsync` 与 CAS `PushAsync`（`baseVersion`、`operationId`、`contentId`）。 |
| `AccountMigrationCoordinator` | `BeginAsync(source, target)` 与 `ContinueAsync(sourceProof, target, action, keepRemote)` 执行一次性游客绑定（`AccountReady`、`GuestReady`、`Conflict`、`PendingRecovery`、`Cancelled`、`Unavailable`）。 |
| `IAccountMigrationTransport` / `HttpAccountMigrationTransport` | Protocol v1 的 `Import`、`Query`、`Abort` 传输接口与 HTTP 实现。 |

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;

public sealed class CloudSyncHelper
{
    private readonly AccountSessionCoordinator _accounts;
    private readonly ICloudSaveCoordinator _cloud;

    public CloudSyncHelper(AccountSessionCoordinator accounts, ICloudSaveCoordinator cloud)
    {
        _accounts = accounts;
        _cloud = cloud;
    }

    public async UniTask<CloudSyncResult> LoginAndSyncAsync(bool preferLocalOnConflict, CancellationToken ct)
    {
        var login = await _accounts.LoginAsync(ct);
        if (!login.Succeeded)
            return new CloudSyncResult(CloudSyncStatus.Unavailable);

        var ctx = _accounts.CaptureRequest();
        var result = await _cloud.SyncAsync(ctx, ct);
        if (result.Status == CloudSyncStatus.Conflict)
        {
            var choice = preferLocalOnConflict ? CloudConflictResolution.KeepLocal : CloudConflictResolution.KeepRemote;
            return await _cloud.ResolveConflictAsync(ctx, choice, ct);
        }
        return result;
    }
}
```

## 规则

- 迁移准备写入被明确拒绝时，游客仍可写入。准备完成后，使用原游客和目标账号恢复。只有发生冲突且明确选择 `keepRemote` 后，才允许采用不同的远端内容。若导入期间目标出现本地改动或更新的云版本，保留双方存档，核对目标进度后继续原迁移，禁止重新导入。
- 保留 `account:` 与 `guest:` 前缀供 `SaveScope.OwnerId` 使用；切勿将短期平台登录码用作归属 ID。
- 每次重启后必须先以新鲜凭证调用 `LoginAsync`，再调用 `CaptureRequest()`；`ActiveAccountBinding` 仅恢复离线归属，不恢复令牌或认证态。
- 切勿将访问令牌写入存档、URL 或日志；`HttpCloudSaveTransport` 与 `HttpAccountMigrationTransport` 仅通过 HTTPS 的 `Authorization: Bearer` 头发送令牌。
- 登出始终切换到全新的空 `guest:<guid>` 作用域，防止已导入或冻结的游客余额被重新打开。
- 切勿自动合并冲突云存档。`CloudSaveCoordinator` 在 POST 前先持久化精确的 `CloudPushRequest`，重试时原样重放；`ResolveConflictAsync` 会拒绝过期的重置纪元（`epoch`）。
- 付费权益与商业镜像必须在对应 `SaveableModel<T>` 上设置 `SyncEligible => false`，将其排除在普通云进度同步之外（参见 [`HCGF.Save`](../Save/README.zh-CN.md)）。
- `AccountMigrationCoordinator` 在开始前会检查所有已注册的 `IPurchaseHistoryGuard`，并在持久化 `Applied` 或 `Aborted` 终态回执前持续冻结游客源（`blocksWrites = true`）。`Query` 返回 `NotFound` 或本地取消绝不会解除冻结。

## 测试

- [AccountSessionTests.cs](../../Tests/Editor/AccountSessionTests.cs) — 登录、切号、登出隔离、归属指针写故障恢复与过期认证拦截。
- [AccountMigrationTests.cs](../../Tests/Editor/AccountMigrationTests.cs) — 跨重启游客冻结、`Applied`/`Aborted`/`Conflict`/`NotFound` 处理与 `IPurchaseHistoryGuard` 拦截。
- [CloudSaveTests.cs](../../Tests/Editor/CloudSaveTests.cs) — 元数据确认、丢响应重放、上传期间本地改动（`PendingUpload`）与原子冲突解决。
- [ReferenceProtocolValidation.cs](../../Tests/Editor/ReferenceProtocolValidation.cs) — 针对本地参考后端的 Protocol v1 端到端验证。
