# HCGF.Editor

English | [简体中文](README.zh-CN.md)

Editor tooling under the top `HCGF/` menu for one-click multi-platform profile switching, build-time poka-yoke guardrails, and mini-game asset compliance scanning.

## Menu Commands & Pre-Build Guardrails

- **`HCGF/Switch Profile/Native App (Android | iOS)`**: Switches active build target, configures IL2CPP + ARM64 + Medium stripping, and clears mini-game defines.
- **`HCGF/Switch Profile/WeChat Mini Game (WebGL)`** / **`Douyin Mini Game (WebGL)`**: Switches to WebGL, configures `High` stripping, `ExplicitlyThrownExceptionsOnly`, single-threaded 256 MB memory, syncs `HCGF_*_SDK_INSTALLED` defines, and detects conflicting WeChat + Douyin SDK co-installations.
- **`HCGF/Create Preset FrameworkSettings Assets`**: Generates `FrameworkSettings_App.asset` and `FrameworkSettings_MiniGame.asset` under `Assets/Settings/`.
- **`HCGF/Validate Mini-Game Assets`** (`MiniGameAssetValidator`):
  1. **Texture & Audio Budgets**: Warns on Texture `Read/Write`, `maxTextureSize > 2048`, and uncompressed PCM audio `> 2s`.
  2. **Forbidden `Resources/` Check**: Flags project assets inside `Assets/**/Resources/` as hard **Errors** (warns on third-party SDK `Resources/`).
  3. **`Build Settings` Single-Scene Check**: Flags gameplay scenes under `Features/` or multiple enabled boot scenes in `EditorBuildSettings.scenes` as hard **Errors**.
  4. **IL2CPP `High` Stripping DI Constructor Scanner**: Scans both DI role interfaces (`IState`, `IPresenter`, `ISaveable`, `IBootStep`, `IGameEntry`, VContainer entry points, `ICommandHandler`, `IAsyncCommandHandler`) AND CIL method bodies of all `IInstaller` / `LifetimeScope` `Register*<T>()` calls to catch parameterized constructors missing `[Inject]` or `[Preserve]`.
  5. **Composition-Root Boundary Check**: Flags any runtime class outside `*Installer` / `LifetimeScope` / `*ContainerBuilderExtensions` that injects or stores `IObjectResolver` or `IContainerBuilder`.
  6. **Release Save Salt Check**: Warns if `FrameworkSettings` still uses `SaveSettings.DefaultIntegritySalt` (`"hcgf-change-me-per-game"`).
- **`HcgfBuildPreprocessor` (`IPreprocessBuildWithReport`)**: Runs automatically before every player/mini-game build and throws `BuildFailedException` when any hard compliance error is detected.
