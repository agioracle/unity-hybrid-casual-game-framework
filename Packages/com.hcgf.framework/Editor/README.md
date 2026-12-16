# HCGF.Editor

[简体中文](README.zh-CN.md)

Use the game project's **HCGF → Sync to Target Platforms** window to open a target copy. The copy applies its profile on startup. Keep the WeChat and Douyin SDKs in separate projects.

## Platform settings

- `PlatformBuildMenu` selects the native target and clears mini-game symbols. Android uses IL2CPP and ARM64. Android and iOS use Medium stripping.
- Mini-games use single-threaded WebGL, 256 MB of initial memory, High stripping and `ExplicitlyThrownExceptionsOnly`. The editor checks for SDK conflicts and updates `HCGF_*_SDK_INSTALLED` symbols.
- **HCGF → Create Preset FrameworkSettings Assets** creates missing `FrameworkSettings_App.asset` and `FrameworkSettings_MiniGame.asset` files under `Assets/Settings/`.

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
