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
// Install the optional dispatcher, then register a handler
new CommandBusInstaller().Install(builder);
builder.RegisterCommandHandlers<MyHandler>(Lifetime.Singleton);

// Send a zero-GC struct command
bool ok = _commandBus.Send<MyCommand, bool>(new MyCommand(42));

// Schedule a TimeScale-aware combat timer
var handle = _timerService.Schedule(1.5f, OnSkillReady, unscaled: false);
```

## Lifecycle boundaries (pre-release revision)

The FSM resolves a target before exiting the current state. Failed entry invokes exit with an independent cleanup token. Failed cleanup, including the default 10-second deadline, sets `IsFaulted` and blocks navigation until the scope is recreated. A deadline does not stop the underlying task: `HasPendingCleanup` / `WaitForPendingCleanupAsync` on `GameStateMachine` retain and observe late cleanup. Duplicate state registration and null factories fail explicitly.

Use `DeferStateChange<TState>()` inside Enter/Exit; never await navigation from a lifecycle method. Direct synchronous misuse throws. Indirect self-wait after an await still needs the planned semantic checker; runtime detection is not claimed for it. Explicit shutdown is now available through the coordinator described below. `IsFaulted` and deferred navigation are pre-release additions to `IGameStateMachine`.

For delayed plain-object returns, capture `Pool<T>.Rent()` and call its `TryReturn()` / `Dispose()`. Copies refer to the same generation; a stale copy cannot release a re-rented instance. Raw `Get` / `Release` are for synchronous local use. Foreign/double releases, null/duplicate factory results and invalid capacities fail explicitly.

## Explicit shutdown and command installation

`CoreInstaller` does not install `ICommandBus`. Add `new CommandBusInstaller().Install(builder)` when using interceptors or dispatch; Undo/Redo and `AsyncCommandQueue` remain independent.

`IShutdownCoordinator.ShutdownAsync(waitCancellation)` stops registered producers before draining in descending dependency order. Canceling the wait does not cancel owned cleanup. A failed drain retains dependencies; another call retries unfinished steps. Register `ShutdownStep` factories as transient values (their services remain singletons), because VContainer rejects repeated singleton registrations of the same implementation type.

`GameStateRegistry` permits explicit `Replace<TState>` before first resolution/`Freeze`; duplicate registration and changes after freezing fail. Register the complete state set at the composition root before starting navigation.
