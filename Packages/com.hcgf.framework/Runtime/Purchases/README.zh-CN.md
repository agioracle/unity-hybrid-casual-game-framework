# HCGF.Purchases

[English](README.md)

购买处理模块独立于广告、UI 和模板 kit。游戏使用 `HCGF.Core.IPurchaseService`。先安装 Session、Save，再显式安装 `PurchaseInstaller(catalog, channel, verifier, authority)`，并注册游戏的 `IPurchaseFulfillmentPlanner`。IAA 默认不安装或初始化支付。

调用商店前必须具备：已认证且就绪的主体、可恢复的渠道订单归属、历史商品/SKU 映射、发货计划器和可靠快照存储。先持久化 attempt 与 Dispatching，再调用渠道。`QueryAttemptAsync` 只查询原意图，不发起新购；查无订单不证明迟到扣款不会发生。参考渠道对此原子写入拒绝墓碑。

验单必须从可信证据确定原 game/platform/store/environment/owner/attempt/product/version，不能只相信商品 ID 或当前登录账号。本地发货先持久化不可转让的交易归属预留，再把奖励、逻辑权益映射和订单账本放入同一 SaveBatch；提交确认后才能完单。写入、核验或确认不明都返回 PendingRecovery。关闭 `AcceptNewPurchases` 后仍可恢复历史订单。UI 取消只取消等待，不撤销已受理购买。

权威模式必须提供 `IPurchaseAuthority`，在服务端同一事务中完成归属、去重和发货。客户端只应用完整、带版本的镜像，不叠加本地奖励；旧回执不能覆盖较新镜像。要求严格一致的消耗品消费也必须将扣款与业务结果放在服务端同一事务。参考后端和通用客户端 AuthoritativeOperations 已实现此事务协议；真实渠道验收仍待完成。

账本与归属预留跨进度重置保留，不做 FIFO 淘汰；容量不足时拒绝继续提交。停售仍需保留历史目录和恢复路径，不能在存在未决订单时直接移除模块。本地归属预留只能保证本设备唯一性，跨设备唯一性依赖服务端。

尚未提供或宣称验收生产商店适配器、订阅续期。参考商店仅存在于 Editor 测试程序集。不得将旧 `IIapService` 成功回调包装成可信验单。旧交易 ID 无法证明原归属，也无法恢复旧版本已淘汰的 ID；开放历史用户购买前必须与选定后端对账。公共接口遵循契约 1.x 的[兼容政策](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ARCHITECTURE.zh-CN.md)。


## 权威业务与就绪状态

`AuthoritativeOperationsInstaller` 使用 `IAuthoritativeTransport` 和现有发货规划器安装 `AuthoritativeOperations`。`ExecuteAsync` 在请求前持久化不可变操作 ID/载荷；`RecoverAsync` 重放原请求，`GetResult` 读取持久结果。后端必须将扣款、业务效果和结果放在同一事务。`RefreshAsync` 应用包含撤销结果的完整新版权威镜像。购买与业务操作共享权威版本水位；规划器在同批次完整替换权益投影（可选 kit 的 `MonetizationModel.PrepareReplaceEntitlements`），不得重复累加回执奖励。

`IPurchaseReadiness` 分别返回新购与恢复的状态/原因；停售不关闭恢复。所有已安装的 `IPurchaseHistoryGuard` 都在渠道调用前检查。权益 kit 对旧交易 ID 提供防呆闸门。旧 ID 不能证明原归属，也不能补回已被 FIFO 淘汰的历史；项目须经认证后端核对并重建支持的账本/镜像，再于同批次退役旧标记，不能清空标记绕过检查。渠道尚未选定时，无法提供真实历史凭据映射。

## 发起购买前的容量检查

默认在签名快照中为每笔待处理订单预留 64 KiB。商品目录可实现可选接口 `IPurchaseStorageBudget`，按商品返回正数的字节预算。应测量编码后的最大增量，包括嵌套 JSON 转义、回执、权威快照、两项账本记录、确认及模型变更，并为渠道变化留出余量。预算依赖适配器对最大回执的约束。此检查只覆盖单条记录，不能保证设备剩余空间或宿主总配额充足。

发单意图和预留空间一起持久化。容量不足时，在调用渠道前返回 `Unavailable` 和原因 `purchase_capacity`。重启后，其他提交仍需保留未使用的预算。履约时，在同一提交内写入已验证的意图索引、完整交易凭据和奖励状态，并释放预留。旧记录保持原样。写入结果不明时，`RecoverAsync` 可为原玩家重试该笔购买的原始候选快照，不会代替其他模块重试。停止销售后仍应保留恢复能力。

服务端权威操作的意图写入不确定时，保存 `OperationResult.Receipt` 中的业务操作 ID。调用同一实例的 `AuthoritativeOperations.RecoverAsync`，再通过 `GetResult(id)` 核对业务结果。恢复成功表示队列处理完毕，业务结果仍可能是拒绝。

单笔订单待核验时，恢复流程继续处理可独立核验的其他订单。账本写入失败、玩家变化或交易映射冲突会中止本轮恢复。即使部分商品已发放，也要检查返回的待恢复回执。
