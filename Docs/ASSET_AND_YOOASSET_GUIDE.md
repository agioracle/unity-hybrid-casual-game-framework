# From a resource address to a live object

[简体中文](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)

Before you configure a collector, check which backend `GameLifetimeScope.RegisterCustomAssetBackend` selects. The backend resolves each asset address. When you register a window, you associate a Presenter with an address. Check that the asset service can load the asset at that address.

## Choose the resource path

- [Starter LocalAssets](../Tools/creation/templates/Game/Bootstrap/LocalAssets.cs) constructs `UI/Startup` from a font and resolves table TextAssets from the manifest. Follow [the score example](FEATURE_COOKBOOK.md) to add a local prefab.
- [Samples](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) uses serialized address/prefab pairs. In Boot, check the exact address, expected View type, child references and font. Direct Boot references pull their dependencies into the player.
- Returning `true` after registering a custom backend retains pool, preload and memory services. It skips both default YooAsset and scene registrations. A custom backend needing gameplay scenes must supply its own `ISceneService` and shutdown handling.

## Migrate a game to YooAsset

1. Inventory window addresses, table constants, scene locations and optional audio. Record the first frame that needs each asset. Build real prefabs for any generated view that you keep.
2. Set up YooAsset 2.3.x collectors in the game. Match `AssetSettings.packageName`, default `DefaultPackage`. Use stable unique locations for loadable prefabs, scenes and table assets. Keep dependent textures, materials and fonts referenced by GUID. Avoid duplicate collection, including across shared atlases.
3. Replace the custom registration with the preset default path. Remove the override or return `false` without registering another backend. Keep `InstallAssets` and boot initialization. Remove obsolete direct Boot dependencies only after resolving all addresses and checking config bindings.
4. Inspect [AssetSettings](../Packages/com.hcgf.framework/Runtime/Assets/AssetSettings.cs). Test EditorSimulate first, then Offline with actual built-in content, or Host/Web with deployed manifests and bundles. Configure `hostServer` and `fallbackHostServer`, download tags, concurrency and retry policy. New presets leave CDN addresses and boot tags empty and disable full startup downloads. For the default Host/Web factory, release validation requires a non-local HTTPS origin and checks any fallback. Offline and local backends need no CDN. Clear the test cache and check the target package.
5. Keep only Boot enabled in Build Settings. Load other scenes via `ISceneService.LoadSceneAsync`. For additive scenes track the address and await `UnloadSceneAsync`. Check that cancellation and unload failures leave active dependencies intact.

## Manage ownership

A lease must outlive the last reader. This short-lived example reads text while the lease is valid. For a sprite displayed over many frames hold the lease until the image releases its reference.

```csharp
using var lease = await assets.LoadAsync<UnityEngine.TextAsset>(location, ct);
string text = lease.Asset.text;
```

`InstantiateAsync` ties instance lifetime to its release handling. Destroy the instance through its owner. For frequent objects use `IGameObjectPool`. Prewarm before bursts, prefer `RentAsync` or `TryRent`, and dispose the rental once. A stale generation cannot return the next renter's instance. Reset listeners and state between uses. Trim inactive objects under pressure.

Check `GetDownloadBytes` before prompting. Inspect the boolean from `DownloadAsync`. Handle missing content, network denial, failed fallback and a retry after partial download. Call `UnloadUnusedAsync` at a transition after releasing handles. Keep large windows uncached and inspect actual memory after ten open/close cycles.

## Art and delivery checks

Keep raw art and audio masters outside Assets. Avoid Resources. Disable texture Read/Write, cap textures at 2048 px and prefer 1024 px on mini-games. Compress clips longer than two seconds. Check licensing, missing Chinese glyphs, fallback fonts and safe-area clipping on the smallest screen.

Run **HCGF → Validate Mini-Game Assets**. Compare the final package and subpackages against the [delivery budget](PLATFORM_SDK_AND_RELEASE.md). Check first load, warm start, CDN failure, cache upgrade and rollback on the device.
