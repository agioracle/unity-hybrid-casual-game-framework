# HCGF.Template.Monetization

[English](README.md)

此 kit 不依赖 Economy 或其他功能 kit。可选门面组合广告、持久权益状态及 Core 中的 `IPurchaseService`。未安装支付时返回 `Unavailable`，不再发放 Mock 内购。

- `EntitlementInstaller` 安装独立子程序集 `HCGF.Template.Entitlements`，无需 Ads、Config 或 Purchases。保留命名空间与 `tpl.monetization` SaveKey；schema 4 保留历史权益、计数和交易 ID。
- `MonetizationInstaller` 安装上述状态与门面。`PlatformInstaller(settings, installAds: false)` 不安装广告；需要时由 `AdsInstaller` 安装广告门面及独立启动步骤。宿主启动不再初始化 IAP。
- `ShowRewardedAsync(placement, operationId, prepareReward, ct)` 要求稳定 operationId 和同步 `Func<SaveBatch, bool>`。仅修改离线草稿，不执行 I/O、真实发奖、事件或异步任务。奖励、计数和去重 ID 同批提交。已观察广告的重试保留原计划；不明提交先由 Save 恢复。完成 ID 跨重置保留。
- 无渠道可重查凭据的广告，在提交前仅保证会话范围，不承诺该窗口崩溃后的补领奖。主体/会话/epoch 改变时拒绝迟到奖励；UI 取消后迟到的成功广告仍可提交，因此更新 UI 前必须检查事先捕获的 OpenToken。
- `PurchaseProductAsync`、`PurchaseNoAdsAsync`、`RecoverPendingPurchasesAsync` 返回 `OperationResult`，委托独立安装的核验处理器。目录/计划器在购买同批次内完成自定义 SKU 到逻辑权益的映射。冻结前已移除直接传字符串恢复权益和任意发奖回调。
- UI 与玩法策略订阅 `HasNoAds` / `ObserveEntitlement`，恢复状态无需依赖购买事件。Banner 同样订阅该状态；插屏门禁和冷却保留配置。

IAA 不需要 Purchases 程序集或在线后端。IAP-only 可仅安装权益状态与购买处理器，不安装完整门面或广告 SDK。物理裁剪组合与退款权威核对仍在发布验收计划中。禁止为节省空间删除历史凭据。


`PrepareReplaceEntitlements(batch, ids)` 完整替换已核验的权威权益投影，缺席 ID 即撤销。只在同时提交匹配权威版本的规划器中使用；离线读取保留最近一次提交的投影，直到收到更新的权威结果。历史交易 ID 独立保留，通过 `IPurchaseHistoryGuard` 阻止未核对的购买处理，不能冒充新账本的已核验回执。

广告领奖 ID 由功能的持久业务身份决定，不能在每次开窗或点击时重新生成。示例 `IResultRewardService` 将结算领取、金币与任务进度合并；Presenter 等待 `OperationResult` 并处理 `PendingRecovery`，通知与动画不负责发奖。没有可查询奖励凭据的 SDK，不能保证本地候选落盘前进程死亡后的补领。

商业权益使用 schema 5，`SyncEligible = false`。升级保留 schema 4 数据和历史交易 ID，但普通云存档不能复活已撤销权益；改变数据策略必须显式升级 schema。未核对的旧购买历史通过 `IPurchaseHistoryGuard` 阻止新购、重放和匿名绑定；权威核对完成前保留拥有这些历史数据的模块。
