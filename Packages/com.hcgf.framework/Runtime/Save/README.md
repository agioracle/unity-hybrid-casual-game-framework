# HCGF.Save

English | [简体中文](README.zh-CN.md)

Dirty-tracking persistence orchestrator with schema migration and release-build HMAC-SHA256 integrity protection.

## Key Components

- **`SaveableModel<TData>`**: Base class for persistent MVP Models. Tracks `IsDirty` so unchanged models never trigger costly synchronous storage bridge calls on WeChat/Douyin, rotates previous valid payloads into a `.bak` backup slot before overwriting, and provides `Migrate(TData)`, `OnLoaded()`, and `OnBeforeSave()` hooks.
- **`ISaveService` / `SaveService`**: Enforces non-empty, globally unique `SaveKey` registration across models (preventing copy-paste key collisions from silently overwriting another model's save), loads all registered `ISaveable` models during `SaveBootStep`, flushes dirty models periodically (`SaveSettings.autoSaveInterval`), and flushes immediately on `AppPauseEvent` (`OnApplicationPause` / `WX.OnHide` / `TT.OnHide`) and `AppQuitEvent`.
- **`IntegritySerializer`**: Decorator over `ISerializer` adding HMAC-SHA256 signing + optional XOR/Base64 obfuscation. Automatically enabled in non-Editor builds (`SaveSettings.enableIntegrityInRelease = true`) while still accepting legacy plaintext JSON during migration. Pre-build validation warns if `SaveSettings.integritySalt` is left at `SaveSettings.DefaultIntegritySalt` in Release builds.
- **`ICloudSaveSync`**: End-to-end cloud-save synchronization contract (defaults to `NullCloudSaveSync`): automatically pulls into `IKeyValueStorage` during `SaveBootStep` before `LoadAll()`, and coalesces non-blocking async pushes after dirty flushes.

## Quick Usage

```csharp
// Register a persistent model in ConfigureGame()
builder.RegisterSaveable<MyProgressModel>();
```
