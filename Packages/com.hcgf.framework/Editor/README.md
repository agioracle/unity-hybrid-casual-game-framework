# HCGF.Editor

[简体中文](README.zh-CN.md)

Package-level Unity Editor tooling for inspecting `FrameworkSettings`, switching platform build profiles, validating mini-game assets and DI rules, and guarding player builds.

| | |
|---|---|
| Assembly | `HCGF.Editor` (namespace `HCGF.Editor`, Editor-only) |
| Depends on | `HCGF.Core`, `HCGF.Assets`, `HCGF.Bootstrap`, `HCGF.Bootstrap.Preset`, `HCGF.Platform`, `HCGF.Save`, `HCGF.Session`, `HCGF.UI`, `VContainer` |
| Installed by | Always included with `com.hcgf.framework` |

## What it provides

| File / Type | Purpose |
|---|---|
| [FrameworkSettingsInspector.cs](FrameworkSettingsInspector.cs) (`FrameworkSettingsInspector`, `PlatformOverrideInspector`) | Custom inspectors for `FrameworkSettings` and `PlatformSettingsOverride`; inspects Boot registrations in Edit Mode and creates per-platform override assets. |
| [PlatformBuildMenu.cs](PlatformBuildMenu.cs) (`PlatformBuildMenu`) | `[InitializeOnLoad]` SDK define synchronizer and static profile switchers (`SwitchToAndroidApp`, `SwitchToIosApp`, `SwitchToWeChatMiniGame`, `SwitchToDouyinMiniGame`, `CreatePresetSettings`). |
| [MiniGameAssetValidator.cs](MiniGameAssetValidator.cs) (`MiniGameAssetValidator`, `HcgfBuildPreprocessor`) | Menu item `HCGF → Validate Mini-Game Assets`, batch entry point `ValidateProjectAssetsBatch`, and automatic `IPreprocessBuildWithReport` build guardrail. |
| [CompositionAudit.cs](CompositionAudit.cs) & [SettingsChecks.cs](SettingsChecks.cs) | Internal Boot scope inspection, `ProductionAdapterAttribute` checks, save identity checks, remote YooAsset URL checks, and ad placement validation. |
| [IosPackageBuildProcessor.cs](IosPackageBuildProcessor.cs) (`IosPackageBuildProcessor`) | `[PostProcessBuild(100)]` hook on iOS that unlinks the exported managed `Frameworks/com.hcgf.framework` directory from the Xcode project (Unity 2022 treats `.framework` suffixes as native plugins). |

## Framework Settings Inspector

Select any `FrameworkSettings` asset in Edit Mode. The inspector automatically inspects the single enabled Boot scene (without starting Play Mode) when opened, when the enabled scene is saved, when `EditorBuildSettings.scenes` changes, or when returning to Edit Mode. Click **Refresh Boot status** after script or registration changes.

| Workspace detected | Inspector behavior |
|---|---|
| Framework host | Read-only starter defaults with a `HCGF → Create Game` hint; Boot refresh disabled. |
| Main game | Editable preset; displays Boot asset backend and registered Ads/IAP status; offers **Create/Select \<Platform\> overrides** under `Assets/Settings/Platforms/` when `game-platforms.json` exists. |
| Samples | Editable preset; inspects normal sample Boot registrations without consuming a pending sandbox launch. |
| Platform copy (`.hcgf-profile.json`) | Read-only; shows target name and previews the applied `PlatformSettingsOverride` when viewing the Boot preset. Edit in the main game and resync. |

- **registered** reflects what the Boot scope registers (not runtime SDK readiness). **selected** reflects `game-profile.json` while Boot inspection is pending or unavailable.
- **Show all modules** reveals YooAsset, Ads, and IAP fields without registering their services.
- In `PlatformOverrideInspector`, unchecked override groups inherit the base preset; checked groups replace the entire group, including empty values.
- Legacy serialized fields (`applySafeArea`, `enableIntegrityInRelease`, `bannerAdUnitId`) are hidden in the Inspector; use `SafeAreaFitter` on views, and snapshot integrity is always active.

## Platform build profiles and SDK defines

- `PlatformBuildMenu` runs `SyncInstalledSdkDefines()` on editor load to maintain `HCGF_WECHAT_SDK_INSTALLED` and `HCGF_DOUYIN_SDK_INSTALLED` on WebGL based on detected SDK assemblies (`Wx`/`WxEditor`/`wx-runtime.dll` vs `com.bytedance.ttsdk.ref`/`TTWebGL`/`TTLitJson`/`TTSDK`/`StarkSDK`/`ttsdk.dll`).
- `SwitchToAndroidApp` selects Android, IL2CPP, ARM64, and `Medium` stripping; `SwitchToIosApp` selects iOS and `Medium` stripping. Both clear mini-game defines.
- `SwitchToWeChatMiniGame` and `SwitchToDouyinMiniGame` select WebGL with `High` stripping, engine code stripping, `ExplicitlyThrownExceptionsOnly`, uncompressed WebGL output, `256` MB memory, `dataCaching = false`, single-threaded (`threadsSupport = false`), and the matching `HCGF_WECHAT_MINIGAME` or `HCGF_DOUYIN_MINIGAME` define.

## Build and asset validation

Run `HCGF → Validate Mini-Game Assets` (or call `MiniGameAssetValidator.ValidateProjectAssetsBatch` in batchmode). `HcgfBuildPreprocessor` runs the same audit before every player build and throws `BuildFailedException` on errors.

| Check | Severity | What it enforces |
|---|---|---|
| Media assets | Warning | Flags Texture2D `Read/Write`, `maxTextureSize > 2048`, and uncompressed PCM `AudioClip` longer than `2s`. |
| `Resources/` assets | Error (Warning for third-party SDK paths) | Forbids project assets under `Assets/**/Resources/`. |
| Build Settings scenes | Error | Requires only `Assets/Game/Scenes/Boot.unity` enabled; forbids scenes under `/Features/`. |
| IL2CPP DI constructors | Error | Scans player assemblies including those loaded in the Editor. For DI roles and installer registrations, checks the constructor selected by VContainer (`[Inject]` first, otherwise most parameters), including non-public and implicit default constructors. A class-level `[Preserve]` protects only the default constructor. Factory registration alone does not imply reflection construction. |
| DI boundary | Error | Forbids `IObjectResolver` and `IContainerBuilder` fields or constructor parameters outside `IInstaller`, `LifetimeScope`, or `*ContainerBuilderExtensions`. |
| Boot composition & release gates | Warning in Dev, Error in Release | Requires one Boot scope, inspectable `SaveSettings`/`PlatformSettings` instances, non-default `SaveSettings.integritySalt` (`"hcgf-change-me-per-game"`), non-blank `gameId`, non-local HTTPS URLs for remote YooAsset, valid ad placements, and `ProductionAdapterAttribute` for online/ads/purchase adapters when required. |

## Rules

- Never import both WeChat and Douyin SDKs into the same Unity project; `PlatformBuildMenu` reports an SDK conflict because their WebGL templates and `.jslib` plugins collide.
- Always register `SaveSettings` and `PlatformSettings` with `RegisterInstance` so `CompositionAudit` can inspect release configuration without executing runtime factories.
- Edit settings and platform overrides in the main game, never in a synced target copy.

## Tests

- EditMode tests: [FrameworkEditModeTests.cs](../Tests/Editor/FrameworkEditModeTests.cs) and [ModuleCompositionTests.cs](../Tests/Editor/ModuleCompositionTests.cs).
