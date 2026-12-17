# 游戏如何启动、提交和关闭

[English](ARCHITECTURE.md)

装配入口决定要安装哪些服务。各功能通过构造函数接收所需的接口。最小游戏的注册方式见[启动工程的作用域](../Tools/creation/templates/Game/Bootstrap/GameLifetimeScope.cs)。导航、模拟服务和套件的注册方式见[示例工程的作用域](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs)。

[2.3 模块拆分方案](MODULES_23.zh-CN.md)说明各阶段、兼容边界与验证方式。

## 装配与生命周期

`HCGF.Bootstrap` 的 `MinimalFrameworkLifetimeScope` 用于显式选装。`FrameworkLifetimeScope` 和 `FrameworkSettings` 依赖 `HCGF.Bootstrap.Preset` 程序集。启动工程在 `InstallFrameworkModules` 中注册基础服务，重写 `ConfigureGame` 并在其中调用 `InstallSelection` 注册解析后的服务。即使没有勾选可选功能，也会在这里注册 Audio 和 HTTP。Utility AI 和 Rewind 只需程序集引用。判断可用性要看实际注册。物理裁剪时同时处理依赖预设的编辑器、测试和示例代码。

重写 `ConfigureGame`，注册一个 `IGameEntry`。使用服务前先安装其依赖。用 VContainer 注册根服务、模型、启动步骤、状态和 Presenter。容器构建器和解析器仅限在装配入口使用。需要延迟创建对象时，使用类型明确的工厂或注册表。

对依赖注入调用的每个有参构造函数，直接标注 `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`。如果只标注类，Unity 仍可能裁剪有参构造函数。

## 启动时序

[BootPipeline](../Packages/com.hcgf.framework/Runtime/Bootstrap/BootPipeline.cs) 检查步骤实例、描述和有限正权重，按 Order 升序串行执行。同序保留注册顺序。只有已安装步骤参与。

| 顺序 | 职责 |
|---|---|
| 0 | 初始化平台。 |
| 1 | 按注册顺序执行已安装的广告启动步骤 `AdsBootStep` 和安全区启动步骤 `SafeAreaBootStep`。 |
| 10 | 初始化玩家会话。 |
| 20 | 如果已注册 `AccountBindingBootStep`，则恢复已保存的账号绑定。 |
| 100 | 初始化选定的资源后端。 |
| 199、200 | 新建游戏在 199 由 `GameConfigBootStep` 绑定所选本地服务。只有启用表格时才在 200 执行 `LocalConfigBootStep`。None 跳过这两步。 |
| 201 | 仅在显式要求启动时拉取的工程中执行 RemoteConfigBootStep。失败时独立重试这一步。 |
| 300 | SaveBootStep 加载当前存档主体的快照。 |
| 400、401 | 本地模拟在 `BootOrder.Services` 登录测试账号，在下一步恢复测试订单。 |
| 1000 | 使用 `BootOrder.Game` 安排游戏专用的启动步骤。 |

通过传入的进度对象上报进度。先保证重试安全再开启 Retryable。`BootProgressEvent(1f, "Ready")` 发生在调用 `IGameEntry.OnBootCompletedAsync` 之前。判断可交互时等待 `GameEntryCompletedEvent` 或目标窗口。失败时检查 `BootFailedEvent` 对应阶段，单独处理取消。

## 一次玩家操作跨越的三个边界

1. **输入**。View 提供控件。Presenter 只绑定一次常驻监听器，每次打开窗口时重新建立订阅，并将用户操作交给领域服务。导航使用游戏接口或已注册的状态。执行 Enter 或 Exit 时，不要等待队列中排在当前切换之后的操作。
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

新存档默认忽略未划分玩家范围的键。只有确认归属并需要一次性导入时，才在游客首次加载前通过代码设置当前 `SaveSettings` 的 `importUnscopedGuestSaves`。快照版本升级和游客转账号不依赖这个开关。详见[导入与重置](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。

## 账号、购买与云进度

原生应用、微信和抖音的账号与数据各自独立。依靠广告变现的原生游戏允许游客离线游玩。

启用内购前，先绑定当前平台的账号。导入期间冻结源存档。如果目标账号已有进度，必须明确处理冲突。持久保存服务端回执后再切换账号。导入或中止操作的结果未知时，使用原身份向服务端查询。

联系商店前，先记录购买意图。按原购买者的身份核验交易。确保同一笔交易只履约一次。持久保存履约凭据后，才能向商店确认交易。

停售后仍要恢复未完成的订单。收到拒绝结果时，先保存结果，再处理下一笔订单。不得清空交易 ID 来绕过 `IPurchaseHistoryGuard`。关闭窗口只结束界面展示。

商业权威镜像使用 `SyncEligible = false`。普通进度同步按归属和版本管理。旧确认不能清掉后续变化，CAS 冲突保留双方数据。响应丢失时按操作 ID 核对。见[本机协议示例](../Tools/reference_backend/README.zh-CN.md)。

卸载作用域前停止接收新工作，等待 `ShutdownAsync()`，检查失败后再释放资源。UniTask 在 Unity PlayerLoop 上执行。[冻结契约](../Tools/verification/contracts/api-baseline.json)版本为 1.0.0，包版本为 0.2.0。保持现有调用方、适配器义务和序列化身份稳定。变更后执行[回归验证](TROUBLESHOOTING_AND_QA.zh-CN.md)。
