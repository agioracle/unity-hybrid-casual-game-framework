# HCGF.Core

[简体中文](README.zh-CN.md)

Core provides domain-agnostic runtime primitives shared by every framework module and game layer: zero-allocation events, an async game state machine, command utilities, UTC/offline clocks, logical timers, plain C# object pools, structured results, conditional logging, and coordinated shutdown.

| | |
|---|---|
| Assembly | `HCGF.Core` (root namespace `HCGF.Core`) |
| Depends on | `UniTask`, `VContainer` (no `R3` or `YooAsset` dependency) |
| Installed by | `CoreInstaller` (module ID `hcgf.core`, always installed by `MinimalFrameworkLifetimeScope` and `FrameworkLifetimeScope`); optional `CommandBusInstaller` |

## When to use

`HCGF.Core` is always present in every HCGF project. Use it for cross-module notifications, macro game-flow states, timers, plain-object pooling, and shared service contracts without pulling in UI, asset, or platform assemblies.

## Setup

`CoreInstaller` is invoked automatically by `MinimalFrameworkLifetimeScope` (and `FrameworkLifetimeScope`). It registers:

- `IEventBus` (`EventBus`), `ITimeService` (`SystemTimeService`), `ITimerService` (`TimerService` entry point)
- `GameStateRegistry` and `IGameStateMachine` (`GameStateMachine` entry point)
- `IShutdownCoordinator` (`ShutdownCoordinator`), `ShutdownStep` (`"hcgf.fsm"`, order `1000`), and `ApplicationLifecycle`

In `ConfigureGame(IContainerBuilder builder)`:

```csharp
// Register macro game-flow states (singletons in GameStateRegistry)
builder.RegisterState<HomeState>();
builder.RegisterState<GameplayState>();

// Optional: install ICommandBus only when you need ICommandInterceptor pipelines
new CommandBusInstaller().Install(builder);
builder.RegisterCommandHandlers<ShopCommandHandler>(Lifetime.Singleton);
```

Register custom `ShutdownStep` instances with `Lifetime.Transient` while keeping the underlying service `Lifetime.Singleton` (VContainer rejects duplicate singleton registrations of the same concrete type).

## Usage

| Type | Namespace | Purpose |
|---|---|---|
| `IEventBus` / `EventBus` | `HCGF.Core.Events` | O(1) slot-indexed pub/sub for `struct` events; safe to unsubscribe during dispatch. |
| Framework events | `HCGF.Core.Events` | Built-in structs: `AppPauseEvent`, `AppQuitEvent`, `AudioInterruptEvent`, `BootProgressEvent`, `GameEntryCompletedEvent`, `BootFailedEvent`, `MemoryWarningEvent`, `LanguageChangedEvent`. |
| `IGameStateMachine` / `GameStateMachine` | `HCGF.Core.FSM` | Queued async FSM for `IState`, `IPayloadState<TPayload>`, and optional `ITickableState`. |
| `GameStateRegistry` | `HCGF.Core.FSM` | State type-to-factory registry populated via `builder.RegisterState<TState>()`. |
| `ICommandBus` / `CommandBusInstaller` | `HCGF.Core.Commands` | Opt-in scoped command dispatcher with `ICommandInterceptor` hooks (`LoggingCommandInterceptor`). |
| `CommandHistory` | `HCGF.Core.Commands` | Bounded undo/redo stack (default capacity `64`) for `IUndoableCommand`. No bus required. |
| `AsyncCommandQueue` | `HCGF.Core.Commands` | Runs `IAsyncCommand` items strictly one at a time (e.g. tutorials, post-level popups). No bus required. |
| `OperationResult` / `OperationStatus` | `HCGF.Core` | Business outcome (`Unavailable`, `Completed`, `Rejected`, `PendingRecovery`, `Cancelled`) with `Reason` and `Receipt`. |
| `CapabilityReadiness` | `HCGF.Core` | Runtime readiness snapshot (`CapabilityState`) and guards (`IPurchaseReadiness`, `IPurchaseHistoryGuard`, `IAdsReadiness`). |
| `ITimeService` / `OfflineRegenClock` | `HCGF.Core` | Monotonic UTC clock with `SyncServerTime(long)` and rollback-safe offline regeneration calculator. |
| `ITimerService` / `TimerService` | `HCGF.Core` | Allocation-lean logical timers (`Schedule`, `ScheduleRepeating`, scaled or unscaled) with deterministic `Step` for tests. |
| `Pool<T>` / `ListPool<T>` / `IPoolable` | `HCGF.Core.Pooling` | Generic pool for plain C# objects with generation-checked `Pool<T>.Rental` leases. |
| `IShutdownCoordinator` / `ShutdownStep` | `HCGF.Core.Lifecycle` | Stops all producers first, then drains work in descending `Order`. |
| `ApplicationLifecycle` | `HCGF.Core.Lifecycle` | Forwards Unity `OnApplicationPause` / `OnApplicationQuit` to `IEventBus`. |
| `Log` / `MainThreadGuard` | `HCGF.Core` | `[Conditional]` logging facade and main-thread assertion (`MainThreadGuard.Require()`). |
| Shared contracts | `HCGF.Core.*` | Interfaces shared across modules: `IBootStep`, `BootOrder`, `IGameEntry`, `IPlayerSession`, `SaveScope`, `IKeyValueStorage`, `PlayerPrefsStorage`, `ISaveSnapshotStore`, `IPurchaseService`, `IModuleCatalog`, `ProductionAdapterAttribute`. |

```csharp
// State transition inside EnterAsync/ExitAsync: defer instead of awaiting
_stateMachine.DeferStateChange<HomeState>();

// Delayed return from Pool<T>: keep the Rental token
using var rental = _nodePool.Rent();
Process(rental.Item);

// TimeScale-aware logical timer
var handle = _timerService.Schedule(1.5f, OnCooldownReady, unscaled: false);
```

## Rules

- **Never `await ChangeStateAsync` inside `EnterAsync` or `ExitAsync`.** Use `DeferStateChange` to avoid self-wait deadlocks. Direct synchronous misuse throws immediately; static analysis flags known indirect cases as `HCGF005`.
- **Register all states before first resolution.** `GameStateRegistry.Replace<TState>` only succeeds before `Freeze()` or the first `Resolve`. Duplicate registrations and null factories throw.
- **Recreate the scope if `IGameStateMachine.IsFaulted` is `true`.** A failed `ExitAsync`, or expiry of the cleanup deadline (default `10` s) or entry deadline (default `60` s), faults the machine to prevent overlapping lifecycles. Inspect `HasPendingCleanup` and await `WaitForPendingCleanupAsync()` when observing late cleanup.
- **Prefer direct service calls over `ICommandBus`.** Install `CommandBusInstaller` only when you need cross-cutting `ICommandInterceptor` pipelines.
- **Use `Pool<T>.Rent()` for delayed returns.** Use `Get()` / `Release()` only for synchronous local work. `Rental` copies share one generation and cannot accidentally return a later rental; `Release` rejects foreign or duplicate instances.
- **Keep `ShutdownAsync` cancellation non-destructive.** Cancelling `waitCancellation` stops waiting only; failed drains keep dependencies alive so a subsequent `ShutdownAsync` call can retry unfinished steps.
- **Use `Log.Verbose` and `Log.Info` for non-error diagnostics.** The compiler strips both calls and their argument evaluation in release builds unless `HCGF_LOG_VERBOSE` or `HCGF_LOG` is defined.
- **Marshal external SDK callbacks to the main thread.** Call `UniTask.SwitchToMainThread()` before mutating HCGF state; `MainThreadGuard.Require()` throws on background threads in Editor and development builds.

## Tests

- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs) — `EventBus`, `GameStateMachine`, `CommandBus`, `CommandHistory`, `AsyncCommandQueue`, `Pool<T>`, `TimerService`, `OfflineRegenClock`.
- [FrameworkReliabilityTests.cs](../../Tests/Editor/FrameworkReliabilityTests.cs) — state entry/cleanup deadlines, faulted FSM handling, and pool rental generation safety.
- [SessionAndShutdownTests.cs](../../Tests/Editor/SessionAndShutdownTests.cs) — `ShutdownCoordinator` stop/drain ordering and retry semantics.
- [ModuleCompositionTests.cs](../../Tests/Editor/ModuleCompositionTests.cs) — `ModuleCatalog` capability declarations and cycle detection.
