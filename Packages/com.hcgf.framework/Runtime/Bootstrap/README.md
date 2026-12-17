# HCGF.Bootstrap

[简体中文](README.zh-CN.md)

Choose the scope that matches the modules in the game.

- `MinimalFrameworkLifetimeScope` installs Core and the boot pipeline. `HCGF.Bootstrap` requires only Core, UniTask and VContainer. Install optional modules explicitly. Register `IGameEntry` in `ConfigureGame`. You do not need a full settings asset.
- `Preset/` contains `FrameworkLifetimeScope` and `FrameworkSettings`. Add `HCGF.Bootstrap.Preset` to the consumer asmdef. Keep the existing namespaces, script GUIDs, serialized fields and `ConfigureGame` override.
- For physical trimming, keep Core and base Bootstrap. Remove Preset and unused implementations. Exclude dependent editor tools, tests and sample code. The full editor tools require the preset.

The full preset calls `InstallConfiguration` and uses `ConfigInstaller` to load tables and fetch remote values together. Samples overrides this hook with `LocalConfigInstaller` and `RemoteConfigInstaller` without fetching at startup. Create Game overrides `InstallFrameworkModules` and registers selected services through `InstallSelection`. Check the generated `SelectionInstaller.cs` before injecting configuration services.

## Boot order and identity

Construct `BootPipeline` with `(steps, bus, new BootSettings(retries, delay), entry)`. This signature predates the frozen 1.0 contract. `BootSettings` contains only the retry policy. The pipeline has no platform, UI or preset dependency.

1. The pipeline executes each registered `IBootStep` by `Order`. It reports weighted progress synchronously and retries only steps that permit retries.
2. The full preset installs `SafeAreaBootStep` at order 1 after platform initialization. It removes only its own binding on disposal. A minimal game can register this step or use `Screen.safeArea`.
3. `Ready` indicates that the steps finished. The pipeline then calls `IGameEntry`. Wait for `GameEntryCompletedEvent` before checking the first screen. An entry failure publishes `BootFailedEvent` for `IGameEntry` and propagates the exception.

Custom presets can reuse `SessionPlatformId` to keep storage namespaces stable. `SessionGameId` defaults to `Settings.gameId`. Override it only for isolated environments such as the sample editor sandbox. Never change the production identity without migration.

## Replace a scope

1. Await `scope.ShutdownAsync(waitCancellation)`. The coordinator drains boot, state transitions, popups, UI, audio, preloads, pools and default scenes. It then disposes the container and destroys the root.
2. Cancellation ends only the caller's wait. Keep the root alive until cleanup finishes. Call shutdown again to resume the wait or retry failed cleanup. A forced exit requires recovery from persistent data.

The framework supports sessions and checks the capabilities that the game installs. Cloud, account, migration and purchase installers register their own shutdown steps. Custom services with asynchronous work must do the same. Legacy cloud adapters cannot bypass snapshot coordination with raw key-value writes.
