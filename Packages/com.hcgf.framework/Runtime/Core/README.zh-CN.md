# HCGF.Core

[English](README.md)

Core 提供所有框架模块与游戏层共享的领域无关运行时原语：零分配事件总线、异步游戏状态机、命令工具、UTC 与离线时钟、逻辑计时器、纯 C# 对象池、结构化操作结果、条件编译日志与有序关闭协调器。

| | |
|---|---|
| 程序集 | `HCGF.Core`（根命名空间 `HCGF.Core`） |
| 依赖 | `UniTask`、`VContainer`（不依赖 `R3` 或 `YooAsset`） |
| 安装方式 | `CoreInstaller`（模块 ID `hcgf.core`，由 `MinimalFrameworkLifetimeScope` 与 `FrameworkLifetimeScope` 始终安装）；可选 `CommandBusInstaller` |

## 适用场景

`HCGF.Core` 在所有 HCGF 项目中默认存在。跨模块通知、宏观游戏流程状态切换、逻辑计时器、纯对象池以及共享服务契约均使用本模块，无需引入 UI、资源或平台程序集。

## 接入配置

`MinimalFrameworkLifetimeScope`（及 `FrameworkLifetimeScope`）会自动调用 `CoreInstaller`，注册以下服务：

- `IEventBus`（`EventBus`）、`ITimeService`（`SystemTimeService`）、`ITimerService`（入口点 `TimerService`）
- `GameStateRegistry` 与 `IGameStateMachine`（入口点 `GameStateMachine`）
- `IShutdownCoordinator`（`ShutdownCoordinator`）、`ShutdownStep`（`"hcgf.fsm"`，顺序 `1000`）与 `ApplicationLifecycle`

在 `ConfigureGame(IContainerBuilder builder)` 中：

```csharp
// Register macro game-flow states (singletons in GameStateRegistry)
builder.RegisterState<HomeState>();
builder.RegisterState<GameplayState>();

// Optional: install ICommandBus only when you need ICommandInterceptor pipelines
new CommandBusInstaller().Install(builder);
builder.RegisterCommandHandlers<ShopCommandHandler>(Lifetime.Singleton);
```

自定义 `ShutdownStep` 工厂请以 `Lifetime.Transient` 注册，而其对应的底层服务保持 `Lifetime.Singleton`（VContainer 不允许对同一具体类型重复注册多个单例）。

## 核心用法

| 类型 | 命名空间 | 用途 |
|---|---|---|
| `IEventBus` / `EventBus` | `HCGF.Core.Events` | O(1) 槽位索引的 `struct` 事件发布/订阅总线；支持在派发过程中安全取消订阅。 |
| 框架内置事件 | `HCGF.Core.Events` | 内置结构体：`AppPauseEvent`、`AppQuitEvent`、`AudioInterruptEvent`、`BootProgressEvent`、`GameEntryCompletedEvent`、`BootFailedEvent`、`MemoryWarningEvent`、`LanguageChangedEvent`。 |
| `IGameStateMachine` / `GameStateMachine` | `HCGF.Core.FSM` | 串行排队的异步状态机，支持 `IState`、`IPayloadState<TPayload>` 及可选的 `ITickableState`。 |
| `GameStateRegistry` | `HCGF.Core.FSM` | 状态类型到工厂的注册表，通过 `builder.RegisterState<TState>()` 填充。 |
| `ICommandBus` / `CommandBusInstaller` | `HCGF.Core.Commands` | 按需安装的 Scoped 命令派发器，支持 `ICommandInterceptor` 拦截器（内置 `LoggingCommandInterceptor`）。 |
| `CommandHistory` | `HCGF.Core.Commands` | 有界撤销/重做栈（默认容量 `64`），用于 `IUndoableCommand`，无需安装命令总线。 |
| `AsyncCommandQueue` | `HCGF.Core.Commands` | 严格串行执行 `IAsyncCommand`（如新手引导、结算弹窗序列），无需安装命令总线。 |
| `OperationResult` / `OperationStatus` | `HCGF.Core` | 业务结果结构体（`Unavailable`、`Completed`、`Rejected`、`PendingRecovery`、`Cancelled`），附带 `Reason` 与 `Receipt`。 |
| `CapabilityReadiness` | `HCGF.Core` | 运行时就绪状态（`CapabilityState`）与守卫契约（`IPurchaseReadiness`、`IPurchaseHistoryGuard`、`IAdsReadiness`）。 |
| `ITimeService` / `OfflineRegenClock` | `HCGF.Core` | 支持 `SyncServerTime(long)` 的单调 UTC 时钟与防时钟回拨的离线恢复计算器。 |
| `ITimerService` / `TimerService` | `HCGF.Core` | 低分配逻辑计时器（`Schedule`、`ScheduleRepeating`，支持缩放与非缩放时间），提供确定性 `Step` 便于单元测试。 |
| `Pool<T>` / `ListPool<T>` / `IPoolable` | `HCGF.Core.Pooling` | 纯 C# 对象泛型池，提供带代际校验的 `Pool<T>.Rental` 租借句柄。 |
| `IShutdownCoordinator` / `ShutdownStep` | `HCGF.Core.Lifecycle` | 先停止所有生产者，再按 `Order` 降序排空异步任务。 |
| `ApplicationLifecycle` | `HCGF.Core.Lifecycle` | 将 Unity 的 `OnApplicationPause` / `OnApplicationQuit` 转发为 `IEventBus` 事件。 |
| `Log` / `MainThreadGuard` | `HCGF.Core` | 基于 `[Conditional]` 的日志门面与主线程断言（`MainThreadGuard.Require()`）。 |
| 共享契约 | `HCGF.Core.*` | 跨模块共享接口：`IBootStep`、`BootOrder`、`IGameEntry`、`IPlayerSession`、`SaveScope`、`IKeyValueStorage`、`PlayerPrefsStorage`、`ISaveSnapshotStore`、`IPurchaseService`、`IModuleCatalog`、`ProductionAdapterAttribute`。 |

```csharp
// State transition inside EnterAsync/ExitAsync: defer instead of awaiting
_stateMachine.DeferStateChange<HomeState>();

// Delayed return from Pool<T>: keep the Rental token
using var rental = _nodePool.Rent();
Process(rental.Item);

// TimeScale-aware logical timer
var handle = _timerService.Schedule(1.5f, OnCooldownReady, unscaled: false);
```

## 约束与避坑

- **禁止在 `EnterAsync` 或 `ExitAsync` 内 `await ChangeStateAsync`。** 请改用 `DeferStateChange`，避免自等待死锁。直接同步误用会立即抛异常；静态分析器会将已知的间接自等待报为 `HCGF005`。
- **首次解析前注册完所有状态。** `GameStateRegistry.Replace<TState>` 仅在 `Freeze()` 或首次 `Resolve` 之前有效；重复注册或传入空工厂会抛异常。
- **若 `IGameStateMachine.IsFaulted` 为 `true`，必须重建容器作用域。** `ExitAsync` 异常、清理超时（默认 `10` 秒）或进入超时（默认 `60` 秒）均会置位 `IsFaulted` 以防止状态生命周期重叠。如需观察延迟清理，检查 `HasPendingCleanup` 并等待 `WaitForPendingCleanupAsync()`。
- **常规操作优先直接调用领域服务，而非 `ICommandBus`。** 仅在需要跨切面 `ICommandInterceptor` 管线时安装 `CommandBusInstaller`。
- **延迟归还对象时必须使用 `Pool<T>.Rent()`。** `Get()` / `Release()` 仅用于同步局部作用域。`Rental` 副本共享同一代际，不会误归还后续租借；`Release` 会拒绝外部对象或重复归还。
- **`ShutdownAsync` 的取消令牌仅取消等待。** 取消 `waitCancellation` 不会破坏底层状态；失败的排空会保留依赖存活，再次调用 `ShutdownAsync` 可重试未完成的步骤。
- **非错误诊断请使用 `Log.Verbose` 与 `Log.Info`。** 发布构建会由编译器移除调用及其字符串插值求值，除非定义了 `HCGF_LOG_VERBOSE` 或 `HCGF_LOG`。
- **外部 SDK 回调必须切回主线程。** 修改 HCGF 状态前先调用 `UniTask.SwitchToMainThread()`；在 Editor 与开发构建中，`MainThreadGuard.Require()` 会在后台线程抛异常。

## 测试覆盖

- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs) — `EventBus`、`GameStateMachine`、`CommandBus`、`CommandHistory`、`AsyncCommandQueue`、`Pool<T>`、`TimerService`、`OfflineRegenClock`。
- [FrameworkReliabilityTests.cs](../../Tests/Editor/FrameworkReliabilityTests.cs) — 状态进入/清理超时、故障状态机处理及对象池代际安全。
- [SessionAndShutdownTests.cs](../../Tests/Editor/SessionAndShutdownTests.cs) — `ShutdownCoordinator` 停止/排空顺序与重试语义。
- [ModuleCompositionTests.cs](../../Tests/Editor/ModuleCompositionTests.cs) — `ModuleCatalog` 能力声明与依赖环检测。
