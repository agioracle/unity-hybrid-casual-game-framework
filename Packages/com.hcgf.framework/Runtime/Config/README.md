# HCGF.Config

[简体中文](README.zh-CN.md)

Use `IConfigService` for game tables, `IRemoteConfigService` for remote parameters and `ILocalizationService` for language selection.

## Register and load tables

1. Register each type once. For an intentional override, call `ConfigService.Replace<T>` before loading starts. Loading freezes registration.
2. `ConfigBootStep` loads registered `TextAsset` tables in sequence. `ConfigService` parses JSON or binary data with the supplied parsers and releases each `AssetLease<TextAsset>` immediately.
3. Tables that implement `IConfigReferenceValidator` check references against the complete candidate set. Use the supplied lookup synchronously. Do not retain it or read the previous generation during validation.
4. The service serializes loads and publishes the complete set in one operation. A failure preserves the last complete set. Return immutable tables or defensive copies, as the generated sample does. The framework does not clone arbitrary parser results through reflection.

## Read remote values and translations

`ConfigBootStep` also fetches remote values. `RemoteConfigService` prepares all overrides together. Use `GetInt`, `GetFloat`, `GetBool` or `GetString` with a default. A nonfinite float returns the specified default.

`LocalizationService` uses a dictionary for `Get(key)` and `Format(key, args)`. It falls back to `"en"`. `SetLanguage(code)` saves the selection and publishes `LanguageChangedEvent`.

```csharp
// Register a JSON or Luban binary table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read a remote A/B parameter
float cd = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
```

## Remote parameters only

Register `IRemoteConfigService` explicitly. Start the fetch in game code. This configuration omits local tables, localization and `ConfigBootStep`. Run `python3 Tools/verification/verify_combinations.py --case iaa` from the framework root. See [JSON and Excel](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.md).
