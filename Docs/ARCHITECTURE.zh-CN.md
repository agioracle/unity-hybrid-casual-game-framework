# 游戏如何启动、提交和关闭

[English](ARCHITECTURE.md)

装配入口决定哪些服务存在。功能类通过构造函数接收明确的接口。最小向导游戏看[启动工程作用域](../Assets/Game/Bootstrap/GameLifetimeScope.cs)，导航、模拟与套件装配看[示例作用域](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs)。

## 装配与生命周期

`HCGF.Bootstrap` 的 `MinimalFrameworkLifetimeScope` 用于显式选装。`FrameworkLifetimeScope` 和 `FrameworkSettings` 依赖 `HCGF.Bootstrap.Preset` 程序集。启动工程重写 `InstallFrameworkModules`，通过 `InstallSelection` 装入选定服务。判断可用性要看实际注册。物理裁剪时同时处理依赖预设的编辑器、测试和示例代码。

重写 `ConfigureGame`。注册一个 `IGameEntry`，使用服务前装配好依赖。VContainer 用于根服务、模型、启动步骤、状态和 Presenter。容器构建器与解析器只在装配代码中使用。延迟创建使用类型明确的工厂或注册表。每个由 DI 解析的有参构造函数直接标注 `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`。只标类无法保护有参构造函数免遭裁剪。

## 启动时序

[BootPipeline](../Packages/com.hcgf.framework/Runtime/Bootstrap/BootPipeline.cs) 检查步骤实例、描述和有限正权重，按 Order 升序串行执行。同序保留注册顺序。只有已安装步骤参与。

| 顺序 | 职责 |
|---|---|
| 0、1、10 | 平台、已安装 UI 的安全区、玩家会话。 |
| 100 | 初始化选定的资源后端。 |
| 199、200 | GameConfigBootStep 注册清单绑定，ConfigBootStep 加载表。 |
| 300 | SaveBootStep 加载当前存档主体的快照。 |
| 400、1000 | Services 和 Game 是后续步骤可用的排序基准。 |

通过传入的进度对象上报进度。先保证重试安全再开启 Retryable。`BootProgressEvent(1f, "Ready")` 发生在调用 `IGameEntry.OnBootCompletedAsync` 之前。判断可交互时等待 `GameEntryCompletedEvent` 或目标窗口。失败时检查 `BootFailedEvent` 对应阶段，单独处理取消。

## 一次玩家操作跨越的三个边界

1. **输入**。View 暴露控件。Presenter 一次性绑定常驻监听，按每次打开管理订阅，并将意图交给领域服务。导航使用游戏接口或已注册状态。在 Enter 或 Exit 中不要等待排在当前切换之后的切换。
2. **决策**。验证存档主体、加载状态、配置和稳定操作 ID。普通本地变化调用 `Mutate`。关联变化用 `ISaveService.BeginBatch()` 和 `batch.Edit(model)` 编辑独立草稿。扣费、领取标记、任务进度和奖励全部准备完毕后只执行一次 `Commit(batch)`。校验失败即丢弃草稿。
3. **观察**。提交后发布结构体事件，更新 R3 只读投影。动画或订阅者失败不能撤销发奖。必需奖励不可由监听器补发。普通操作直接调用服务，需要撤销时用 CommandHistory，串行表现可用 AsyncCommandQueue。

## 持久化与恢复

每个 `SaveableModel<TData>` 都需要全局唯一的非空 SaveKey 和可序列化 DTO。通过 `RegisterSaveable<TModel>()` 注册。DTO 是状态来源，默认 JsonUtility 需要可支持的字段和可序列化的嵌套类型。可变集合保持私有。禁止对已注册模型直接调用旧 Load、Save、Reset。

[SnapshotJournal](../Packages/com.hcgf.framework/Runtime/Save/SnapshotJournal.cs) 使用 A/B 快照。逐次检查保存与业务结果。无法确认持久化时保留提交 ID。

| 存档结果 | 业务映射 | 处理 |
|---|---|---|
| Committed | Completed | 只展示一次已提交结果。 |
| NotCommitted | Rejected | 不发奖，检查 CapacityExceeded、校验和存储。 |
| Indeterminate | PendingRecovery | 保留证据，阻止重复派发，通过原服务恢复。本地存档检查 `RecoveryRequired` 和 `RecoverPending()`。 |

脏数据按周期及暂停、退出时保存。不能依赖系统关闭前的最后一次异步回调。模块移除重装要保留未知条目。版本、重置策略和同步策略变化需要显式迁移。向 `ResetProgress` 传入操作开始时的 scope 与 epoch。重置进度必须保留支付、迁移与权威记录。

## 账号、购买与云进度

App、微信、抖音的身份和数据各自独立。原生广告游戏允许离线游客。接入内购前绑定平台内账号，迁移中冻结来源，目标已有进度时显式解决冲突，持久化远端回执后再切换。导入或中止结果未知时用原身份查询。

调用商店前记录购买意图。按原主体验单，幂等履约，持久化证据后才确认交易。停售后继续恢复未决订单。拒绝结果写入成功后才能继续。不得清空交易 ID 绕过 IPurchaseHistoryGuard。关窗只结束界面表现。

商业权威镜像使用 `SyncEligible = false`。普通进度同步按归属和版本管理。旧确认不能清掉后续变化，CAS 冲突保留双方数据。响应丢失时按操作 ID 核对。见[本机协议示例](../Tools/reference_backend/README.zh-CN.md)。

卸载作用域前停止接收新工作，等待 `ShutdownAsync()`，检查失败后再释放资源。UniTask 在 Unity PlayerLoop 上执行。[冻结契约](../Tools/verification/contracts/api-baseline.json)版本为 1.0.0，包版本为 0.2.0。保持现有调用方、适配器义务和序列化身份稳定。变更后执行[回归验证](TROUBLESHOOTING_AND_QA.zh-CN.md)。
