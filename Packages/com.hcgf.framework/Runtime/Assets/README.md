# HCGF.Assets

[简体中文](README.zh-CN.md)

Use `IAssetService` for assets and `ISceneService` for scenes. The default implementations use YooAsset 2.3.x.

## Select the backend

`YooAssetService` supports `EditorSimulate`, `Offline` with StreamingAssets, `Host` with app CDN updates and `Web` for WeChat or Douyin streaming. Override `FrameworkLifetimeScope.CreateYooParametersFactory()` to provide an `IYooInitParametersFactory` for a mini-game file system.

Use `AssetsInstaller` for the full configuration. For a custom backend, register `IAssetService` first. Add `ISceneService` if the game needs scenes. Install `AssetServicesInstaller` for pooling, preloading and memory management. Test this combination with `python3 Tools/verification/verify_combinations.py --case custom-assets`.

## Manage resource lifetimes

- `LoadAsync` returns an `AssetLease<T>`. Keep the lease until the last read. For example, use `using var lease = await _assets.LoadAsync<TextAsset>(loc);` for a local read. Repeated disposal is safe. Reading `AssetLease.Asset` after disposal throws. Instantiated prefabs use `AssetReleaseOnDestroy`.
- `IPreloadService` and `PreloadService` download bundles by tag. Call `Pause()` during combat and `Resume()` in the lobby.
- `IMemoryPressureService` and `MemoryPressureService` respond to `Application.lowMemory` and `MemoryWarningEvent`, including warnings from `WX.OnMemoryWarning`. Releasing caches reduces the risk of iOS terminating the process.

## Rent and return objects

`GameObjectPool` implements `IGameObjectPool` as a singleton. `PrewarmAsync` uses a budget of 2.5 ms per frame. Use `TrimInactive` to remove idle instances.

```csharp
// Prewarm gameplay VFX across frames (2.5ms budget)
await _pool.PrewarmAsync("VFX/HitSpark", 24, ct);

// Pause background downloads during combat, resume in lobby
_preload.Pause();
```

For a delayed return, retain the `GameObjectRental` from `RentAsync` or `TryRent`. Only the first `TryReturn()` for the active generation succeeds. A stale copy cannot release a later rental. Use `Despawn` only for synchronous local returns because it cannot detect stale callbacks.

Custom pools must implement `IGameObjectRentalOwner`. Check the pool, instance, active state and generation in one atomic operation. Never reuse a generation for the same instance. `Clear` rejects active rentals. Returning an object to a foreign pool throws.

Disposal cancels waiters and rejects new work. The pool destroys all its active and idle instances before releasing their prefab leases. It also releases leases that arrive late.

## Change scenes and shut down

`YooSceneService` serializes scene changes and rejects duplicate locations. It uses `UnloadUnusedAsync()` for cleanup.

- For `Additive`, the service finishes a canceled load and unloads the scene before reporting cancellation. A failed unload retains its handle for retry.
- For `Single`, the service checks cancellation before starting. After the load starts, it reports the actual result. Unity requires a replacement before it can unload the last active scene.
- Await `ISceneService.ShutdownAsync()` before releasing the backend. This blocks new loads and drains owned scenes. Retry failed unloads. The default installer registers this step. Custom backends must register their own steps. Synchronous `Dispose` alone cannot guarantee completion.
