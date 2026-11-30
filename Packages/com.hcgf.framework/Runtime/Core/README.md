# HCGF.Core

English | [简体中文](README.zh-CN.md)

Domain-agnostic foundation shared by every framework and game module. Zero dependency on `R3` or `YooAsset`.

## Key Components

| Type | Pattern | Purpose |
|---|---|---|
| `IEventBus` / `EventBus` | Observer | `O(1)` static slot-indexed, zero-allocation `struct` pub/sub bus safe against mid-dispatch unsubscription. |
| `ICommandBus` / `CommandBus` | Command (CQRS-lite) | Scoped command dispatcher (`Lifetime.Scoped`) supporting both root and scene-scoped handlers + `ICommandInterceptor`. |
| `CommandHistory` | Command (GoF) | Bounded undo/redo stack for puzzle, merge, and sort "Undo Move" boosters. |
| `AsyncCommandQueue` | Command Queue | Strictly sequential `IAsyncCommand` execution (tutorials, post-level reward flows). |
| `IGameStateMachine` / `GameStateMachine` | State | Queued async FSM resolved from VContainer with optional `ITickableState`. |
| `ITimeService` / `OfflineRegenClock` | Strategy / Utility | Monotonic server-synced UTC clock + clock-rollback-safe point regeneration math. |
| `ITimerService` / `TimerService` | Scheduler | Struct-backed `TimeScale` and unscaled logical timers (avoids `UniTask.Delay` allocations). |
| `Pool<T>` / `ListPool<T>` | Object Pool | Plain C# object pooling with `IPoolable` lifecycle hooks. |
| `IKeyValueStorage` / `PlayerPrefsStorage` | Strategy | Platform-neutral KV persistence interface implemented by App, WeChat, and Douyin. |
| `Log` | Facade | `[Conditional]` zero-cost logging in Release builds (`HCGF_LOG` to override). |

## Quick Usage

```csharp
// Register a scoped or singleton command handler
builder.RegisterCommandHandlers<MyHandler>(Lifetime.Singleton);

// Send a zero-GC struct command
bool ok = _commandBus.Send<MyCommand, bool>(new MyCommand(42));

// Schedule a TimeScale-aware combat timer
var handle = _timerService.Schedule(1.5f, OnSkillReady, unscaled: false);
```
