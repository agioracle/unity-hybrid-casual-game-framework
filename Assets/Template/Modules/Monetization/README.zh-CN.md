# HCGF.Template.Monetization

[English](README.md)

可选的统一接口整合广告、已保存的权益和 Core 中的 `IPurchaseService`，不依赖其他套件。未安装购买处理器时，购买请求返回 `Unavailable`，不会模拟发货。

广告通过 `IAdRewardHistory` 防止重复发奖，通过 `IAdSuppressionPolicy` 保留去广告限制。`MonetizationStateInstaller` 只安装共享状态和历史保护。选择永久权益才注册 `IEntitlementWriter`。三者沿用 `tpl.monetization` 第 6 版，禁止普通进度同步覆盖。

## 选择服务

- `EntitlementInstaller` 单独安装 `HCGF.Template.Entitlements`，无需 Ads、Config 或 Purchases。保留原命名空间和存档键 `tpl.monetization`。
- `MonetizationInstaller` 在权益状态的基础上增加统一接口。`PlatformInstaller(settings, installAds: false)` 跳过广告。`AdsInstaller` 注册广告服务及其启动步骤。宿主启动时不初始化内购。
- 插屏广告默认使用本地策略。可选的 `IRemoteConfigService` 通过 `ads.interstitial_enabled` 禁用插屏，缺少该键时默认允许。远程开关无法绕过去广告权益、本地展示条件或冷却时间。程序集仍引用 `HCGF.Config` 中的接口。
- 纯广告无需购买处理器或在线后端。新建游戏选择内购会自动加入账号，无需广告或永久权益即可模拟购买 `test_credit`。增加 Permanent entitlements 后支持 `remove_ads`。游戏需要展示广告时再选 Advertising。

## 结算激励广告

1. 调用 `ShowRewardedAsync(placement, operationId, prepareReward, ct)`。调用 SDK 前确定奖励数量。每次业务领取使用一个持久 ID，重开窗口仍沿用原 ID。
2. 提供结果可复现的同步 `Func<SaveBatch, bool>`。只修改独立草稿。禁止读写外部数据、直接改余额、发布事件或启动异步任务。
3. 一次性提交奖励、计数和操作 ID。示例中的 `IResultRewardService` 同时处理结算领取记录、金币和任务进度。通知和动画只展示结果。
4. 等待 `OperationResult`。请求前保存 `OpenToken`，更新界面前再次检查。关窗后到达的成功回调仍可完成结算。主体、会话或重置代次变化后，迟到的奖励失效。

### 恢复未完成的奖励

提供方返回成功后，若本地明确写入失败，服务返回 `PendingRecovery`，原因为 `reward_not_persisted`。即使窗口已关闭，服务仍会在当前会话重试原方案，间隔逐步增加到 30 秒。写入结果不确定时，Save 先重试原候选数据。

下一次请求必须先结算之前收到的广告结果。缺少原方案时不能展示新广告。打开窗口或收到 `RewardedAdCompletedEvent` 时重新读取领取状态。待处理回执可能是操作 ID。只有拿到本地提交 ID 时才能等待 `LocalSaveRecoveredEvent`。

进程终止时，如果既无本地候选数据也无提供方可重放的回执，就无法保证恢复。正常关闭期间，Save 只接受事先记录的本地结算。清理失败时保留依赖。恢复存储访问后重试 `ShutdownAsync`。

### 保存操作 ID

版本 6 在重置后保留历史 ID。新 ID 若以 `/<positive decimal integer>` 结尾，系统按前缀分组，存入 64 位数据块。每个序列使用唯一且不变的前缀，例如 `revive/<series-guid>/71`。跳过的编号仍可领取。带前导零的编号和不透明 ID 保留原文。使用 `HasRewardedOperation` 判断是否已领取，不能只查旧列表。前缀或不透明 ID 持续增长时要监控容量。

## 购买与权益撤销

`PurchaseProductAsync`、`PurchaseNoAdsAsync` 和 `RecoverPendingPurchasesAsync` 调用验单处理器并返回 `OperationResult`。商品目录和履约规划器在购买批次中将商店 SKU 映射到权益。当前接口不接受任意发奖回调，也不直接从字符串列表恢复权益。

界面和横幅广告根据 `HasNoAds` 或 `ObserveEntitlement` 判断权益。恢复状态无需购买事件。插屏广告的展示条件与冷却时间单独配置。

只有权威履约规划器可以用完整的已验证集合调用 `PrepareReplaceEntitlements(batch, ids)`。对应版本必须在同一批次提交。新集合中缺失的 ID 将失去权益。离线时沿用最近提交的集合，直到收到更新结果。发布前验证退款核对流程。

版本 6 使用 `SyncEligible = false`，保留版本 4 的权益、计数和交易 ID。普通云存档不能恢复已撤销的权益。策略变更需显式升级数据版本。通过身份验证并完成历史交易核对前，`IPurchaseHistoryGuard` 阻止新购、重放和游客绑定。保留原模块与历史凭据，不能仅凭旧 ID 认定新账本中的回执有效。
