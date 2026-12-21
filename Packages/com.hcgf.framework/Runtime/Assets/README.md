# HCGF.Assets

[简体中文](README.zh-CN.md)

Provides backend-agnostic async asset loading, ref-counted leases, serialized scene management, `GameObject` pooling, background tag preloading, and low-memory defense. The default backend targets YooAsset 2.3.x so game code never references YooAsset directly.

| | |
|---|---|
| Assembly | `HCGF.Assets` (namespace `HCGF.Assets`) |
| Depends on | `HCGF.Core`, `UniTask`, `VContainer`, `YooAsset` |
| Installed by | `AssetsInstaller` (full YooAsset stack) or `AssetServicesInstaller` (services only); required module `assets` in Create Game; `FrameworkLifetimeScope.InstallAssets` |

## When to use

Use `HCGF.Assets` for all runtime prefabs, configs, audio clips, and scenes. Synchronous `Resources` loading is disallowed because WebGL and mini-games stream bundles asynchronously.

## Setup

`FrameworkLifetimeScope.InstallAssets(builder, cfg.assets)` installs the stack automatically:

1. If `RegisterCustomAssetBackend` returns `false` (default), `AssetsInstaller` registers `IYooInitParametersFactory`, `YooAssetService` (`IAssetService`), and `YooSceneService` (`ISceneService`) with shutdown step `hcgf.scenes` (order `700`).
2. `AssetServicesInstaller` registers `AssetSettings`, `GameObjectPool` (`IGameObjectPool`, shutdown `800`), `MemoryPressureService` (`IMemoryPressureService`), `PreloadService` (`IPreloadService`, shutdown `850`), and `AssetsBootStep` (`BootOrder.Assets` = `100`).
3. In `FrameworkLifetimeScope`, low-memory callbacks automatically wire `GameObjectPool.TrimInactive()`, `IAudioService.ReleaseSfxCache()`, and `IPlatformService.TriggerGC`.

To substitute a custom `IAssetService` (prototypes or tests), override `RegisterCustomAssetBackend` to return `true`, or install `AssetServicesInstaller` directly after registering your `IAssetService` (and optional `ISceneService`).

`AssetSettings` resolves `AssetPlayMode` per target:

| Field | Default | Purpose |
|---|---|---|
| `editorPlayMode` | `EditorSimulate` | AssetDatabase simulation in the Unity Editor (no bundle build). |
| `appPlayMode` | `Offline` | `Offline` (StreamingAssets) or `Host` (built-in + CDN hot update). |
| `webPlayMode` | `Web` | CDN streaming for WebGL, WeChat, and Douyin mini-games. |
| `packageName` | `"DefaultPackage"` | YooAsset package name. |
| `downloadAllOnBootForApp` | `true` | In `Host` mode, downloads all changed bundles during boot. |
| `bootDownloadTags` | `[]` | Tags downloaded during boot (keep minimal for mini-games). |

For WeChat or Douyin mini-games, override `FrameworkLifetimeScope.CreateYooParametersFactory()` to return an `IYooInitParametersFactory` backed by YooAsset's MiniGame file system. See [Asset and YooAsset Guide](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ASSET_AND_YOOASSET_GUIDE.md).

## Usage

| Type | Purpose |
|---|---|
| `IAssetService` / `YooAssetService` | Async `LoadAsync<T>`, `InstantiateAsync`, `IsLocationValid`, `GetDownloadBytes`, `DownloadAsync`, and `UnloadUnusedAsync`. |
| `AssetLease<T>` | Ref-counted RAII handle returned by `LoadAsync<T>`. Dispose once done to release the bundle reference. |
| `AssetReleaseOnDestroy` | Component added by `InstantiateAsync` to dispose the prefab lease when the instance is destroyed. |
| `ISceneService` / `YooSceneService` | Serialized `LoadSceneAsync` (`Single` / `Additive`), `UnloadSceneAsync`, and `ShutdownAsync` with unused-asset cleanup. |
| `IGameObjectPool` / `GameObjectPool` | Prefab pool with 2.5 ms/frame `PrewarmAsync`, synchronous `TrySpawn`/`TryRent` once loaded, `TrimInactive`, and `IPoolable` hooks. |
| `GameObjectRental` / `IGameObjectRentalOwner` | Generation-bound value token from `RentAsync`/`TryRent`; prevents stale callbacks from returning a re-rented instance. |
| `IPreloadService` / `PreloadService` | Background tag downloader (`EnqueueTags`, `Pause`, `Resume`). |
| `IMemoryPressureService` / `IMemoryReleasable` | Responds to `Application.lowMemory` and `MemoryWarningEvent`, notifies responders, unloads unused assets, and triggers GC. |

```csharp
// Scoped asset load: lease is released even on exception
using (var lease = await _assets.LoadAsync<TextAsset>("Config/levels", ct))
{
    Parse(lease.Asset.text);
}

// Prewarm across frames (2.5 ms/frame budget), rent with generation guard, and pause background downloads
await _pool.PrewarmAsync("VFX/HitSpark", 24, ct);
var rental = await _pool.RentAsync("VFX/HitSpark", pos, Quaternion.identity, cancellationToken: ct);
rental.TryReturn(); // safe even if called after a later rental

_preload.Pause(); // pause in combat; call _preload.Resume() in lobby
```

## Rules

- Always dispose every `AssetLease<T>` returned by `LoadAsync<T>`; leaking leases pins asset bundles in memory. Repeated `Dispose()` is safe, but reading `Asset` after disposal throws `ObjectDisposedException`.
- Use `RentAsync`/`TryRent` with `GameObjectRental.TryReturn()` (or `Dispose()`) for delayed or async returns. Use `Despawn` only for immediate synchronous returns because it cannot detect stale callbacks.
- Never call `Clear` or `ClearAll` while pooled instances are active (throws `InvalidOperationException`), and never return an instance to a pool that does not own it.
- Never run DI injection on high-frequency pooled entities; initialize them via `IPoolable` or explicit methods.
- Custom `IGameObjectRentalOwner` implementations must validate ownership, active state, and generation atomically and never reuse a generation on the same instance.
- Never load a duplicate scene location without unloading it first. For `Additive` loads, cancellation finishes and unloads the scene before throwing; for `Single` loads, cancellation is checked before starting and cannot undo a committed load.
- Always await `ISceneService.ShutdownAsync()` before disposing the asset backend (registered automatically by `AssetsInstaller`; custom scene services must register their own shutdown step).

## Tests

- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs): pool reuse, `PreloadService` retry and deduplication, `MemoryPressureService` unload and GC order.
- [FrameworkReliabilityTests.cs](../../Tests/Editor/FrameworkReliabilityTests.cs): scene serialization, cancellation and shutdown; `GameObjectRental` generation guards; pool disposal and clear during loads.
- [YooSceneLifecycleTests.cs](../../Tests/PlayMode/YooSceneLifecycleTests.cs): PlayMode canceled scene unload, reload, and shutdown.
