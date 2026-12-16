# HCGF.Core

[简体中文](README.zh-CN.md)

Core provides shared services for framework and game modules. It has no dependency on `R3` or `YooAsset`.

## Choose a service

- `IEventBus` and `EventBus` use indexed slots for `O(1)` lookup. The bus publishes struct events without allocations. Listeners can unsubscribe during delivery.
- `CoreInstaller` omits `ICommandBus`. Install `CommandBusInstaller` for dispatch or `ICommandInterceptor`. `CommandBus` uses `Lifetime.Scoped` for handlers in the root or a scene.
- `CommandHistory` limits the undo and redo history for reversible actions. `AsyncCommandQueue` runs one `IAsyncCommand` at a time for tutorials or reward displays. Neither requires the command bus.
- `ITimeService` provides monotonic UTC with server synchronization. `OfflineRegenClock` accounts for clock rollback. `ITimerService` and `TimerService` use struct timers with scaled or unscaled time to avoid repeated `UniTask.Delay` allocations.
- `IKeyValueStorage` abstracts native, WeChat and Douyin storage. `PlayerPrefsStorage` implements the local adapter. `Log` uses `[Conditional]` to omit conditional calls in release builds unless `HCGF_LOG` enables them.

```csharp
// Install the optional dispatcher, then register a handler
new CommandBusInstaller().Install(builder);
builder.RegisterCommandHandlers<MyHandler>(Lifetime.Singleton);

// Send a zero-GC struct command
bool ok = _commandBus.Send<MyCommand, bool>(new MyCommand(42));

// Schedule a TimeScale-aware combat timer
var handle = _timerService.Schedule(1.5f, OnSkillReady, unscaled: false);
```

## State transitions

`GameStateMachine` implements `IGameStateMachine`. VContainer resolves the target before the current state exits. The machine queues requests and supports `ITickableState`. Register all states in `GameStateRegistry` before navigation. Duplicate registrations and null factories fail. Use `Replace<TState>` only before first resolution or `Freeze`.

Use `DeferStateChange<TState>()` inside Enter or Exit. Never await a transition from these callbacks. Direct synchronous misuse throws. Runtime checks cannot guarantee detection of indirect waits after an await. The semantic checker reports known cases under `HCGF005`.

If entry fails, the machine calls Exit with a separate cleanup token. Cleanup failure or expiry of the default 10-second deadline sets `IsFaulted`. Recreate the scope before navigating again. A deadline does not stop the task. Inspect `HasPendingCleanup` and await `WaitForPendingCleanupAsync` to observe late cleanup.

## Return pooled objects

`Pool<T>` and `ListPool<T>` reuse C# objects. Use `IPoolable` for lifecycle hooks. Retain the rental from `Pool<T>.Rent()` for delayed returns. Use `TryReturn()` or `Dispose()`. Copies share one generation and cannot release a later rental.

Use `Get` and `Release` only for synchronous local work. The pool rejects foreign or duplicate returns, invalid capacities and null or duplicate factory results.

## Stop services

`IShutdownCoordinator.ShutdownAsync(waitCancellation)` stops producers before draining work in descending dependency order. Cancellation ends the wait only. A failed drain retains dependencies. Call again to retry unfinished steps.

Register `ShutdownStep` factories as transient values. Keep their services as singletons. VContainer rejects repeated singleton registrations of the same implementation.
