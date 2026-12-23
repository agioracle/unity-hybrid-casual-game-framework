# 架构设计

[English](ARCHITECTURE.md)

HCGF 1.0 架构演进（阶段 0–3、4A–4C、5A–5C 和 6 已实现） · [目标架构](ARCHITECTURE_TARGET.zh-CN.md) · [实施方案](ARCHITECTURE_ROADMAP.zh-CN.md) · [设计规范](ARCHITECTURE_RULES.zh-CN.md) · [验收矩阵](ARCHITECTURE_ACCEPTANCE.zh-CN.md)

本文说明 HCGF 游戏如何装配服务、执行启动管线、处理玩家操作、持久化存档、恢复交易以及有序停机。新增玩法、自定义启动步骤、存档模型或商业化流程前请先阅读本文。

## 组合根与依赖注入

HCGF 使用 VContainer 作为依赖注入（DI）容器。全局唯一的根 `LifetimeScope` 位于 `Assets/Game/Scenes/Boot.unity`（唯一启用的构建场景），并通过 `DontDestroyOnLoad` 跨玩法场景常驻。

**已有游戏的低内存补丁。** 更新框架包后，检查 `GameLifetimeScope.InstallFrameworkModules`。若自定义实现既未调用基类，也未连接低内存响应者，在方法末尾添加一次 `RegisterMemoryResponders(builder);`。调用基类或已有等价回调时避免重复注册。该方法在容器构建后连接已安装的对象池、音频缓存和平台 GC。无需重跑建项。旧版无配表工程若仍使用隐式构造函数，在 `StartupMessage` 中显式声明 `[UnityEngine.Scripting.Preserve] public StartupMessage() { }`，再运行资源校验。

框架提供两种基类作用域：

| 基类作用域 | 所属程序集 | 适用场景 |
|---|---|---|
| `FrameworkLifetimeScope` | `HCGF.Bootstrap.Preset` | 标准游戏。加载 `FrameworkSettings` 资产（可选 `PlatformSettingsOverride`）并安装默认框架模块。 |
| `MinimalFrameworkLifetimeScope` | `HCGF.Bootstrap` | 极简或物理裁剪构建。仅安装 `CoreInstaller` 与 `BootPipeline`，由游戏显式注册每个可选模块。 |

`MinimalFrameworkLifetimeScope.Configure(IContainerBuilder)` 为 `sealed`，按固定顺序执行：

1. 安装 `CoreInstaller` 并注册 `BootConfiguration`。
2. 调用 `InstallFrameworkModules(builder)` 安装基础框架服务。
3. 调用 `ConfigureGame(builder)` 注册游戏服务、模型、状态、窗口和 `IGameEntry`。
4. 执行 `builder.ValidateModules()` 并校验已注册 `IGameEntry`。
5. 将 `BootPipeline` 注册为 VContainer 的 `IAsyncStartable` 入口点，并添加 `"hcgf.boot"` 停机步骤（顺序 `1100`）。

在生成的启动工程（`Assets/Game/Bootstrap/GameLifetimeScope.cs`，由 `Tools/creation/templates/Game/Bootstrap/GameLifetimeScope.cs` 生成）中，`InstallFrameworkModules` 注册 Platform、Session、Save、Assets、UI 与 `SafeAreaBootStep`。`ConfigureGame` 调用 `InstallSelection(builder)` 安装 `game-profile.json` 中解析出的模块——即使未选择任何可选功能模块，`AudioInstaller` 和 `NetworkInstaller` 也会随基础组合一并安装。完整套件、状态与仿真装配示例见示例作用域 (`Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs`)，模块目录见[模块说明](MODULES.zh-CN.md)。

### 装配规则

`ValidateModules` 仅读取声明并检查依赖环。账号安装器在容器构建时验证游戏选中的 `ISaveService` 单例是否实现 `IAccountSaveService`。若另有账号接口或具体存档注册，必须指向同一实例。自定义实现可仅注册为 `ISaveService`。默认安装器和已有构造函数继续可用。

- **重写 `ConfigureGame`，保持 `Configure` 为 `sealed`。** 全工程仅注册一个 `IGameEntry`。
- **将 `IContainerBuilder` 和 `IObjectResolver` 限制在组合根内。** 延迟创建对象请使用强类型工厂或注册表。
- 显式声明 VContainer 解析的构造函数，包括无参构造函数，并在构造函数上标注 `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`。类级 `[Preserve]` 只能保留默认构造函数。
- **不要假定预设默认值一定存在。** 注入可选服务前请检查实际安装器。物理裁剪 `HCGF.Bootstrap.Preset` 时，需一并移除依赖预设的编辑器、测试和示例引用。

## 启动管线

[BootPipeline](../Packages/com.hcgf.framework/Runtime/Bootstrap/BootPipeline.cs) 会先校验所有已注册的 `IBootStep`（非空 `Description`、无重复实例、有限且为正的 `Weight` 且总权重不溢出），随后按 `Order` 升序依次执行。`Order` 相同的步骤保持注册顺序。只有已安装的步骤才会参与启动。

| Order | 锚点 | 步骤 | 职责 |
|---:|---|---|---|
| `0` | `BootOrder.Platform` | `PlatformBootStep` | 初始化当前 `IPlatformService`。 |
| `1` | `BootOrder.Platform + 1` | `AdsBootStep`、`SafeAreaBootStep` | 已安装时按注册顺序初始化广告与平台安全区。 |
| `10` | `BootOrder.Platform + 10` | `SessionBootStep` | 初始化玩家会话（`IPlayerSession`）。 |
| `20` | `BootOrder.Platform + 20` | `AccountBindingBootStep` | 安装账号迁移模块时恢复已保存的账号绑定。 |
| `100` | `BootOrder.Assets` | `AssetsBootStep` | 初始化当前 `IAssetService` 后端。 |
| `199` | `BootOrder.Config - 1` | `GameConfigBootStep` | 向 `IConfigService` 注册游戏配表并向 `ILocalizationService` 注册多语言表（启用配表/本地化的生成工程）。 |
| `200` | `BootOrder.Config` | `LocalConfigBootStep` / `ConfigBootStep` | 加载已注册的本地配表。配置模式为 `none` 时跳过。 |
| `201` | `BootOrder.Config + 1` | `RemoteConfigBootStep` | 按需启用的必选远端配置拉取（`Retryable = true`）。 |
| `300` | `BootOrder.Save` | `SaveBootStep` | 加载当前主体（owner）的存档快照。 |
| `400` | `BootOrder.Services` | `DevelopmentLogin` | 登录本地测试账号（仅本地仿真）。 |
| `401` | `BootOrder.Services + 1` | `StoreRecovery` | 恢复未决测试订单（仅本地仿真）。 |
| `1000` | `BootOrder.Game` | 游戏自定义步骤 | 游戏业务启动步骤的起始锚点。 |

### 重试、进度与就绪信号

- 各步骤通过传入的 `IProgress<float>` 上报 `0..1` 增量进度，`BootPipeline` 按权重换算并发布 `BootProgressEvent(progress, description)`。
- 仅 `Retryable == true` 的步骤会重试，采用线性退避（`RetryDelaySeconds * attempt`），上限为 `BootSettings.MaxStepRetries`（默认最多重试 `2` 次，基础间隔 `1f` 秒）。开启 `Retryable = true` 前必须保证步骤幂等。
- `BootProgressEvent(1f, "Ready")` 在 `IGameEntry.OnBootCompletedAsync(ct)` **之前**发布。判断游戏就绪应等待 `GameEntryCompletedEvent` 或首个界面打开。
- 若步骤重试耗尽或 `IGameEntry` 抛出异常，`BootPipeline` 发布 `BootFailedEvent(step, exception)` 并继续抛出。`OperationCanceledException` 直接抛出，不发布 `BootFailedEvent`。

## 玩家操作流转

每次玩家操作依次跨越四个边界：**输入 → 决策 → 提交 → 观察**。

1. **输入（UI 与状态）。** `ViewBase` 保持被动：仅暴露控件与渲染方法，不写业务逻辑，也不对预制体子节点递归注入。`Presenter<TView>`（带参窗口用 `Presenter<TView, TArgs>`）在 `OnBind()` 中用 `Bindings` 一次性绑定控件事件（随 Presenter 销毁释放），在 `OnOpenAsync` 中用 `OpenBindings` 订阅模型投影（窗口关闭时清空）。首个 `await` 前务必捕获 `var token = OpenToken`，操作 `View` 前再次检查。宏观流程使用 `IGameStateMachine`（`IState`、`IPayloadState<TPayload>`、`ITickableState`）；在 `EnterAsync` 或 `ExitAsync` 内切换状态必须调用 `DeferStateChange`，禁止调用 `ChangeStateAsync` 以免自我死锁。
2. **决策。** 领域服务校验当前主体、已加载状态、配置与稳定业务操作 ID。常规操作直接调用服务；仅在需要可逆撤销时用 `CommandHistory`，串行表现效果用 `AsyncCommandQueue`，需要拦截器时才用 `ICommandBus`。
3. **提交。** 单模型常规本地修改调用 `SaveableModel<TData>.Mutate`。关联修改（如扣费、标记领取、推进任务与发放奖励）通过 `ISaveService.BeginBatch()` 开启同步隔离草稿，用 `batch.Edit(model)` 修改各模型，最后调用 `ISaveService.Commit(batch)` 原子提交。准备批次期间禁止 `await` 或执行外部副作用；校验失败直接丢弃草稿。
4. **观察。** 提交成功**之后**，通过 `IEventBus` 发布零分配 `struct` 事件并更新只读 R3 投影。禁止在事件监听器中执行必发奖励——订阅者或动画异常不得回滚或丢失已提交的发放。

## 持久化与提交结果

**存档作用域（`SaveScope`）**按游戏 ID、平台 ID 和主体身份隔离存储空间。[SnapshotJournal](../Packages/com.hcgf.framework/Runtime/Save/SnapshotJournal.cs) 为每个作用域维护带 HMAC 校验的 A/B 双槽快照（`hcgf.snapshot.<storageId>.0` 与 `.1`）。

每个持久化模型继承 `SaveableModel<TData>`（`TData : class, new()`）：

- 指定全局唯一且非空的 `SaveKey` 与可被 `JsonUtilitySerializer`（或自定义 `ISerializer`）序列化的 `[Serializable]` DTO，可变集合保持私有。
- 在组合根通过 `builder.RegisterSaveable<TModel>()` 注册。严禁对已注册模型直接调用旧版 `Load`、`Save` 或 `Reset`。
- 按需配置 `ModuleId`（默认 `"game"`）、`SchemaVersion`（默认 `1`）、`ResetPolicy`（默认 `SaveResetPolicy.Preserve`）与 `SyncEligible`（默认 `true`）。

必须检查每次提交与业务操作的返回值，严禁丢弃：

| `SaveCommitStatus` | `OperationStatus` | 必须执行的操作 |
|---|---|---|
| `Committed` | `Completed` | 展示一次已提交结果并继续流程。 |
| `NotCommitted` | `Rejected` | 不得发放。检查 `CapacityExceeded`、业务校验与存储状态。 |
| `Indeterminate` | `PendingRecovery` | 保留 `CommitId` / `Receipt`，阻断重复派发，交由所属服务恢复。本地存档检查 `ISaveService.RecoveryRequired`，调用 `ISaveService.RecoverPending()`，或等待 `LocalSaveRecoveredEvent.WaitAsync(bus, commitId, ct)`。 |
| — | `Unavailable` | 服务未就绪或已关闭（如已停售）；向调用方暴露 `Reason`。 |
| — | `Cancelled` | 正常结束等待中的界面交互，不重试也不发放。 |

### 存档生命周期规则

- 脏模型按 `SaveSettings.autoSaveInterval`（默认 `10f` 秒）周期落盘，并在 `AppPauseEvent` / `AppQuitEvent` 时触发保存。切勿依赖操作系统最后一次异步回调完成关键写入。
- 未知模块记录在模块移除与重新安装后依然保留。修改 Schema、重置策略或同步策略必须通过显式迁移完成。
- 调用 `ISaveService.ResetProgress(scope, epoch)` 时必须传入已捕获的 `SaveScope` 与已提交 `epoch`。进度重置会保留支付账本、迁移记录与权威凭证。
- 新存档作用域默认忽略旧版无作用域键值。若需执行经验证的一次性游客导入，须在首次加载前通过代码将 `SaveSettings.importUnscopedGuestSaves` 设为 `true`。详见 [Save README](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。

## 账号、内购与云存档

- **平台隔离。** 原生 App、微信小游戏与抖音小游戏的账号与存档相互独立。原生纯广告（IAA）游戏可离线以游客身份运行；内购必须绑定平台账号身份并支持对账恢复。
- **账号迁移。** 导入期间冻结源作用域。目标账号已有进度时必须显式解决冲突，禁止静默覆盖本地或远端进度。切换账号前先持久化服务端回执。若导入或中止响应丢失，使用原身份向服务端查询核对。
- **内购（`IPurchaseService`）。** 联系商店前先记录购买意图；按原主体核验交易；每笔交易至多履约一次；仅在持久凭证落盘后再向商店确认订单。
- **停售与恢复。** 将 `IPurchaseService.AcceptNewPurchases` 设为 `false` 仅停止新下单，同时保持 `RecoverAsync`、历史商品目录（`IPurchaseCatalog.FindHistorical`）与 `IPurchaseHistoryGuard` 校验有效。推进下一笔恢复前须先持久化拒绝记录。禁止清空交易 ID 绕过 `IPurchaseHistoryGuard`。关闭界面只结束表现层，不会丢弃已观测的广告奖励或已购权益。
- **云端进度同步。** 商业镜像模型必须设置 `SyncEligible = false`。普通进度同步按作用域与版本号管理：过期确认不得清除较新的本地修改，CAS 冲突须同时保留双方数据，丢失的响应按操作 ID 对账。参见[参考后端](../Tools/reference_backend/README.zh-CN.md)。

## 停机与线程规则

`IShutdownCoordinator` 按 `Order` 降序分两阶段执行已注册的 `ShutdownStep`（例如 `hcgf.boot` `1100` → `hcgf.ads` `1030` → `hcgf.authority` `1010` → `hcgf.purchases` / `hcgf.fsm` `1000` → `hcgf.account-session` `960` → `hcgf.popups` / `hcgf.account-migration` `950` → `hcgf.ui` / `hcgf.cloud` `900` → `hcgf.audio` `875` → `hcgf.preload` `850` → `hcgf.pool` `800` → `hcgf.scenes` `700` → `hcgf.save` `650` → `hcgf.session` `600`）：

1. **停止接收（Stop）：** 依次调用所有步骤的 `Stop()`，阻止生产者接收新任务。
2. **排空（Drain）：** 按降序等待 `Drain()`。若某个消费者排空失败，顺序更低的依赖会保持存活以便重试，不会被提前释放。

销毁或替换根作用域前，必须 `await scope.ShutdownAsync(ct)` 并检查异常，再释放资源。

所有异步工作必须在 Unity PlayerLoop 上使用 `UniTask` 与 `CancellationToken` 执行。禁止创建工作线程（`System.Threading.Thread`、`Task.Run`）或阻塞主线程（`.Wait()`、`.Result`、`.GetAwaiter().GetResult()`）。外部 SDK 回调必须先切回主线程，再访问 Unity 或框架状态。

## 冻结 API 契约与静态规则

`Packages/com.hcgf.framework` 包版本为 `0.2.0`，其[冻结 API 基线](../Tools/verification/contracts/api-baseline.json)为 `version: 1`（`status: frozen`，契约 `1.0.0`），与包版本号独立校验。契约检查同时保护公开/受保护 API、接口 SPI、固定调用方夹具与序列化身份。

[ContractCheck.cs](../Tools/verification/contracts/ContractCheck.cs) 在契约检查阶段强制执行八条 Roslyn 语义规则：

| 规则 | 检查范围 | 强制约束 |
|---|---|---|
| `HCGF001` | 全部受检程序集 | 禁止使用 `System.Threading.Thread`、`Task.Run`、`Task.Wait*`、`Task.Result` 与 `*.GetAwaiter().GetResult()`。 |
| `HCGF002` | `Game.*`、`HCGF.Template.*` | 禁止直接调用 `YooAsset`、`WeChatWASM` 或 `TTSDK`；必须通过 HCGF 契约访问。 |
| `HCGF003` | `Game.*`、`HCGF.Template.*` | 禁止直接调用 `UnityEngine.PlayerPrefs`；持久化状态必须使用带作用域的 `SaveableModel<TData>`。 |
| `HCGF004` | 全部受检程序集 | 禁止丢弃 `OperationResult`、`SaveCommitResult` 或包裹它们的 `UniTask`（含 `_ = ...` 与 `.Forget()`）。 |
| `HCGF005` | 全部受检程序集 | 禁止在 `EnterAsync` 或 `ExitAsync` 中调用 `IGameStateMachine.ChangeStateAsync`；改用 `DeferStateChange`。 |
| `HCGF006` | `Game.*`、`HCGF.Template.*` | 禁止调用旧版 `HCGF.Platform.IIapService`；改用 `IPurchaseService`。 |
| `HCGF007` | 全部受检程序集 | 禁止用单泛型 `OpenAsync<TPresenter>` 打开 `IPresenter<TArgs>`；改用 `OpenAsync<TPresenter, TArgs>`。 |
| `HCGF008` | 游戏功能及 Game.Core | 禁止直接引用其他功能的实现，覆盖同一程序集和不同的受检游戏程序集。共享接口放入 `Game.Core`，由 Bootstrap 装配。禁止 Game.Core 反向引用功能、启动层或具体套件。 |

依赖、示例与契约验证命令见[测试指南](TESTING.zh-CN.md)。
