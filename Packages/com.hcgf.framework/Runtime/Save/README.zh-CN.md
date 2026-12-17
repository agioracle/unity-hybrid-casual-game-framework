# HCGF.Save

[English](README.md)

`SaveInstaller` 为存档作用域安装快照服务。日志交替写入 A、B 两条独立记录。每次写入都需要宿主返回可靠的完成结果。

## 准备存储与模型

1. 注册 `IPlayerSession`。在存档启动步骤前初始化身份。小游戏必须提供能隔离记录并确认持久化的 `ISaveSnapshotStore`。原生应用与编辑器默认使用 `Application.persistentDataPath/hcgf-snapshots` 下的独立文件。测试时同时替换键值存储和快照存储。
2. 通过 `RegisterSaveable<T>()` 注册每个 `SaveableModel<TData>`。指定稳定的 `ModuleId`、唯一的 `SaveKey`、`SchemaVersion` 和重置策略。默认策略为 `Preserve`。一个模型只能绑定一个服务。
3. 以数据传输对象（DTO）为准。注册时，默认 `JsonUtility` 编解码器拒绝字典、嵌套集合、只有属性的 DTO 和其他已知会丢失数据的格式。自定义 `ISerializer` 必须确保序列化与反序列化后数据一致。

同一会话重复调用 `LoadAll()` 会保留未保存的修改。后注册时只加载新增模型。快照保留未安装模块的记录。存储损坏或数据版本不受支持时，先执行恢复。加载失败时不得用默认数据覆盖原记录。

## 修改模型

- 普通修改使用 `Mutate(data => ...)`。框架复制并校验草稿，应用后递增版本并标记为待保存。`MarkDirty()` 仅供旧调用方使用。资源恢复、每日重置等可推迟的操作应先检查 `CanMutate`。
- 修改前须已注册、已加载且会话仍有效。提交中、恢复未完成或关闭后不能修改。已注册模型不得通过 `Load`、`Save` 或 `Reset` 绕过快照。
- `Validate` 检查数据。`Migrate` 只能修改传入的 DTO，不得标记待保存或发布事件。公开模型前必须先保存升级后的数据版本，后注册的模型也一样。
- 为兼容已有模型，`OnBeforeSave` 在捕获快照时处理独立 DTO。此处禁止发布事件、访问网络或修改服务。全部事务数据生效后，`OnLoaded` 发布投影。写入成功只确认捕获时的版本。

## 提交关联变更

1. 在领域服务中调用 `BeginBatch()`。对每项关联变更使用 `batch.Edit(model)`，包括必须发放的奖励。同步准备草稿，不改动当前模型。不得跨异步等待保留可变批次。
2. 只调用一次 `Commit(batch)`。服务拒绝过期、来自其他服务或重复使用的草稿。先合并待保存模型，再将草稿应用到同一完整快照。`SaveBatch.Edit` 对每个模型只捕获一次。提交时校验版本和序列化草稿，不再捕获已被替换的数据。
3. 检查提交 ID 与状态。`Committed` 表示已确认写入。`NotCommitted` 表示候选数据未提交。`Indeterminate` 表示结果未知，系统阻止新提交。`RecoverPending()` 以原 ID 重试相同字节。恢复时不得重复累加奖励。
4. `SaveBatch.NotifyAfterCommit` 仅用于可省略的表现或统计通知。通知失败不能撤销已确认的提交。`CommittedSnapshot` 返回独立副本。

## 恢复本地写入

`SaveDirty()` 和 `SaveAll()` 使用同一个写入器。存储无法确认写入时，两者都会抛出异常。自动保存记录失败后继续运行。服务通过内部索引管理键、版本和写入保护。

本地批次、重置或保存结果未知时，当前会话依次间隔 1、2、4、8、16、30 秒重试，之后每 30 秒重试一次。关闭定时保存不影响恢复。作用域停止或身份变化时结束重试。

本地操作返回 `PendingRecovery` 且回执是提交 ID 时，立即调用 `await LocalSaveRecoveredEvent.WaitAsync(bus, result.Receipt, token)`。取消只结束监听。事件不会重放，窗口重开时需重读模型。账号、云和购买写入由各自的协调器恢复。数据损坏与应用失败需单独处理。本地确认不能证明远端已履约。

## 导入与重置

1. 新存档默认不读取未划分玩家范围的键。仅当能确认数据归属且需要一次性迁移时，在游客首次加载前由代码设置 `SaveSettings.importUnscopedGuestSaves = true`。该选项不序列化，对账户无效。迁移只读取主键与 `.bak` 备份键，不改写源数据。主记录缺失、为空或损坏时可使用有效备份。
2. 导入器先保存包含固定候选数据的签名 `Prepared` 记录，再写入候选数据，最后保存永久 `Committed` 标记。标记可防止重置后再次导入。禁止回退到仍会写入旧格式的程序。
3. 键映射有歧义、来源变化、记录不可读，或导入完成后没有有效快照时，必须执行恢复。

`ResetProgress(scope, epoch)` 递增重置代次，保留付费与混合钱包、去重记录、导入标记、未知模块及受保护数据。带 `blocksReset` 的记录会在写入前阻止重置。`DeleteAll()` 是已弃用的进度重置别名，不删除账号或云端数据。有效的空库存不会触发二次初始发放。

## 容量、云同步与关闭

`reservationBytes` 为受保护记录预留空间。每个签名候选记录的容量计算都包含未使用的预留量。旧记录默认预留 0 字节。候选数据超限时，系统在写入或应用状态前设置 `SaveCommitResult.CapacityExceeded`。其他存储错误仍可能发生。

使用[快照协调器](../Cloud/README.zh-CN.md)和支持事务的领域服务。框架在初始化或联网前拒绝直接修改底层键值的 `ICloudSaveSync` 适配器。`NullCloudSaveSync` 仍可使用。本地文件无法防止卸载、设备丢失或手动回退。跨设备付费余额的一致性需要支持事务的服务器。参阅[发布要求](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。

若异步操作必须在关闭期间完成结算，启动操作前调用 `SaveService.DeferLocalCommit(prepare)`。保留返回的函数直到结算结束。操作成功后调用该函数并检查 `OperationResult`。函数按原主体、日志和代次创建新批次。明确拒绝后可以再试。结果未知时须按原字节重试。

该函数不能替换云端条目或修改协调元数据。关闭完成后，未使用的函数失效。这个可选接口不改变 `ISaveService`。关闭时停止接收新任务并保存待处理状态。恢复未完成时不能报告关闭成功。`Dispose` 始终执行取消并移除订阅。
