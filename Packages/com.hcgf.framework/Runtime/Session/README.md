# HCGF.Session

[简体中文](README.zh-CN.md)

Session manages the active player identity (`SaveScope`) and monotonic session generation so saves stay isolated per game, platform, and owner, and stale async callbacks are rejected after an account switch or shutdown.

| | |
|---|---|
| Assembly | `HCGF.Session` (namespace `HCGF.Session`; core contracts in `HCGF.Core.Identity`) |
| Depends on | `HCGF.Core`, `UniTask`, `VContainer`; requires `IKeyValueStorage` (uses `ISaveSnapshotStore` when registered) |
| Installed by | `SessionInstaller` (module ID `hcgf.session`; installed automatically by `FrameworkLifetimeScope`) |

## When to use

Required whenever you use [HCGF.Save](../Save/README.md) or any async workflow (ads, purchases, cloud sync, network requests) that must verify the player identity has not changed before applying results.

## Setup

In `FrameworkLifetimeScope`, `SessionSettings` is derived automatically from `SessionGameId` and `SessionPlatformId(platform.Kind)` and installed via `SessionInstaller.InstallWithRegisteredSettings(builder)`.

In `MinimalFrameworkLifetimeScope`, register `IKeyValueStorage` (and optionally `ISaveSnapshotStore`), then install `SessionInstaller`:

```csharp
new SessionInstaller(new SessionSettings("com.studio.mygame", "Android")).Install(builder);
```

`SessionInstaller` registers:

- `PlayerSession` as itself, `IPlayerSession`, and `IPlayerSessionController`
- `SessionBootStep` at `Order = BootOrder.Platform + 10` (`10`)
- `ShutdownStep("hcgf.session", 600, ...)`

Set `FrameworkSettings.gameId` once before launch (the starter defaults to `"hcgf.sample"`). Mini-games can have an empty `Application.identifier`, so never rely on it as the storage namespace.

## Usage

A **save scope** (`SaveScope`) is the immutable triple `(GameId, PlatformId, OwnerId)` hashed with SHA-256 into `StorageId`. Each platform (`Editor`, `Android`, `iOS`, `WebGL`, `WeChatMiniGame`, `DouyinMiniGame`) has its own namespace and does not share accounts automatically.

A **session snapshot** (`PlayerSessionSnapshot`) pairs the current `SaveScope` with a runtime `Generation` counter, `IsAuthenticated`, and `PlayerSessionState` (`Uninitialized`, `Ready`, `Transitioning`, `RecoveryRequired`, `Stopped`).

| Type | Namespace | Purpose |
|---|---|---|
| `IPlayerSession` | `HCGF.Core.Identity` | Read-only game contract exposing `Current` and `IsCurrent(captured)`. |
| `IPlayerSessionController` | `HCGF.Core.Identity` | Coordinator SPI exposing `BeginTransition()` and `CompleteTransition(...)`. |
| `SaveScope` | `HCGF.Core.Identity` | Validated `(GameId, PlatformId, OwnerId)` identity with deterministic `StorageId`. |
| `PlayerSessionSnapshot` | `HCGF.Core.Identity` | Immutable point-in-time session state; `IsReady` requires `State == Ready` and a valid `Scope`. |
| `PlayerSession` | `HCGF.Session` | Local guest identity initialization, persistence confirmation, transition fencing, and shutdown. |
| `SessionSettings` | `HCGF.Session` | Validated `GameId` and `PlatformId` configuration for `PlayerSession`. |
| `SessionInstaller` / `SessionBootStep` | `HCGF.Session` | DI registration and boot-time `InitializeLocal()` step. |

```csharp
// Capture the session snapshot before starting async work
var owner = _session.Current;
if (!owner.IsReady) return;

var response = await _api.FetchProfileAsync(ct);

// Reject stale callbacks if an account switch or shutdown occurred in flight
if (!_session.IsCurrent(owner)) return;
ApplyProfile(response);
```

## Rules

- **Never use `Generation` or temporary auth codes as storage keys.** `Generation` is a runtime-only fencing counter; persist under `SaveScope`.
- **Capture `IPlayerSession.Current` before every async boundary.** Call `IsCurrent(captured)` before applying results; a transition immediately invalidates prior snapshots.
- **Do not call `BeginTransition` or `CompleteTransition` from presenters.** Only account/migration coordinators drive `IPlayerSessionController`. For login and guest-to-account migration, use [HCGF.Cloud](../Cloud/README.md).
- **Never ignore `RecoveryRequired`.** `InitializeLocal()` creates a `"guest:<guid>"` identity once and requires confirmed persistence (via `ISaveSnapshotStore` when available, otherwise `IKeyValueStorage.Flush()`) before entering `Ready`. A corrupt stored ID or unconfirmed write enters `RecoveryRequired` and retains the same candidate ID for retry rather than creating a new owner.
- **Let shutdown order drain Save before stopping Session.** During orderly shutdown, `StopTransitions()` blocks new transitions while Save (`650`) drains for the active owner, then `Stop()` runs at order `600`. Calling `PlayerSession.Stop()` directly invalidates `IsCurrent` immediately.
- **Keep `GameId` and `PlatformId` stable.** Both components must be 1–256 nonblank characters; changing them moves players to a different `StorageId`.

## Tests

- [SessionAndShutdownTests.cs](../../Tests/Editor/SessionAndShutdownTests.cs) — guest identity persistence, `RecoveryRequired` handling, generation fencing, transition guards, and shutdown order.
- [AccountSessionTests.cs](../../Tests/Editor/AccountSessionTests.cs) — authenticated transitions coordinated by [HCGF.Cloud](../Cloud/README.md).
