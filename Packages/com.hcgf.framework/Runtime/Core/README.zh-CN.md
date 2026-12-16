# HCGF.Core

[English](README.md)

Core 为框架和游戏模块提供公共服务，不依赖 `R3` 或 `YooAsset`。

## 选择服务

- `IEventBus` 与 `EventBus` 使用索引槽位，查找复杂度为 `O(1)`。发布结构体事件时不分配内存，监听器可以在分发期间取消订阅。
- `CoreInstaller` 不注册 `ICommandBus`。需要命令分发或 `ICommandInterceptor` 时安装 `CommandBusInstaller`。`CommandBus` 使用 `Lifetime.Scoped`，支持根作用域和场景作用域中的处理器。
- `CommandHistory` 限制可撤销操作的撤销和重做历史长度。`AsyncCommandQueue` 逐个执行 `IAsyncCommand`，适用于引导和奖励展示。两者都不依赖命令总线。
- `ITimeService` 提供可与服务器同步的单调 UTC 时间。`OfflineRegenClock` 处理时钟回拨。`ITimerService` 与 `TimerService` 使用结构体计时器，支持缩放和非缩放时间，避免反复调用 `UniTask.Delay` 产生分配。
- `IKeyValueStorage` 抽象原生、微信和抖音存储。`PlayerPrefsStorage` 提供本地实现。`Log` 通过 `[Conditional]` 在发布构建中省去条件日志调用，除非启用 `HCGF_LOG`。

```csharp
// Install the optional dispatcher, then register a handler
new CommandBusInstaller().Install(builder);
builder.RegisterCommandHandlers<MyHandler>(Lifetime.Singleton);

// Send a zero-GC struct command
bool ok = _commandBus.Send<MyCommand, bool>(new MyCommand(42));

// Schedule a TimeScale-aware combat timer
var handle = _timerService.Schedule(1.5f, OnSkillReady, unscaled: false);
```

## 状态切换

`GameStateMachine` 实现 `IGameStateMachine`。VContainer 在当前状态退出前解析目标。状态机按队列执行请求，支持 `ITickableState`。导航前在 `GameStateRegistry` 注册全部状态。重复注册或空工厂会失败。只在首次解析或 `Freeze` 前使用 `Replace<TState>`。

在 Enter 或 Exit 内使用 `DeferStateChange<TState>()`，不要等待状态切换。直接同步误用会抛出异常。运行时不能保证识别异步等待后的间接自等待。语义检查器通过 `HCGF005` 报告已知模式。

进入失败时，状态机使用独立的清理令牌调用 Exit。清理失败或超过默认的 10 秒期限时，`IsFaulted` 变为真。再次导航前需重建作用域。超时不会终止底层任务。检查 `HasPendingCleanup` 并等待 `WaitForPendingCleanupAsync`，跟踪尚未结束的清理。

## 归还池化对象

`Pool<T>` 和 `ListPool<T>` 复用 C# 对象。生命周期回调使用 `IPoolable`。延迟归还时保留 `Pool<T>.Rent()` 返回的凭据，调用 `TryReturn()` 或 `Dispose()` 归还。副本共享同一代次，无法释放后续租用的对象。

`Get` 和 `Release` 只用于本地同步操作。池拒绝跨池归还、重复归还、无效容量，以及工厂返回的空对象或重复对象。

## 关闭服务

`IShutdownCoordinator.ShutdownAsync(waitCancellation)` 先停止产生新任务，再按依赖顺序从高到低处理剩余工作。取消只结束等待。清理失败时保留依赖，再次调用可重试未完成步骤。

将 `ShutdownStep` 工厂注册为瞬时实例，相关服务保留单例。VContainer 拒绝对同一实现重复注册单例。
