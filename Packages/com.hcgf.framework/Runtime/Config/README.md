# HCGF.Config

[简体中文](README.zh-CN.md)

Provides read-only game table loading (`IConfigService`), key-based localization (`ILocalizationService`), and remote parameter overrides (`IRemoteConfigService`). Independent installers let a game include only the configuration services it uses.

| | |
|---|---|
| Assembly | `HCGF.Config` (namespace `HCGF.Config`) + `HCGF.Config.Remote` (pure C#, `noEngineReferences: true`) |
| Depends on | `HCGF.Config.Remote`, `HCGF.Core`, `HCGF.Assets`, `UniTask`, `VContainer` |
| Installed by | `TableInstaller` (`tables`), `LocalizationInstaller` (`localization`), `RemoteConfigInstaller` (`remote`), `LocalConfigInstaller`, or legacy `ConfigInstaller` (`FrameworkLifetimeScope.InstallConfiguration`) |

## When to use

Use `IConfigService` for authored JSON or Luban binary design tables, `ILocalizationService` for runtime language switching, and `IRemoteConfigService` for remote A/B parameters and feature flags. See [Config Pipeline](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.md) for authoring and export workflows.

## Setup

Choose the installers that match your game's composition:

| Installer | Module ID | Registers | Boot step |
|---|---|---|---|
| `TableInstaller` | `hcgf.tables` | `IConfigService` | `LocalConfigBootStep` (`BootOrder.Config` = `200`) |
| `LocalizationInstaller` | `hcgf.localization` | `ILocalizationService` | None |
| `LocalConfigInstaller` | `hcgf.config` | `IConfigService`, `ILocalizationService` | `LocalConfigBootStep` (`200`) |
| `RemoteConfigInstaller(provider, fetchOnBoot)` | `hcgf.remote-config` | `IRemoteConfigService` | Optional `RemoteConfigBootStep` (`201`) when `fetchOnBoot: true` |
| `ConfigInstaller` (compatibility preset) | `hcgf.config` | All three services | `ConfigBootStep` (`200`, awaits local load and remote fetch concurrently) |

`FrameworkLifetimeScope.InstallConfiguration` defaults to `ConfigInstaller`. Override it to compose `LocalConfigInstaller` (or `TableInstaller` + `LocalizationInstaller`) and `RemoteConfigInstaller` independently without duplicate registration.

Remote fetch policy:

- `new RemoteConfigInstaller()` performs no network fetch. The built-in `RemoteConfigService.FetchAsync` only sets `IsFetched = true` and has no persistent cache.
- For optional live refresh, fetch and validate values with your own transport and call `ApplyOverrides`. Keep prior overrides or lookup defaults on failure.
- For a required boot fetch, install `new RemoteConfigInstaller(provider, fetchOnBoot: true)`. The caller owns provider lifetime and timeouts, and `RemoteConfigBootStep` runs after local tables, retries under boot policy, and blocks game entry on final failure.

## Usage

| Type | Purpose |
|---|---|
| `IConfigService` / `ConfigService` | Loads registered `TextAsset` tables sequentially, disposes each `AssetLease<TextAsset>` immediately, runs `IConfigReferenceValidator`, and publishes the whole batch atomically. |
| `IConfigReferenceValidator` | Optional synchronous cross-table validation hook run against the staged batch before publication. |
| `ILocalizationService` / `LocalizationService` | Dictionary lookup with `Get(key)` and `Format(key, args)` (invariant culture), `"en"` fallback, persistence (`hcgf.loc.lang`), and `LanguageChangedEvent`. |
| `IRemoteConfigService` / `RemoteConfigService` | Typed lookups (`GetString`, `GetInt`, `GetFloat`, `GetBool`) with defaults over staged overrides (`RemoteValues` in `HCGF.Config.Remote`). |

```csharp
// Register a table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read after boot
var levels = _config.Get<LevelTable>();
var cooldown = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
var title = _localization.Format("ui.level_title", 3);
```

## Rules

- Register each config table type once before loading starts; loading freezes registration. Call `ConfigService.Replace<T>` only before the first load to override a registration intentionally.
- Never call `LoadAllAsync` concurrently (throws `InvalidOperationException`). On failure or cancellation, the previous complete generation remains active and every loaded `AssetLease<TextAsset>` is released.
- In `IConfigReferenceValidator.ValidateReferences(resolve)`, use `resolve` synchronously against the staged batch only; never retain the delegate or read the previous generation.
- Return immutable table objects or defensive copies from parsers; `ConfigService` does not deep-clone parser outputs.
- Always supply safe defaults to `IRemoteConfigService` getters. Non-finite floats (`NaN`, `Infinity`) return the default, and `ApplyOverrides` rejects blank keys without partially mutating existing values.
- Never assume `RemoteConfigService.IsFetched == true` means a network fetch succeeded unless you supplied a real provider.

## Tests

- [ConfigBoundaryTests.cs](../../Tests/Editor/ConfigBoundaryTests.cs): local table independence from remote failures, remote-only setup without automatic fetch, atomic batch rollback and lease release, registration freeze, and remote validation/fallback.
- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs): `RemoteConfigService` typed conversions and `LocalizationService` fallback and `LanguageChangedEvent`.
