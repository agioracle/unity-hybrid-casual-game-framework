# HCGF.Editor

English | [简体中文](README.zh-CN.md)

Unity Editor productivity, pre-build poka-yoke guardrails, and compliance tooling exposed under the `HCGF/` top menu bar.

## Menu Commands & Build Guardrails

- **`HCGF/Switch Profile/Native App (Android | iOS)`**: Switches build target, sets IL2CPP + ARM64 + Medium stripping, and clears mini-game defines.
- **`HCGF/Switch Profile/WeChat Mini Game (WebGL)`** / **`Douyin Mini Game (WebGL)`**: Switches to WebGL, enables `High` managed stripping, configures `ExplicitlyThrownExceptionsOnly` for safe `UniTask`/save/network `try/catch` handling in Wasm, disables redundant Unity compression, sets single-threaded 256 MB WASM memory, toggles `HCGF_WECHAT_MINIGAME` / `HCGF_DOUYIN_MINIGAME`, and warns if conflicting WeChat + Douyin SDKs are detected in the same project (each mini-game platform must be built from an isolated project/worktree with only its own SDK installed).
- **`HCGF/Create Preset FrameworkSettings Assets`**: Generates `FrameworkSettings_App.asset` and `FrameworkSettings_MiniGame.asset` under `Assets/Settings/`.
- **`HCGF/Validate Mini-Game Assets`**: Scans `Assets/` and runtime assemblies for mini-game memory, stripping, and production pitfalls:
  - Textures with `Read/Write` enabled or `maxTextureSize > 2048px`, uncompressed PCM audio clips `> 2s`, and stray `Resources/` assets.
  - **IL2CPP `High`-stripping DI constructor check**: Detects DI-managed runtime classes (`IState`, `IPresenter`, `ISaveable`, `IBootStep`, `IGameEntry`, VContainer entry points, `ICommandHandler`, or `[Preserve]` classes) whose parameterized constructors lack `[VContainer.Inject]` or `[UnityEngine.Scripting.Preserve]`.
  - **Release Save Salt check**: Warns if any `FrameworkSettings` asset still uses `SaveSettings.DefaultIntegritySalt` (`"hcgf-change-me-per-game"`).
- **`HcgfBuildPreprocessor` (`IPreprocessBuildWithReport`)**: Automatically runs the IL2CPP DI constructor and Release save-salt checks before every Unity / WeChat / Douyin player build.
