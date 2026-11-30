# HCGF.Bootstrap

[English](README.md) | 简体中文

应用启动入口、根依赖注入容器（`LifetimeScope`）与有序启动管线。

## 核心组件

- **`FrameworkSettings`**：单一 `ScriptableObject` 统一管理 `PlatformSettings`、`NetworkSettings`、`AssetSettings`、`UISettings`、`SaveSettings` 与启动重试策略。可通过 **HCGF -> Create Preset FrameworkSettings Assets** 生成多端预设。
- **`BootPipeline`（`IAsyncStartable`）**：
  - 将 `SafeAreaFitter.SafeAreaProvider` 绑定至 `IPlatformService.GetSafeArea`。
  - 按 `IBootStep.Order` 升序执行所有启动步骤（`Platform -> Assets -> Config (+RemoteConfig) -> Save -> Game`），通过 `Cysharp.Threading.Tasks.Progress.Create<float>` 零分配同步发布加权 `BootProgressEvent`。
  - 对可重试的网络步骤执行线性退避重试，全部完成后调用 `IGameEntry.OnBootCompletedAsync`。
- **`FrameworkLifetimeScope`**：抽象根容器（`DontDestroyOnLoad`）。游戏工程继承该类并在 `ConfigureGame(IContainerBuilder)` 中按需组装模板套件、窗口、状态与业务入口（若遗漏注册 `IGameEntry`，会在容器构建阶段快速失败并给出明确的注册代码示例）。
