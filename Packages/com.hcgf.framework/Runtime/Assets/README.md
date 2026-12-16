# HCGF.Assets

English | [简体中文](README.zh-CN.md)

Reference-counted asset loading, scene management, GameObject pooling, background preloading, and low-memory defense built over **YooAsset 2.3.x**.

## Key Components

- **`IAssetService` / `YooAssetService`**:
  - Supports `EditorSimulate`, `Offline` (StreamingAssets), `Host` (App CDN hot-update), and `Web` (WeChat / Douyin CDN streaming).
  - Returns RAII `AssetLease<T>` handles (`using var lease = await _assets.LoadAsync<TextAsset>(loc);`) and attaches `AssetReleaseOnDestroy` on instantiated prefabs.
- **`ISceneService` / `YooSceneService`**: Async single/additive scene loading with automatic `UnloadUnusedAsync()` cleanup.
- **`IGameObjectPool` / `GameObjectPool`**: Registered as `Lifetime.Singleton` with explicit `PrewarmAsync` / `TrimInactive` lifecycle control; `PrewarmAsync` uses a `2.5 ms/frame` budget to avoid WebGL frame hitches.
- **`IMemoryPressureService` / `MemoryPressureService`**: Listens to `Application.lowMemory` and `MemoryWarningEvent` (e.g. `WX.OnMemoryWarning`) to shed caches and prevent iOS mini-game Jetsam OOM crashes.
- **`IPreloadService` / `PreloadService`**: Background YooAsset tag pre-downloader with `Pause()` / `Resume()` during active gameplay.
- **`IYooInitParametersFactory`**: Override in `FrameworkLifetimeScope.CreateYooParametersFactory()` to plug in YooAsset's WeChat/Douyin MiniGame FileSystem.

## Quick Usage

```csharp
// Prewarm gameplay VFX across frames (2.5ms budget)
await _pool.PrewarmAsync("VFX/HitSpark", 24, ct);

// Pause background downloads during combat, resume in lobby
_preload.Pause();
```

## Lifecycle boundaries (pre-release revision)

Pool disposal cancels pending waiters, rejects new work, destroys owned active/inactive instances and releases late prefab leases. `Clear` rejects active rentals; foreign returns throw. Prefab leases remain retained until owned instances are destroyed. Use `RentAsync` / `TryRent` and capture the returned `GameObjectRental` for delayed returns. `TryReturn()` rejects copied/already-returned or stale generations without returning a newer rental. Raw-object `Despawn` remains a synchronous local convenience and cannot detect stale callbacks.

Scene topology changes are serialized. Duplicate owned locations are rejected. A canceled Additive load is drained and unloaded before reporting cancellation; failed unload retains its handle for retry. Single loads check cancellation before starting and report actual completion once started. Await `ISceneService.ShutdownAsync()` before releasing its asset backend during normal scope replacement. It stops new loads and drains owned scenes; failed unloads can be retried. Unity cannot unload the last active scene: establish a replacement scene when needed. The default AssetsInstaller participates in root shutdown; custom backends must register their own steps; synchronous `Dispose` alone is not a drainage guarantee.

These are pre-release API/SPI additions: custom `IGameObjectPool` and `ISceneService` implementations must adapt. The API compatibility baseline has not yet been frozen.

## Custom pool ownership

Custom pools issue `GameObjectRental` through `IGameObjectRentalOwner`. The owner must validate pool, instance, active state and generation atomically; only the first return succeeds. Never reuse a generation for the same instance. Delayed callbacks retain the original rental. `AssetLease.Asset` throws after disposal; disposal remains idempotent.

Verify this trimmed configuration with `python3 Tools/verification/verify_combinations.py --case custom-assets`. Register `IAssetService`, optionally provide `ISceneService`, then use `AssetServicesInstaller` for pooling, preload and memory management. Full projects keep `AssetsInstaller`.
