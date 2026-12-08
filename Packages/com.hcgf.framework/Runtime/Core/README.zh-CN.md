# HCGF.Core

[English](README.md) | 简体中文

所有框架与业务模块共享的业务无关核心底座，零 `R3` 与 `YooAsset` 依赖。

## 核心组件

| 类型 | 设计模式 | 职责说明 |
|---|---|---|
| `IEventBus` / `EventBus` | 观察者模式 | `O(1)` 静态槽位数组索引的零分配 `struct` 发布/订阅总线，支持在派发过程中安全退订。 |
| `ICommandBus` / `CommandBus` | 命令模式 (CQRS-lite) | 作用域化命令总线（`Lifetime.Scoped`），自动同时解析场景子作用域与根容器处理器，支持 `ICommandInterceptor`。 |
| `CommandHistory` | 命令模式 (GoF) | 有界撤销/重做栈，适用于消除、合成、排序类的「撤回一步」道具。 |
| `AsyncCommandQueue` | 命令队列 | 严格串行执行 `IAsyncCommand`（新手引导步骤、结算多步演出）。 |
| `IGameStateMachine` / `GameStateMachine` | 状态模式 | 队列化异步宏观游戏流状态机，由 VContainer 构造注入，支持可选 `ITickableState`。 |
| `ITimeService` / `OfflineRegenClock` | 策略 / 工具 | 服务端校时单调 UTC 时钟 + 防时钟回拨的通用离线点数恢复算法。 |
| `ITimerService` / `TimerService` | 调度器 | 结构体槽位管理的逻辑计时器，支持 `TimeScale` 与 `unscaled` 双模式。 |
| `Pool<T>` / `ListPool<T>` | 对象池模式 | 纯 C# 对象池，支持 `IPoolable` 复用生命周期回调。 |
| `IKeyValueStorage` / `PlayerPrefsStorage` | 策略模式 | 跨平台键值对存储契约（由原生 App、微信与抖音各自实现）。 |
| `Log` | 外观模式 | 基于 `[Conditional]` 的零开销日志，Release 下自动剔除调用与字符串拼接（定义 `HCGF_LOG` 可保留）。 |

## 快速示例

```csharp
new CommandBusInstaller().Install(builder);
builder.RegisterCommandHandlers<MyHandler>(Lifetime.Singleton);
bool ok = _commandBus.Send<MyCommand, bool>(new MyCommand(42));
var handle = _timerService.Schedule(1.5f, OnSkillReady, unscaled: false);
```

## 生命周期边界（发布前修订）

FSM 先解析目标，再退出当前状态；进入失败后使用独立清理 token 调用 Exit。清理失败或超过默认 10 秒期限后，`IsFaulted` 为 true 并阻止导航，须重建作用域后恢复。超时不代表底层任务已停止：`GameStateMachine` 的 `HasPendingCleanup` / `WaitForPendingCleanupAsync` 保留并观察迟到清理。重复注册和工厂返回 null 会明确失败。

Enter/Exit 内应使用 `DeferStateChange<TState>()`，不得 await 新导航。直接同步调用误用会抛错；await 之后的间接自等待仍依赖计划中的语义检查器，不宣称已由运行时完整识别。显式关闭已接入下述协调器。`IsFaulted` 与延后导航是 `IGameStateMachine` 的发布前增补。

普通对象的延迟归还捕获 `Pool<T>.Rent()`，调用其 `TryReturn()` / `Dispose()`；副本共享同一代次，旧副本不能释放重新租出的实例。裸 `Get` / `Release` 用于同步局部操作。外来/重复归还、工厂返回 null/重复对象、非法容量均明确失败。

## 显式关闭与命令总线安装

`CoreInstaller` 不再默认安装 `ICommandBus`；需要拦截器或总线分发时显式调用 `new CommandBusInstaller().Install(builder)`。Undo/Redo 与 `AsyncCommandQueue` 独立可用。

`IShutdownCoordinator.ShutdownAsync(waitCancellation)` 先停止已注册的生产者，再按依赖逆序等待清理。取消等待不取消自有清理；清理失败保留依赖，再次调用会重试未完成步骤。`ShutdownStep` 工厂注册为 Transient（被清理服务仍为 Singleton），避免 VContainer 对相同实现类型的重复 Singleton 注册冲突。

`GameStateRegistry` 允许在首次解析或 `Freeze` 前显式 `Replace<TState>`；重复注册或冻结后改动会失败。导航开始前应在装配根注册完整状态集合。
