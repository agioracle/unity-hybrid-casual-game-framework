# HCGF.Editor

[简体中文](README.zh-CN.md)

Use the game project's **HCGF → Sync to Target Platforms** window to open a target copy. The copy applies its profile on startup. Keep the WeChat and Douyin SDKs in separate projects.

## Platform settings

- `PlatformBuildMenu` selects the native target and clears mini-game symbols. Android uses IL2CPP and ARM64. Android and iOS use Medium stripping.
- Mini-games use single-threaded WebGL, 256 MB of initial memory, High stripping and `ExplicitlyThrownExceptionsOnly`. The editor checks for SDK conflicts and updates `HCGF_*_SDK_INSTALLED` symbols.
- **HCGF → Create Game** writes the game ID and a project-specific save integrity salt to both presets in `Assets/Settings/`. Edit them in the main project before syncing.
- Boot uses `FrameworkSettings_App.asset` by default. When syncing to WeChat or Douyin, the sync tool replaces the default Boot reference with `FrameworkSettings_MiniGame.asset` in the target copy. It preserves custom references.

## Read the Framework Settings Inspector

Select a preset in Edit Mode. The Inspector checks Boot automatically when it opens, when the enabled scene is saved, when the build scene list changes and when you return to Edit Mode. Use **Refresh Boot status** after other changes. Inspection reads service registrations without starting the game.

| Project | What you see |
|---|---|
| Framework host | Read-only starter defaults and a Create Game hint. There is no game scope to refresh. |
| Main game | The resource backend and registered ad and purchase services. Selecting a different preset does not change Boot. |
| Samples | The regular sample Boot registrations. Inspection preserves the next sandbox launch. |
| Platform copy | The target name and read-only settings. Select the preset referenced by Boot to see applied overrides. Edit the main project and sync again. |

**Registered** describes the Boot installer. It does not guarantee SDK readiness. **Selected** describes the game profile while inspection is pending or unavailable. If inspection fails, follow the warning and refresh. **Show all modules** exposes optional fields without adding services.

In an initialized main project select a base preset to create optional overrides under `Assets/Settings/Platforms/`. Save and sync to apply. Each enabled ad group replaces both its default ID and all mappings. Keep required business placements in the base preset.

Window authors opt in to safe areas with `SafeAreaFitter`. Snapshot integrity is mandatory. The legacy fields `applySafeArea`, `enableIntegrityInRelease` and `bannerAdUnitId` remain serialized for compatibility and are hidden in the Inspector.

## Check build inputs

Run **HCGF → Validate Mini-Game Assets**. Review the report from `MiniGameAssetValidator` before you build.

Before Create Game, the host checks media, resource paths, build scenes and DI rules. Initialized projects also check the boot scope, save salt and monetization settings. Every build requires a valid boot scope.

1. Check texture `Read/Write`, `maxTextureSize > 2048` and PCM audio longer than 2 seconds. The validator reports warnings for these settings.
2. Remove project assets from `Assets/**/Resources/`. Project violations cause errors. Third-party SDK resources can cause warnings.
3. Enable only Boot in `EditorBuildSettings.scenes`. Do not include gameplay scenes from `Features/`.
4. Check each parameterized constructor that dependency injection uses. Add `[Inject]` or `[Preserve]` directly to the constructor. The scanner checks states, presenters, save models, boot steps, entries and command handlers. It also inspects `Register*<T>()` calls in `IInstaller` and `LifetimeScope` implementations.
5. Restrict `IObjectResolver` and `IContainerBuilder` to composition code in `*Installer`, `LifetimeScope` or `*ContainerBuilderExtensions`.
6. Replace `SaveSettings.DefaultIntegritySalt` (`"hcgf-change-me-per-game"`) before release. A development warning can become a release error.

`HcgfBuildPreprocessor` implements `IPreprocessBuildWithReport`. It runs before each build and throws `BuildFailedException` for blocking errors.
