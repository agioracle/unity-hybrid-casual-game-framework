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

商业权益使用 schema 6，`SyncEligible = false`。升级保留 schema 4 数据和历史交易 ID，但普通云存档不能复活已撤销权益；改变数据策略必须显式升级 schema。未核对的旧购买历史通过 `IPurchaseHistoryGuard` 阻止新购、重放和匿名绑定；权威核对完成前保留拥有这些历史数据的模块。

## 广告补发与存储

广告回调成功后，如果本地明确未写入，服务返回 `PendingRecovery` 和原因 `reward_not_persisted`。在当前玩家会话内，服务按退避间隔重试原奖励计划，间隔最长 30 秒，关窗不影响补发。写入结果不明时，先由存档服务重试原始字节。下一次激励请求会先结算上一次已观看的广告。原计划尚不能执行时，不会再次播放。奖励计划只能对独立草稿做确定性修改，奖励金额应在调用 SDK 前确定。打开窗口或收到 `RewardedAdCompletedEvent` 时重新读取领取状态。待恢复回执可能是业务 ID，只有明确拿到本地提交 ID 才应等待 `LocalSaveRecoveredEvent`。

schema 6 完整保留旧 ID。新 ID 若以 `/正十进制整数` 结尾，按前缀和序号存入每组 64 位的位图。每条序列应有独立且稳定的前缀，如 `revive/<series-guid>/71`。跳过的序号仍可领取。带前导零的编号和其他自定义 ID 按原文保存。请用 `HasRewardedOperation` 查询，直接读取旧列表无法覆盖新记录。不同前缀和自定义 ID 持续增长时仍需监控容量，不能删除付费交易凭据腾出空间。

正常退出时，内置 Save 服务只允许提前登记的本地操作继续结算。奖励结算失败时依赖仍保留，存储恢复后重试 `ShutdownAsync`。进程被强制终止且本地没有证据时，仍需渠道提供可查询的奖励凭证。
