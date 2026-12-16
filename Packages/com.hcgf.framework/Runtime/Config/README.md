# HCGF.Config

English | [简体中文](README.zh-CN.md)

Read-only game tables, remote A/B configuration, and lightweight key-based localization.

## Key Components

- **`IConfigService` / `ConfigService`**: Loads registered `TextAsset` tables sequentially during `ConfigBootStep` (JSON or binary/Luban), parses them into strongly typed objects, and immediately disposes the raw `AssetLease<TextAsset>`.
- **`IRemoteConfigService` / `RemoteConfigService`**: Typed `GetInt/GetFloat/GetBool/GetString` lookup with default fallbacks; fetched automatically alongside tables inside `ConfigBootStep`.
- **`ILocalizationService` / `LocalizationService`**: Dictionary-backed `Get(key)` / `Format(key, args)` with `"en"` fallback and persistent `SetLanguage(code)` publishing `LanguageChangedEvent`.

## Quick Usage

```csharp
// Register a JSON or Luban binary table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read a remote A/B parameter
float cd = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
```

Registration rejects duplicate types and freezes when loading starts. Use concrete `ConfigService.Replace<T>` before that point for an intentional override. Loads are serialized and publish all tables atomically; failure retains the previous complete generation. Parsers must return immutable tables or expose defensive copies (the generated sample does so); arbitrary external parser objects are not reflectively cloned. Remote overrides stage a complete batch, and non-finite float values use the requested fallback.

Trimmed projects can run `Tools/create_trimmed_module.py RemoteConfig <new-directory>` for the remote contract and implementation alone. Register `IRemoteConfigService` explicitly and initiate fetching. This subset omits local tables, localization and ConfigBootStep.

Optional `IConfigReferenceValidator` tables validate keys against the complete staged batch before publication. Use the supplied lookup synchronously, without retaining it or querying the previous live generation. See [JSON and Excel](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.md).
