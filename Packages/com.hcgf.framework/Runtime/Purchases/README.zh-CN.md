# HCGF.Purchases

[English](README.md)

支持崩溃恢复的单归属内购处理器（`HCGF.Core.IPurchaseService`）及可选的服务端权威操作管线（`AuthoritativeOperations`）。不依赖广告、UI 或模板套件。

| | |
|---|---|
| Assembly | `HCGF.Purchases`（命名空间 `HCGF.Purchases`） |
| Depends on | `HCGF.Core`, `HCGF.Save`, `UniTask`, `VContainer` |
| Installed by | `PurchaseInstaller`（Create Game 模块 ID `iap`，依赖 `account`），可选 `AuthoritativeOperationsInstaller` |

## 适用场景

任何销售消耗品或永久权益的游戏都应安装 `HCGF.Purchases`。纯广告游戏无需安装此模块。

渠道就绪、目录查询和空间预算回调应只读。服务在同步检查期间拒绝嵌套新购，写入新意图前会复查会话和存档 epoch。进度重置后请重新确认商品。若服务已接管交易，`RecoverAsync` 仍可等待同一归属的交易，停售也不阻止恢复。

历史商品查询返回后和履约前均复查原会话。即使待处理列表重复返回本地账本中的交易，每轮恢复也只尝试确认该交易一次。确认丢失可在下一轮重试。

## 配置与安装

1. 先安装 Session、Save 与 [`AccountSessionInstaller`](../Cloud/README.zh-CN.md)。
2. 在 `ConfigureGame` 中注册游戏自己的 `IPurchaseFulfillmentPlanner`。
3. 安装 `new PurchaseInstaller(catalog, channel, verifier, authority).Install(builder)` — 将 `PurchaseService` 注册为 `IPurchaseService` 与 `IPurchaseReadiness`，并注册 `ShutdownStep`（顺序 `1000`）。当商品使用 `PurchaseFulfillmentMode.Authoritative` 时传入 `authority`（`IPurchaseAuthority`）。
4. 如需服务端权威扣费或权益刷新，额外安装 `new AuthoritativeOperationsInstaller(transport).Install(builder)`（`ShutdownStep` 顺序 `1010`）。

### 开发模拟与生产适配器

- **开发模拟**：在 Create Game 勾选 `iap` 会生成 `DevelopmentStoreInstaller`（受 `#if UNITY_EDITOR || DEVELOPMENT_BUILD` 保护）。它在本地实现 `IPurchaseCatalog`、`IPurchaseChannel`、`IPurchaseVerifier` 与 `IPurchaseFulfillmentPlanner`（`StoreId = "simulation"`、`Environment = "development"`），将 `test_credit` 写入 `TestCreditModel`（`SyncEligible => false`）；若同时勾选 `entitlements`，也支持 `remove_ads`。
- **生产环境**：发布前必须将 `DevelopmentStoreInstaller` 替换为真实商店渠道（StoreKit、Google Play、米大师、抖音支付）、后端票据校验（`IPurchaseVerifier`）及跨设备权威发奖（`IPurchaseAuthority`），并在全部替换完成后移除 `DevelopmentAdapterGuard`。

## 使用方法

| 类型 | 用途 |
|---|---|
| `PurchaseService` | 实现 `HCGF.Core.IPurchaseService`（`PurchaseAsync`、`RecoverAsync`、`AcceptNewPurchases`）与 `IPurchaseReadiness`（`NewPurchaseReadiness`、`RecoveryReadiness`）。 |
| `OperationResult` / `OperationStatus` | 定义在 `HCGF.Core`：`Completed`、`Rejected`、`PendingRecovery`、`Unavailable`、`Cancelled`，附带 `Reason` 与 `Receipt`。 |
| `IPurchaseCatalog` / `IPurchaseStorageBudget` | 映射商品到 `PurchaseProduct`（`FindCurrent`、`FindHistorical`）。可选的 `IPurchaseStorageBudget` 可覆盖默认 64 KiB 的单笔待处理快照预留额。 |
| `ISaveCapacity` | 可选。默认预算用 `RemainingBytes` 预判新购。缺少探针或采用自定义商品预算时，按实际提交判定。购买意图和预留空间一同提交成功才允许派发。恢复不受该预判限制。 |
| `IPurchaseChannel` / `IPurchaseVerifier` | 商店下单、单笔/待处理查询、订单确认（`ConfirmAsync`）及可信校验（`VerifyAsync` 返回 `VerifiedPurchase`）。 |
| `IPurchaseFulfillmentPlanner` | 同步的离线 `SaveBatch` 草稿编辑：`PrepareLocal` 处理本地发奖，`PrepareAuthoritativeMirror` 应用服务端权威镜像。 |
| `IPurchaseAuthority` / `PurchaseAuthorityReceipt` | 服务端原子绑定归属、去重并发奖，返回带版本号的完整镜像（`revision`、`snapshot`）。 |
| `IPurchaseHistoryGuard` | 定义在 `HCGF.Core`：在历史商业数据未对账前拦截下单与重放（例如 `MonetizationModel` 中的旧版 `processedTransactionIds`）。 |
| `AuthoritativeOperations` | 基于 `IAuthoritativeTransport` 的 `ExecuteAsync`、`RecoverAsync`、`RefreshAsync` 与 `GetResult(operationId)`，与内购共享同一权威版本水位。 |

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;

public sealed class ShopPurchaseHelper
{
    private readonly IPurchaseService _purchases;
    private readonly IPurchaseReadiness _readiness;

    public ShopPurchaseHelper(IPurchaseService purchases, IPurchaseReadiness readiness)
    {
        _purchases = purchases;
        _readiness = readiness;
    }

    public async UniTask<OperationResult> BuyOrRecoverAsync(string productId, CancellationToken ct)
    {
        if (!_readiness.NewPurchaseReadiness.IsReady)
            return await _purchases.RecoverAsync(ct);

        var result = await _purchases.PurchaseAsync(productId, ct);
        if (result.Status == OperationStatus.PendingRecovery)
            return await _purchases.RecoverAsync(ct);

        return result;
    }
}
```

## 规则

- 按原账号、商店和环境恢复订单。未核验的待处理项不能替换已保存的凭证。发奖通知触发切号时，切回原账号并调用 `RecoverAsync` 完成确认。
- 必须先持久化 `Dispatching` 意图与存储预留，再调用 `IPurchaseChannel.DispatchAsync`；快照剩余容量不足时会在调用商店前返回 `Unavailable`（`purchase_capacity`）。
- 必须在同一 `SaveBatch` 中提交奖励、权益与交易账本（`hcgf.purchase.transaction`），之后才能调用 `IPurchaseChannel.ConfirmAsync`。在 `PrepareLocal` 与 `PrepareAuthoritativeMirror` 中只能修改 `SaveBatch` 草稿，严禁执行 I/O、派发事件或确认商店订单。
- 将 `OperationStatus.PendingRecovery` 视为未决状态，必须在原已认证归属下调用 `RecoverAsync` 恢复，切勿重复调用 `PurchaseAsync`。取消 UI 的 `CancellationToken` 只会返回 `PendingRecovery`（`ui_wait_cancelled`），不会中止后台已接管的发奖流程。
- 即使停售（`AcceptNewPurchases = false`），也必须保持 `IPurchaseCatalog.FindHistorical` 对所有历史版本有效并保持 `RecoverAsync` 可用。切勿按时间淘汰交易账本或归属预留，进度重置也不会清除它们。
- 切勿删除或绕过 `IPurchaseHistoryGuard`（如 `MonetizationModel` 的旧交易 ID）；先完成已认证历史对账，再在同一 `SaveBatch` 中退役旧标记。
- 使用 `AuthoritativeOperations` 时，遇到不确定结果应保留 `OperationResult.Receipt`，通过 `RecoverAsync` 重放并用 `GetResult(id)` 读取结果；使用 `RefreshAsync` 应用包含撤销在内的完整版本化镜像，绝不重复应用同一回执增量。

## 测试

- [PurchaseReliabilityTests.cs](../../Tests/Editor/PurchaseReliabilityTests.cs) — 意图先于下单、发奖先于确认、写入故障、切号隔离、UI 取消、本地归属预留、跨重置 100+ 笔去重以及 `AuthoritativeOperations` 恢复。
- [ReferencePurchaseProtocolValidation.cs](../../Tests/Editor/ReferencePurchaseProtocolValidation.cs) — 针对参考后端的内购与权威操作协议端到端校验。

公开 API 遵循 [1.x 冻结契约](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ARCHITECTURE.zh-CN.md)。
