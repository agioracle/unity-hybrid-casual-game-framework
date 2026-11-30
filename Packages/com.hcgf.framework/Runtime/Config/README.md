# HCGF.Config

English | [简体中文](README.zh-CN.md)

Read-only game tables, remote A/B configuration, and lightweight key-based localization.

## Key Components

- **`IConfigService` / `ConfigService`**: Loads registered `TextAsset` tables in parallel during `ConfigBootStep` (JSON or binary/Luban), parses them into strongly typed objects, and immediately disposes the raw `AssetLease<TextAsset>`.
- **`IRemoteConfigService` / `RemoteConfigService`**: Typed `GetInt/GetFloat/GetBool/GetString` lookup with default fallbacks; fetched automatically alongside tables inside `ConfigBootStep`.
- **`ILocalizationService` / `LocalizationService`**: Dictionary-backed `Get(key)` / `Format(key, args)` with `"en"` fallback and persistent `SetLanguage(code)` publishing `LanguageChangedEvent`.

## Quick Usage

```csharp
// Register a JSON or Luban binary table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read a remote A/B parameter
float cd = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
```
