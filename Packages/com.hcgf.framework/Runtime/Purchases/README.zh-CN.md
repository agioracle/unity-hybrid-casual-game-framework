# HCGF.Purchases

[English](README.md)

游戏通过 `HCGF.Core.IPurchaseService` 处理购买。处理器不依赖广告、界面或模板套件。纯广告游戏无需安装购买处理器。生产商店验证与订阅续期需要单独接入。

Create Game 选择内购会自动添加账号。生成的模拟商店可在编辑器和开发构建中运行。每笔通过验证的 `test_credit` 订单增加一个点数，点数和订单记录在同一个 `SaveBatch` 中提交。`simulation.test_credit` 模型不参与普通云同步。测试 `remove_ads` 还需勾选 Permanent entitlements。停售后仍需验证恢复，发布前替换开发适配器。

## 准备购买

1. 安装 Session 和 Save。注册游戏的 `IPurchaseFulfillmentPlanner`。安装 `PurchaseInstaller(catalog, channel, verifier, authority)`。
2. 核对已认证主体、可恢复的渠道归属关系，以及商品与 SKU 的历史映射。派发前检查履约规划器和持久快照存储。
3. 调用渠道前保存购买尝试及 `Dispatching` 状态。`QueryAttemptAsync` 必须查询原购买尝试，不得发起新购买。未查到记录仍可能出现延迟扣款。参考渠道通过原子写入拒绝标记来阻止后续扣款。

## 验单与履约

依据可信凭据核对原游戏、平台、商店、环境、主体、购买尝试、商品和版本。仅凭商品 ID、当前登录状态或旧 `IIapService` 回调无法证明归属。

- 本地履约先持久保存不可变的交易归属关系。在同一个 `SaveBatch` 中提交奖励、逻辑权益与交易账本。提交成功后才能向渠道确认。本地预留记录只能保证单台设备内的唯一性。
- 跨设备权威模式须提供 `IPurchaseAuthority`。服务器在同一事务内绑定主体、去重并发货。客户端应用完整且带版本的镜像。禁止再次在本地累加奖励，或用旧回执覆盖新版本。

写入、验单或确认结果不确定时返回 `PendingRecovery`。关窗只结束等待，服务保留已受理的购买。某笔订单尚未解决时，恢复流程仍可处理其他已验证的独立订单。账本写入失败、主体变化或映射不一致时停止本轮恢复。即使已部分发货，也要检查未决回执。

## 派发前预留存储空间

默认目录在签名快照中为每次未决购买预留 64 KiB。目录可实现 `IPurchaseStorageBudget`，为每个商品提供大于零的字节上限。测量编码后的最大增量，计入嵌套 JSON 转义、回执、权威快照、两条账本记录、确认与模型变化。为渠道变化预留余量。估算精度取决于适配器的限制。该检查只覆盖单条记录，不代表总配额或设备可用空间。

购买意图与预留量一起提交。容量不足时，派发前返回 `Unavailable`，原因为 `purchase_capacity`。重启后其他写入仍须保留剩余预留量。履约时一次性用已验证的尝试索引、交易凭据与发货状态替换预留记录。`RecoverAsync` 只能为原主体重试本协调器结果未知的购买写入。

## 核对权威操作

`AuthoritativeOperationsInstaller` 使用 `IAuthoritativeTransport` 和履约规划器安装 `AuthoritativeOperations`。消耗品扣费、业务效果和结果必须由服务器在同一事务中提交。参考后端和客户端已实现该协议，真实渠道仍需验收。

1. `ExecuteAsync` 在派发前保存不可变的操作 ID 与请求体。结果未知时保留 `OperationResult.Receipt` 中的 ID。
2. 调用 `AuthoritativeOperations.RecoverAsync` 重放操作意图，再读取 `GetResult(id)`。恢复成功只表示队列已处理完毕，业务结果仍可能是拒绝。
3. `RefreshAsync` 应用更新的完整镜像，包括已撤销的权益。购买与其他业务操作共享同一版本水位。使用套件时在同一批次调用 `MonetizationModel.PrepareReplaceEntitlements` 替换全部权益。不得重复应用同一回执的增量。

## 停售时保留凭据

`IPurchaseReadiness` 分别报告新购和恢复的状态及原因。将 `AcceptNewPurchases` 设为 false 可停止新购。停售后保留历史目录与恢复能力。重置进度时保留账本与主体预留记录。不得按时间淘汰记录，也不得在交易未决时移除模块。容量耗尽会阻止后续提交。

两条路径在访问渠道前都会检查全部已注册的 `IPurchaseHistoryGuard`。权益套件提供历史 ID 检查。旧 ID 不能证明原主体，也不能重建已淘汰记录。

先确定后端与商店，再映射历史订单。为老玩家开放新购前，须完成经过认证的历史核对。在同一批次中先重建账本和镜像，再移除旧标记。不得清除标记来绕过检查。

公共 API 遵循[已冻结的 1.x 契约](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ARCHITECTURE.zh-CN.md)。
