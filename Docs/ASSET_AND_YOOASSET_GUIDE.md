# Assets, Pools, Scenes, and YooAsset

[简体中文](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)

This guide explains how HCGF resolves asset addresses, manages asset leases and object pools, loads gameplay scenes, and migrates a starter game from a local asset backend to YooAsset 2.3.x.

## Asset backends

Game code depends only on `HCGF.Assets.IAssetService` and `HCGF.Assets.ISceneService`—never directly on YooAsset APIs. Before configuring bundles or collectors, check `GameLifetimeScope.RegisterCustomAssetBackend(IContainerBuilder, AssetSettings)` in `Assets/Game/Bootstrap/GameLifetimeScope.cs`:

- **Starter game (`LocalAssets`):** `RegisterCustomAssetBackend` registers `LocalAssets` and returns `true`. It builds `UI/Startup` from the serialized `uiFont` and resolves config `TextAsset`s from `ConfigManifest.ResolveByLocation`. Follow [FEATURE_COOKBOOK.md](FEATURE_COOKBOOK.md) to register additional local prefabs.
- **Samples (`SampleAssetService`):** [Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) binds serialized `(address, prefab)` pairs in `Boot.unity` alongside `ConfigManifest`. Direct references on `Boot.unity` pull their dependencies into the initial player build.
- **YooAsset default path:** returning `false` (or removing the override) lets `AssetsInstaller` register `YooAssetService`, `YooSceneService`, `IYooInitParametersFactory`, and the `hcgf.scenes` shutdown step (`order = 700`).

Returning `true` from `RegisterCustomAssetBackend` still runs `AssetServicesInstaller`, which registers `GameObjectPool` (`IGameObjectPool`), `PreloadService` (`IPreloadService`), `MemoryPressureService`, `AssetsBootStep`, and the `hcgf.pool` (`800`) and `hcgf.preload` (`850`) shutdown steps. It skips `YooAssetService` and `YooSceneService`; a custom backend that loads gameplay scenes must register its own `ISceneService` and shutdown step.

New games include an empty `Assets/AssetBundleCollectorSetting.asset` and its `.meta`. Keep the pair together and configure collectors in the main game. All synced copies inherit the same GUID, so running the YooAsset scene test independently in each Editor does not create competing settings. The starter still uses `LocalAssets`. See [Troubleshooting](TROUBLESHOOTING.md) for older projects with conflicting GUIDs.

## Migrating to YooAsset

1. **Inventory addresses:** list every window address, `ConfigManifest` table location, scene address, and audio/VFX asset. Record the first frame each asset is needed and replace any runtime-generated starter view with a real prefab.
2. **Configure YooAsset 2.3.x collectors:** match `AssetSettings.packageName` (default `"DefaultPackage"`). Assign stable, unique addresses to directly loaded prefabs, scenes, and config `TextAsset`s. Let dependent textures, materials, and fonts be pulled by GUID—avoid collecting shared assets or atlases twice.
3. **Enable the default backend:** remove the `RegisterCustomAssetBackend` override (or return `false` without registering a custom `IAssetService`). Keep `InstallAssets(builder, cfg.assets)` in `InstallFrameworkModules`. Delete obsolete direct prefab references from `Boot.unity` only after all addresses and config bindings resolve through YooAsset.
4. **Configure `AssetSettings`:** inspect [AssetSettings.cs](../Packages/com.hcgf.framework/Runtime/Assets/AssetSettings.cs) in your `FrameworkSettings` preset (`Assets/Settings/FrameworkSettings_App.asset` or `FrameworkSettings_MiniGame.asset`).

| Field | Default | Purpose |
|---|---|---|
| `packageName` | `"DefaultPackage"` | YooAsset package name. |
| `editorPlayMode` | `EditorSimulate` | Play mode in the Unity Editor (`AssetDatabase` simulation). |
| `appPlayMode` | `Offline` | Native Android/iOS play mode (`Offline` = StreamingAssets, `Host` = built-in + CDN). |
| `webPlayMode` | `Web` | WebGL / mini-game play mode (CDN streaming + platform cache). |
| `hostServer` / `fallbackHostServer` | `""` in created presets (`"http://127.0.0.1/CDN"` in class defaults) | Primary and fallback CDN base URLs for `Host` and `Web` modes. |
| `downloadAllOnBootForApp` | `false` in created presets (`true` in class default) | When `true` in `Host` mode, downloads all changed bundles during Boot. |
| `bootDownloadTags` | `[]` | Tags downloaded during Boot. Keep minimal (first-screen only) on mini-games. |
| `maxConcurrentDownloads` | `8` (`6` in `FrameworkSettings_MiniGame`) | Parallel bundle download limit. |
| `downloadRetryCount` | `3` | Retry count per failed bundle download. |

5. **Mini-game file systems:** for WeChat or Douyin, override `FrameworkLifetimeScope.CreateYooParametersFactory()` to return an `IYooInitParametersFactory` using YooAsset's mini-game file system (`WechatFileSystemCreater` / `TiktokFileSystemCreater`). See [YooInitParametersFactory.cs](../Packages/com.hcgf.framework/Runtime/Assets/YooAsset/YooInitParametersFactory.cs).
6. **Verify play modes in order:** test `EditorSimulate` first, then `Offline` with built-in bundles, then `Host` or `Web` against deployed manifests and bundles. Release validation (`SettingsChecks.Resources`) requires `hostServer` (and any non-empty `fallbackHostServer`) to be a non-local `https://` URL without userinfo, query, or fragment when using `DefaultYooInitParametersFactory` in `Host` or `Web` mode. Clear the local cache before testing fresh downloads.

## Asset leases and downloads

All asset loads are asynchronous because synchronous bundle loading is unsupported on WebGL and mini-games.

- **`LoadAsync<T>` returns `AssetLease<T>`:** keep the lease alive until the last consumer finishes reading the asset. Disposing the lease releases the reference; accessing `lease.Asset` after disposal throws `ObjectDisposedException`.

```csharp
using var lease = await _assets.LoadAsync<UnityEngine.TextAsset>(location, ct);
string text = lease.Asset.text;
```

For long-lived assets (such as a `Sprite` assigned to a UI `Image`), store the `AssetLease<Sprite>` on the owner and dispose it only after clearing the reference.

- **`InstantiateAsync`:** attaches `AssetReleaseOnDestroy` to the spawned `GameObject` so the asset reference is released automatically when the instance is destroyed.
- **On-demand downloads:** check `_assets.GetDownloadBytes(tags)` before prompting the player, then inspect the `bool` returned by `_assets.DownloadAsync(tags, progress, ct)`. Handle missing content, network errors, fallback failure, and retries after partial downloads.
- **Preloading and memory:** use `IPreloadService` to download tagged bundles in the background (`Pause()` during gameplay, `Resume()` in menus). Call `_assets.UnloadUnusedAsync()` at scene transitions after releasing leases. `MemoryPressureService` listens to `Application.lowMemory` and `MemoryWarningEvent` to trim caches automatically.

## Object pooling (`IGameObjectPool`)

Use `IGameObjectPool` for high-frequency objects (projectiles, VFX, coins). Pooled objects do not use VContainer injection; initialize them explicitly or implement `IPoolable`.

- **Prewarm:** call `await _pool.PrewarmAsync(location, count, ct)` before bursts. Prewarming slices instantiation to a 2.5 ms per-frame budget.
- **Rent and return:** prefer `RentAsync` or synchronous `TryRent` (after prewarming) and dispose the returned `GameObjectRental` once. Each rental carries a monotonically increasing generation, so a stale callback cannot return an instance that was already rented to another caller. Use `Despawn(instance)` only for synchronous local returns.
- **Cleanup:** reset component state and event listeners on return. Call `TrimInactive()` under memory pressure to destroy idle instances and release their prefab leases. Only call `Clear(location)` when no instances of that location are active.

See [HCGF.Assets README](../Packages/com.hcgf.framework/Runtime/Assets/README.md) for custom `IGameObjectRentalOwner` rules.

## Scenes (`ISceneService`)

Keep **only** `Assets/Game/Scenes/Boot.unity` enabled in Unity's Build Settings. Load gameplay scenes through `ISceneService`:

```csharp
await _scenes.LoadSceneAsync("Scenes/Level01", LoadSceneMode.Additive, progress, ct);
// Later:
await _scenes.UnloadSceneAsync("Scenes/Level01");
```

- `YooSceneService` serializes scene transitions and rejects duplicate active locations.
- For `LoadSceneMode.Additive`, cancelling a load completes the load and unloads the scene before throwing; a failed unload retains its handle for retry.
- For `LoadSceneMode.Single`, cancellation is checked before starting; once loading starts, the actual result is reported.
- Shutdown awaits `ISceneService.ShutdownAsync()` before disposing the asset backend. Custom backends must register an equivalent `ShutdownStep`.

## Art budgets and validation

Run **HCGF → Validate Mini-Game Assets** (`MiniGameAssetValidator`) before every build. The same checks run automatically in `HcgfBuildPreprocessor` before player builds:

| Check | Rule | Result |
|---|---|---|
| `Assets/**/Resources/` | Forbidden for project assets; keep third-party SDK `Resources/` minimal. | Error (project) / Warning (third-party) |
| Build Settings scenes | Only `Boot.unity` enabled; no `/Features/` scenes. | Error |
| Texture Read/Write | Disable `Read/Write` unless CPU access is required. | Warning |
| Texture max size | Cap at `<= 2048` px (prefer `<= 1024` px for mini-games). | Warning |
| Audio compression | Compress `AudioClip`s longer than 2 s (ADPCM for SFX, Vorbis for BGM; avoid PCM). | Warning |

## Rules

- **Keep raw art, PSDs, and master audio outside `Assets/`** so Unity never imports or packages source files.
- **Never use `Resources/` folders** in game code because Unity packs all `Resources/` into the initial build, breaking the `< 4 MB` mini-game first-package budget.
- **Never cache heavy occasional windows:** set `CacheOnClose = false` on `UIWindowConfig` and verify memory stays flat across 10 open/close cycles.
- **Check font glyphs and safe areas on the smallest target device:** verify Chinese fallback fonts, license compliance, and `SafeAreaFitter` layout.
- **Test device delivery paths:** verify cold first load, warm start, CDN failure/fallback, cache upgrade, and rollback against the budgets in [PLATFORM_SDK_AND_RELEASE.md](PLATFORM_SDK_AND_RELEASE.md).
