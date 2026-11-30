# HCGF.Bootstrap

English | [简体中文](README.zh-CN.md)

Application entry point, root DI container (`LifetimeScope`), and ordered startup pipeline.

## Key Components

- **`FrameworkSettings`**: Single `ScriptableObject` holding `PlatformSettings`, `NetworkSettings`, `AssetSettings`, `UISettings`, `SaveSettings`, and boot retry policy. Create per-target presets via **HCGF -> Create Preset FrameworkSettings Assets**.
- **`BootPipeline` (`IAsyncStartable`)**:
  - Wires `SafeAreaFitter.SafeAreaProvider = _platform.GetSafeArea`.
  - Executes all registered `IBootStep`s in ascending `Order` (`Platform -> Assets -> Config (+RemoteConfig) -> Save -> Game`), publishing weighted `BootProgressEvent`s synchronously via `Cysharp.Threading.Tasks.Progress.Create<float>`.
  - Retries retryable network steps with linear backoff, then hands control to `IGameEntry.OnBootCompletedAsync`.
- **`FrameworkLifetimeScope`**: Abstract root `LifetimeScope` (`DontDestroyOnLoad`). Subclass it in your game and override `ConfigureGame(IContainerBuilder)` to plug in Template Feature Kits, windows, states, and your `IGameEntry` (fails fast at container build time with an actionable registration snippet if `IGameEntry` is omitted).
