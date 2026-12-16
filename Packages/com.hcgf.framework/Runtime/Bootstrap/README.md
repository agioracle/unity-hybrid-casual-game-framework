# HCGF.Bootstrap

English | [简体中文](README.zh-CN.md)

`HCGF.Bootstrap` depends only on Core, UniTask and VContainer. `MinimalFrameworkLifetimeScope` installs Core and the pipeline; games explicitly install optional modules and register `IGameEntry` in `ConfigureGame`, without a full settings asset. `BootSettings` contains only retry policy.

`BootPipeline` executes registered `IBootStep`s in Order, publishes weighted progress synchronously, retries declared retryable steps and calls `IGameEntry`. It does not reference platform, UI or full presets.

`Preset/` contains `HCGF.Bootstrap.Preset`, providing the convenient `FrameworkLifetimeScope` and `FrameworkSettings` full composition. Existing games keep overriding `ConfigureGame`. Their namespaces, script GUIDs and serialized settings fields are preserved; consumer asmdefs must add `HCGF.Bootstrap.Preset`. Direct BootPipeline callers now use `(steps, bus, new BootSettings(retries, delay), entry)`. This adjustment preceded contract 1.0; subsequent changes follow the frozen compatibility policy.

The full preset explicitly registers UI's `SafeAreaBootStep`, binding safe area after platform initialization (Order 1) and removing only its own binding on Dispose. Minimal compositions may register the bridge or use UI's Screen.safeArea default.

Physical trimming removes Preset, unused implementations and their Editor/Tests/sample references; retain Core and base Bootstrap. Full Editor tools still depend on the full preset and are excluded from the minimal composition. Sessions, installed-capability validation and shutdown coordination are available; account/cloud migration is an optional installation. Custom async owners must register their own shutdown steps.

## Normal scope replacement

Await `scope.ShutdownAsync(waitCancellation)`; it drains boot, FSM, popup queue, UI, audio, preload, pool and default scenes before disposing the container and destroying its root. Cancellation only ends the caller wait. Call again to continue waiting or retry failed cleanup. Do not destroy the root while drain is pending. Custom async owners must register a shutdown step in their installer. Abrupt process termination requires persisted recovery. Optional cloud, account, migration and purchase installers register their owned shutdown work; legacy raw-KV cloud adapters cannot bypass the snapshot coordinator.

Boot progress reaching Ready marks completion of the steps. Wait for `GameEntryCompletedEvent` when the first screen matters. An exception from the awaited entry publishes `BootFailedEvent` with step `IGameEntry` and propagates to the caller. Custom presets can reuse `SessionPlatformId` to preserve platform storage namespaces.

The preset scope defaults `SessionGameId` to `Settings.gameId`. Override it only for an isolated environment such as the sample Editor sandbox. Keep the production identity stable.
