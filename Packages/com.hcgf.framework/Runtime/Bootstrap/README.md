# HCGF.Bootstrap

[简体中文](README.zh-CN.md)

Bootstrap provides the root VContainer `LifetimeScope`, the ordered async `BootPipeline`, and the optional full-framework preset (`FrameworkLifetimeScope` + `FrameworkSettings`) that wires all built-in modules for `Boot.unity`.

| | |
|---|---|
| Assemblies | `HCGF.Bootstrap` (minimal core + boot) and `HCGF.Bootstrap.Preset` (full module preset, under `Preset/`); both use namespace `HCGF.Bootstrap` |
| Depends on | `HCGF.Bootstrap`: `HCGF.Core`, `UniTask`, `VContainer`. `HCGF.Bootstrap.Preset`: adds `HCGF.Session`, `HCGF.Network`, `HCGF.Assets`, `HCGF.Save`, `HCGF.Config`, `HCGF.Audio`, `HCGF.UI`, `HCGF.Platform`, `HCGF.Platform.WeChat`, `HCGF.Platform.Douyin` |
| Installed by | Attach your subclass of `FrameworkLifetimeScope` or `MinimalFrameworkLifetimeScope` to the root GameObject in `Boot.unity` |

## When to use

- **Use `FrameworkLifetimeScope` (`HCGF.Bootstrap.Preset`)** for standard games, Samples, and projects created by **HCGF → Create Game**.
- **Use `MinimalFrameworkLifetimeScope` (`HCGF.Bootstrap` only)** when physically trimming unused framework assemblies or composing every optional module manually without a `FrameworkSettings` asset.

## Setup

### Full preset (`FrameworkLifetimeScope`)

1. Reference `HCGF.Bootstrap.Preset` in `Game.Bootstrap.asmdef`.
2. Create a `FrameworkSettings` asset via **Assets → Create → HCGF/Framework Settings** and assign it to the scope's `settings` field. Set `gameId` once before launch (default `"hcgf.sample"`).
3. Subclass `FrameworkLifetimeScope`, override `ConfigureGame(IContainerBuilder)`, and register exactly one `IGameEntry`.

`FrameworkLifetimeScope.InstallFrameworkModules` installs `PlatformInstaller` (plus `WeChatPlatformInstaller` or `DouyinPlatformInstaller` when the matching SDK define is active), `SessionInstaller`, `NetworkInstaller`, `AssetsInstaller`, `ConfigInstaller` (via `InstallConfiguration`), `SaveInstaller`, `AudioInstaller`, `UIInstaller`, `SafeAreaBootStep`, and default low-memory responders (`IGameObjectPool.TrimInactive`, `IAudioService.ReleaseSfxCache`, `IPlatformService.TriggerGC`).

Customizable hooks on `FrameworkLifetimeScope`:

| Hook | Purpose |
|---|---|
| `ConfigureGame(builder)` | Required. Register game kits, states, models, windows, and `IGameEntry`. |
| `InstallFrameworkModules(builder)` | Override to customize the set of framework installers (used by Create Game's `GameLifetimeScope`). |
| `InstallConfiguration(builder)` | Defaults to `ConfigInstaller`. Override to split `LocalConfigInstaller` / `RemoteConfigInstaller` (as in `Samples`). |
| `RegisterCustomAssetBackend(builder, assetSettings)` | Return `true` after registering a custom `IAssetService` while retaining standard pool, preload, and memory-pressure services. |
| `CreateYooParametersFactory()` | Override to supply custom YooAsset init parameters (e.g. mini-game file system). |
| `SessionGameId` | Defaults to `Settings.gameId`. Override only for isolated sandboxes (e.g. Editor preview). |
| `BootConfiguration` | Override `BootSettings` (`MaxStepRetries`, `RetryDelaySeconds`). |

Per-platform target copies may attach an internal `PlatformSettingsOverride` asset to override frame rate, API URL, CDN URLs, and ad placements without altering `gameId` or save policy.

### Minimal scope (`MinimalFrameworkLifetimeScope`)

Reference only `HCGF.Bootstrap` and `HCGF.Core`. `MinimalFrameworkLifetimeScope` installs `CoreInstaller`, `BootSettings`, `BootPipeline`, and `ShutdownStep("hcgf.boot", 1100, ...)`. Override `InstallFrameworkModules` or `ConfigureGame` to install only the modules you need, including `SafeAreaBootStep` if required.

## Usage

| Type | Purpose |
|---|---|
| `MinimalFrameworkLifetimeScope` | Base `LifetimeScope` (`DontDestroyOnLoad`, sealed `Configure`, `ShutdownAsync`, module validation, `IGameEntry` check). |
| `FrameworkLifetimeScope` | Preset subclass of `MinimalFrameworkLifetimeScope` backed by `FrameworkSettings`. |
| `FrameworkSettings` | ScriptableObject holding `gameId`, per-module settings (`platform`, `network`, `assets`, `ui`, `save`), and boot retry policy (`maxStepRetries = 2`, `retryDelaySeconds = 1.0f`). |
| `BootPipeline` | `IAsyncStartable` entry point that runs registered `IBootStep`s in ascending `Order`, publishes progress/failure events, and invokes `IGameEntry`. |
| `BootSettings` | Standalone retry policy (`MaxStepRetries`, `RetryDelaySeconds`) with no preset dependency. |
| `IBootStep` / `BootOrder` | Ordered startup step contract (`HCGF.Core.Lifecycle`). |
| `IGameEntry` | Game startup hook invoked after all boot steps succeed (`HCGF.Core.Lifecycle`). |

### Boot order

`BootPipeline` sorts all registered `IBootStep` instances by ascending `Order` (preserving registration order for ties):

| `BootOrder` constant | Value | Built-in steps |
|---|---|---|
| `BootOrder.Platform` | `0` | `PlatformBootStep` (`0`), `AdsBootStep` (`1`), `SafeAreaBootStep` (`1`), `SessionBootStep` (`10`), `AccountMigrationBootStep` (`20`) |
| `BootOrder.Assets` | `100` | `AssetsBootStep` (`100`) |
| `BootOrder.Config` | `200` | `ConfigBootStep` (`200`), `RemoteConfigBootStep` (`201`) |
| `BootOrder.Save` | `300` | `SaveBootStep` (`300`) |
| `BootOrder.Services` | `400` | Game/template service initialization |
| `BootOrder.Game` | `1000` | Game-specific boot steps |

After all steps succeed, `BootPipeline` publishes `BootProgressEvent(1f, "Ready")`, awaits `IGameEntry.OnBootCompletedAsync(ct)`, and publishes `GameEntryCompletedEvent`. If a step exhausts retries or `IGameEntry` throws, it publishes `BootFailedEvent` and propagates the exception.

```csharp
public sealed class GameLifetimeScope : FrameworkLifetimeScope
{
    protected override void ConfigureGame(IContainerBuilder builder)
    {
        builder.RegisterState<HomeState>();
        builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
    }
}

[UnityEngine.Scripting.Preserve]
public sealed class GameEntry : IGameEntry
{
    private readonly IGameStateMachine _fsm;

    [UnityEngine.Scripting.Preserve]
    public GameEntry(IGameStateMachine fsm) => _fsm = fsm;

    public UniTask OnBootCompletedAsync(CancellationToken ct)
        => _fsm.ChangeStateAsync<HomeState>(ct);
}
```

### Replacing or shutting down a scope

Await `scope.ShutdownAsync(waitCancellation)` before destroying the root GameObject. `IShutdownCoordinator` stops producers and drains boot (`1100`), ads, purchases, FSM, cloud, UI, preloads, pools, scenes, save (`650`), and session (`600`) in descending order, then disposes the container.

## Rules

- **Override `ConfigureGame`, never `Configure`.** `Configure` is `sealed` to guarantee `CoreInstaller`, `ValidateModules()`, `IGameEntry` verification, and `BootPipeline` registration always run.
- **Register exactly one `IGameEntry`.** Omitting it throws `InvalidOperationException` when the container builds.
- **Provide valid `IBootStep` metadata.** `Description` must be non-empty, `Weight` must be finite and positive, and duplicate step instances are rejected.
- **Only mark transient steps `Retryable`.** `BootPipeline` retries only when `step.Retryable` is `true`, using linear backoff (`RetryDelaySeconds * attempt`, up to `MaxStepRetries`).
- **Wait for `GameEntryCompletedEvent`, not `"Ready"`.** `BootProgressEvent(1f, "Ready")` fires before `IGameEntry.OnBootCompletedAsync` finishes opening the first screen.
- **Keep the root alive if `ShutdownAsync` wait is cancelled.** Cancellation ends the caller's wait only; call `ShutdownAsync` again to resume waiting or retry failed drains.
- **Never change production `FrameworkSettings.gameId` without migration.** Changing `gameId` moves players to a new save namespace.
- **Trim physically with `MinimalFrameworkLifetimeScope`.** When removing `HCGF.Bootstrap.Preset` and unused modules, also remove dependent preset editor tools, tests, and sample code.

## Tests

- [BootContractTests.cs](../../Tests/Editor/BootContractTests.cs) — step ordering, weighted progress, retry backoff, `GameEntryCompletedEvent`, and `BootFailedEvent`.
- [MinimalBootTests.cs](../../Tests/Minimal/MinimalBootTests.cs) — booting `MinimalFrameworkLifetimeScope` without `HCGF.Bootstrap.Preset`.
