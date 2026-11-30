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
