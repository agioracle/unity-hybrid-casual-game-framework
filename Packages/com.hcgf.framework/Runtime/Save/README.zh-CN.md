# HCGF.Save

[English](README.md)

`SaveInstaller` 安装按玩家作用域隔离的 A/B 快照服务。先注册 `IPlayerSession`，在存档启动步骤前恢复身份；小游戏还必须提供确认宿主持久化完成、记录相互独立的 `ISaveSnapshotStore`。Native/Editor 默认使用 `Application.persistentDataPath/hcgf-snapshots` 下的独立文件。测试必须同时替换 KV 和快照存储。

使用 `RegisterSaveable<T>()` 注册 `SaveableModel<TData>`，声明稳定 `ModuleId`、唯一 `SaveKey`、`SchemaVersion` 和重置策略，默认 Preserve。普通修改调用 `Mutate`，它会校验草稿、递增版本并刷新投影。仅保留 `MarkDirty()` 兼容旧代码。持久化成功只确认捕获的版本。快照捕获时，兼容投影钩子 `OnBeforeSave` 操作脱离实时模型的 DTO，禁止事件、网络或服务变更；新的事务模型应以 DTO 为权威。全部事务数据安装后，`OnLoaded` 才刷新投影。

当前会话已加载时，重复 `LoadAll()` 不重载、不丢 dirty 数据。未加载、关闭后、旧会话或持久化结果未确定时拒绝写入。晚注册只安装新增模型；缺席模块的数据仍保留在快照中。不支持的 schema 或损坏存档进入恢复，不能创建默认档覆盖。

关联变更由领域协调器使用 `BeginBatch()` / `batch.Edit(model)` / `Commit(batch)`。草稿准备是同步临界区，不修改实时模型。过期、外来或重复使用的草稿被拒绝。提交先合并普通 dirty 模型，再覆盖批次草稿，统一写完整快照。结果包含 commit ID，区分 Committed、NotCommitted 和 Indeterminate。结果不明时冻结新提交，`RecoverPending()` 重试相同字节与 commit ID，不能重新执行发奖增量。通知失败不撤销已确认提交。

`SaveDirty()`、`SaveAll()` 也使用同一快照写入路径，未确认持久化时抛错。自动保存记录失败并保留后续重试机会。关闭先停止新操作，再保存拥有的数据；仍需恢复时不得报告排空成功。Dispose 无论最终保存是否成功，都会取消并退订。

首次旧档导入只读主键和 `.bak`，先持久化包含固定候选的签名 Prepared 记录，再写候选，最后持久化永久 Committed 水位。主键缺失、空或损坏时可恢复有效备份。键映射歧义、来源变化、记录不可读或完成水位没有对应有效快照时进入恢复。水位防止进度重置后再次导入旧奖励。启用新格式后，不能回滚到继续写旧格式的二进制。

`ResetProgress(scope, epoch)` 一次提交新 epoch，保留付费/混合钱包、去重、导入水位、未知模块及受保护记录。存在 `blocksReset` 记录时，在写入前拒绝重置。`DeleteAll()` 是已废弃的进度重置别名，不代表账号删除或云端擦除。库存初始物品仅在创建默认数据时产生；有效空库存不会再次获赠初始物品。

直接改写 KV 的旧 `ICloudSaveSync` 适配器在初始化/网络访问前被拒绝，`NullCloudSaveSync` 继续可用。使用[快照云协调器](../Cloud/README.zh-CN.md)及事务化经济/购买领域入口；SaveBatch 不会使自定义的分离发奖回调自动具备事务性。

A/B 保证以独立记录和可信的宿主完成结果为前提。文件/小游戏适配器不能保证设备丢失、卸载或人为回档下的数据安全；严格跨设备付费余额仍需要事务后端。超过字节预算的候选在写入前被拒绝，生产性能及真实渠道门槛统一见[发布指南](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。

## 模型防呆

普通本地修改使用 `Mutate(data => ...)`，框架复制、验证并安装 DTO，自动递增 revision/dirty。注册前、加载前、关闭后、提交中或恢复中拒绝修改。注册后 `Load/Save/Reset` 旧入口拒绝绕过快照；同一实例不能绑定两个服务。默认 JsonUtility 在注册时拒绝字典、嵌套容器、仅属性及其他已知会丢失的数据形状；自定义 ISerializer 不套用此限制，应自行提供往返验证。`Validate` 验证数据，`Migrate` 只修改传入 DTO，禁止 MarkDirty/事件。schema 升级在开放模型前落盘，包括晚注册。

`SaveBatch.NotifyAfterCommit` 仅用于可丢失的表现/分析通知；异常不撤销已落盘业务。通知不得承载奖励或其他必要状态变更。

## 本地待确认提交

`SaveService` 使用内部只读索引检查存档键、版本和写入限制，`CommittedSnapshot` 仍返回独立副本。定时恢复资源和跨日重置等可延后的操作先检查 `CanMutate`。普通本地批次、重置和保存遇到 Indeterminate 时，当前会话按 1、2、4、8、16、30 秒的间隔重试，之后每 30 秒一次。关闭作用域或切换身份会停止重试。自动保存间隔为零时仍会重试已有提交。

本地操作返回 PendingRecovery 后立即调用 `await LocalSaveRecoveredEvent.WaitAsync(bus, result.Receipt, token)` 只等待匹配的确认事件。取消等待不会撤销写入。该事件没有历史回放，重新打开窗口时读取模型状态。账号、云同步、购买记录、损坏快照和安装失败需要各自的恢复流程，禁止把本地确认作为远端履约证据。

## 记录容量与草稿成本

受保护记录可用 `reservationBytes` 预留最小字节占用。每次提交时，存档服务把未使用的预留量计入签名快照的容量预算。预检拒绝时 `SaveCommitResult.CapacityExceeded` 为真，不执行宿主写入或安装新状态。旧记录的预留量默认为零。宿主仍可能因其他原因拒绝写入。`SaveBatch.Edit` 只捕获一次模型，提交时检查版本和序列化后的独立草稿，省去再次捕获已被替代数据的开销。投影钩子必须无副作用。

## 延迟生效的本地操作

若异步操作在正常退出时仍需结算，发起前调用 `SaveService.DeferLocalCommit(prepare)`，收到成功结果后调用返回的函数并检查 `OperationResult`。它会核对原玩家、存档实例和重置代次，再创建新的批次。结算前保留该函数。明确未写入时可以重试，写入结果不确定时只重试原始字节。禁止跨 await 持有可变批次。该函数不能替换云端条目或修改协调元数据。退出清理完成后，未使用的函数失效。此可选能力保留了原有 `ISaveService` 接口。
