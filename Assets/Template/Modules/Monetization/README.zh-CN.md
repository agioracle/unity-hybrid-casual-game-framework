# 变现套件（HCGF.Template.Monetization 与 HCGF.Template.Entitlements）

[English](README.md)

无策略绑定的广告/内购统一门面、激励广告去重、插屏频控与持久化永久权益。拆分为两个程序集，便于游戏在不引入广告或配置模块的情况下单独安装永久权益（`Entitlements/`）。

| | |
|---|---|
| Assemblies | `HCGF.Template.Monetization` 与 `HCGF.Template.Entitlements`（命名空间均为 `HCGF.Template.Monetization`） |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md)、[HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)、[HCGF.Config](../../../../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md)（仅门面）、[HCGF.Platform](../../../../Packages/com.hcgf.framework/Runtime/Platform/README.zh-CN.md)（仅门面）、UniTask、VContainer、R3.Unity |
| Installed by | **HCGF → Create Game** 中的 `MonetizationInstaller`（模块 ID `ads`）和/或 `EntitlementInstaller`（模块 ID `entitlements`） |

## 适用场景

- 需要激励广告、插屏和横幅时勾选 `ads`（`MonetizationInstaller`）；它会自动安装 `MonetizationStateInstaller`，不依赖内购后端或登录。
- 需要免广告等永久权益写入能力（`IEntitlementWriter`）且不需要广告时勾选 `entitlements`（`EntitlementInstaller`）；如需售卖永久商品，需同时勾选 `iap`（[HCGF.Purchases](../../../../Packages/com.hcgf.framework/Runtime/Purchases/README.zh-CN.md)，依赖 `account`）。
- 仅售卖消耗品时可只选 `iap` 而不安装本目录中的程序集；未安装 `IPurchaseService` 时，`MonetizationService` 的内购方法会返回 `OperationStatus.Unavailable`（`"purchases_not_installed"`）。

## 安装与配置

在 `ConfigureGame` 中按需注册 `MonetizationInstaller` 和/或 `EntitlementInstaller`：

```csharp
new MonetizationInstaller(new MonetizationSettings
{
    noAdsEntitlementId = "remove_ads",
    interstitialRemoteConfigKey = "ads.interstitial_enabled",
    interstitialMinIntervalSeconds = 45f,
    resetInterstitialCooldownOnRewarded = true,
    interstitialGate = placement => true,
}).Install(builder);

// 仅当游戏需要发放永久权益（例如免广告）时添加：
new EntitlementInstaller(new EntitlementSettings { noAdsEntitlementId = "remove_ads" }).Install(builder);
```

两个安装器共享 `MonetizationStateInstaller`，以存档键 `tpl.monetization`（schema `6`，`SyncEligible = false`）注册 `MonetizationModel`，并暴露 `IAdRewardHistory`、`IAdSuppressionPolicy` 和 `IPurchaseHistoryGuard`。`MonetizationInstaller` 还会注册顺序为 `1020` 的 `ShutdownStep`（`"hcgf.monetization"`）以在关停时排空未落盘的激励奖励。可通过 `PlatformInstaller(settings, installAds: false)` 省略广告，并通过 `AdsInstaller` 显式安装。

## 用法

| 类型 | 用途 |
|---|---|
| `IMonetizationService` | 提供 `IsRewardedReady`、`ShowRewardedAsync`、`TryShowInterstitialAsync`、`ResetInterstitialCooldown`、`TryShowBanner`、`PurchaseProductAsync`、`PurchaseNoAdsAsync`、`RecoverPendingPurchasesAsync`。 |
| `MonetizationModel` | 持久化状态（`tpl.monetization`）：`HasNoAds`、`RewardedAdsWatched`、`TotalPurchases`、`HasEntitlement`、`ObserveEntitlement`、`HasRewardedOperation`、`PrepareReplaceEntitlements`。 |
| `IAdRewardHistory` | 激励广告去重账本（`RewardedAdsWatched`、`HasRewardedOperation`、`PrepareRewarded`）。 |
| `IAdSuppressionPolicy` | 暴露 `ReadOnlyReactiveProperty<bool> HasNoAds`；拥有免广告时自动隐藏横幅。 |
| `IEntitlementWriter` | 仅由 `EntitlementInstaller` 注册：`PrepareEntitlement(batch, id)` 和 `PreparePurchaseCounter(batch)`。 |
| `RewardedAdCompletedEvent` | 激励广告批次提交后通过 `IEventBus` 发布（含 `Placement`）。 |
| `EntitlementGrantedEvent` | 携带 `EntitlementId` 的事件结构，供游戏层权益通知使用。 |

使用稳定的业务操作 ID 和同步的分离批次回调来结算激励广告：

```csharp
var token = OpenToken;
var result = await _monetization.ShowRewardedAsync(
    placement: "result_double",
    operationId: $"result_double/{seriesGuid}/{runIndex}",
    prepareReward: batch =>
    {
        _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, rewardAmount) }, "rewarded_ad");
        return true;
    },
    ct: token);
if (token.IsCancellationRequested) return;
```

## 规则

读取领取记录或播放前先核对已加载存档与当前账号的归属。激励结算优先使用选定存档实例的 `IDeferredLocalCommit`，旧实现仍可通过 `BeginBatch` 和 `Commit` 执行同一奖励计划。需要关停期间结算的适配器应实现延迟提交。明确写入失败后沿原操作 ID 重试结算。结果不确定时先恢复原提交。成功回调尚未落盘就终止进程时，本地没有可证明的奖励，须按渠道凭证对账。

恢复已观测奖励时，可将当前服务转为 `IObservedRewardRecovery` 并调用 `RetryObservedReward(operationId)`。它只重试当前归属的原计划或确认已提交的回执，不会展示广告。缺少匹配证据时保持 `PendingRecovery`。游戏若在派发前写入了预约，只在明确未派发或确定未获奖励时释放。提供者返回 `Failed` 时，`ShowRewardedAsync` 仍返回 `Rejected`，原因改为 `ad_failed`，不能用它证明可重播。

- 每次业务领取必须传入稳定唯一的 `operationId`（最多 256 字符）。以 `/<正十进制整数>`（无前导零，如 `revive/<guid>/71`）结尾的 ID 会按前缀压缩进 64 位 `RewardBlock` 位图；务必用 `HasRewardedOperation` 查询是否已发放。
- `prepareReward` 必须保持纯同步：只编辑传入的 `SaveBatch` 草稿，禁止执行 I/O、修改实时状态或启动异步任务。
- 在 `await ShowRewardedAsync` 前捕获 `OpenToken`，触碰界面前再次检查；即使窗口关闭，已观测到的广告奖励仍会在服务内继续结算，并在 `PendingRecovery` 时以最长 30 秒的指数退避重试。
- `MonetizationInstaller` 与 `EntitlementInstaller` 配置的 `noAdsEntitlementId` 必须一致，否则容器构建会抛出异常。
- `IRemoteConfigService`（`ads.interstitial_enabled`，默认 `true`）只能收紧插屏策略，永远不能绕过 `HasNoAds`、`interstitialGate` 或冷却时间。
- 插屏派发前取消时不展示。派发后取消只结束调用方等待，服务仍会在正常关闭时记录冷却。停售开关在新购派发前再次检查，恢复入口保持可用。
- 只有经过校验的权威规划器才能调用 `PrepareReplaceEntitlements(batch, ids)`（并在同一批次提交权威修订号）。由于 `SyncEligible` 为 `false`，普通云存档不会恢复已被撤销的权益。
- 保留 `IPurchaseHistoryGuard`（当遗留 `processedTransactionIds` 非空时 `HistoryReadiness` 返回 `RecoveryRequired`），直到完成鉴权对账。

关后插屏只调用一次 `IMonetizationService.TryShowInterstitialAsync`。套件通过 `IAdsService.ShowInterstitialAsync` 使用平台就绪检查，避免叠加两种冷却。`Dismissed` 也可表示跳过，不能据此再次派发。示例的教程范围属于游戏规则。

套件在调用游戏策略前占用展示位。重入或与激励展示冲突时，插屏返回 `Failed`。策略放行后再检查停机、免广告和远程开关。默认情况下，已观看激励但写入失败也会启动冷却，提交成功时重新计时。

可按需把当前服务转为 `IInterstitialReadiness`，检查展示位、免广告、远程开关、套件冷却及平台就绪。查询不会执行游戏闸门或展示广告。时钟回拨时仍按原规则校正冷却起点。无探针返回 `readiness_unknown`。

如需防止同步回调改变资格，设置 `MonetizationSettings.captureAdGuard`。按广告位捕获本次身份、存档 epoch 和结果，返回同步复查函数，无关广告位返回 null。复查只读且不再探测就绪。默认平台在调用提供者前复查，旧门面只能在交给它之前复查。停用不会撤回已观察到的激励。

套件在结算前一笔已观察奖励之前捕获新请求的资格，避免结算通知把新请求转到另一局。已入账的操作 ID 可直接返回完成，不会再展示广告。就绪查询期间不接受嵌套展示。若权益来源确认已去广告，`PurchaseNoAdsAsync` 拒绝重复新购（`already_owned`），仍可调用 `RecoverPendingPurchasesAsync` 恢复原交易。

若准备奖励的回调抛出 `OverflowException`（例如播放期间钱包已满），套件丢弃本次草稿，返回带操作 ID 的 `PendingRecovery`，在内存中重试原计划，不再播放广告。回调仅编辑草稿，显式返回 false 仍表示拒绝计划。未入账的内存观察记录无法单独抵御进程丢失。

## 测试

EditMode 测试位于 `Assets/Template/Tests/Editor/MonetizationReliabilityTests.cs`（奖励提交失败、关停排空、归属切换、界面取消、稀疏 `RewardBlock` 位图、权益撤销、遗留交易守卫与远程开关限制）、`Assets/Template/Tests/Editor/TemplateEditModeTests.cs` 和 `Samples/Assets/Game/Tests/Editor/ResultRewardTests.cs`。
