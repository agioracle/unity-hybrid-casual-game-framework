# HCGF.Config

[简体中文](README.zh-CN.md)

Use `IConfigService` for game tables, `IRemoteConfigService` for remote parameters and `ILocalizationService` for language selection.

2.3 registers `TableInstaller` and `LocalizationInstaller` independently. Combined installers remain available. `HCGF.Config.Remote` implements storage, bulk overrides and typed conversion without Unity or local assets. Existing public contracts stay in `HCGF.Config`.

## Registration and fetch policy

- Register `RemoteConfigInstaller` once when remote configuration is selected. Registration performs no fetch. The built-in `FetchAsync` only sets `IsFetched` to true. It cannot confirm network success.
- For optional refresh, fetch and validate values through game-owned transport before calling `ApplyOverrides`. On failure keep prior overrides or use lookup defaults. The built-in service has no persistent cache.
- For manual composition requiring a fetch at boot, use `new RemoteConfigInstaller(provider, fetchOnBoot: true).Install(builder)` in place of the default remote installer. The caller owns provider lifetime and timeouts. The provider must honor cancellation. The separate `RemoteConfigBootStep` runs after local loading, retries under boot policy and blocks game entry on final failure.
- The legacy `ConfigInstaller` and `ConfigBootStep` still register both services and await both operations concurrently. The full preset keeps this behavior. Override `InstallConfiguration` as in Samples to select independent installers without duplicate registration.

## Register and load tables

1. Register each type once. For an intentional override, call `ConfigService.Replace<T>` before loading starts. Loading freezes registration.
2. `LocalConfigBootStep` loads registered `TextAsset` tables in sequence. `ConfigService` parses JSON or binary data with the supplied parsers and releases each `AssetLease<TextAsset>` immediately.
3. Tables that implement `IConfigReferenceValidator` check references against the complete candidate set. Use the supplied lookup synchronously. Do not retain it or read the previous generation during validation.
4. The service serializes loads and publishes the complete set in one operation. A failure preserves the last complete set. Return immutable tables or defensive copies, as the generated sample does. The framework does not clone arbitrary parser results through reflection.

## Read remote values and translations

`RemoteConfigService` prepares all overrides together. Use `GetInt`, `GetFloat`, `GetBool` or `GetString` with a default. A nonfinite float returns the specified default.

`LocalizationService` uses a dictionary for `Get(key)` and `Format(key, args)`. It falls back to `"en"`. `SetLanguage(code)` saves the selection and publishes `LanguageChangedEvent`.

```csharp
// Register a JSON or Luban binary table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read a remote A/B parameter
float cd = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
```

## Remote parameters only

Install `RemoteConfigInstaller` alone to skip local services. Run `python3 Tools/verification/verify_creation.py --case remote-only` to check the generated game. Use `python3 Tools/verification/verify_combinations.py --case iaa --case local-config` to check physical trimming in both directions. See [JSON and Excel](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.md).
