# HCGF.Editor

[English](README.md)

在游戏主工程的 **HCGF → Sync to Target Platforms** 窗口打开平台副本。副本启动时应用对应配置。微信和抖音 SDK 必须分别安装在不同工程中。

## 平台设置

- `PlatformBuildMenu` 切换原生构建目标并清除小游戏宏。Android 使用 IL2CPP 和 ARM64。Android 与 iOS 均采用 Medium 裁剪级别。
- 小游戏使用单线程 WebGL，初始内存为 256 MB，裁剪级别为 High，异常支持设为 `ExplicitlyThrownExceptionsOnly`。编辑器检查 SDK 冲突并更新 `HCGF_*_SDK_INSTALLED` 宏。
- **HCGF → Create Preset FrameworkSettings Assets** 在 `Assets/Settings/` 下创建缺失的 `FrameworkSettings_App.asset` 和 `FrameworkSettings_MiniGame.asset` 文件。

## 检查构建输入

运行 **HCGF → Validate Mini-Game Assets**。构建前检查 `MiniGameAssetValidator` 的报告。

创建游戏前，宿主只检查媒体、资源路径、构建场景和依赖注入规则。创建后再检查启动作用域、存档盐与商业化配置。所有构建都要求有效的启动作用域。

1. 检查纹理 `Read/Write`、`maxTextureSize > 2048` 和超过 2 秒的 PCM 音频。这些设置会触发警告。
2. 移出 `Assets/**/Resources/` 中的项目资源。项目违规会触发错误，第三方 SDK 资源可能触发警告。
3. 在 `EditorBuildSettings.scenes` 中只启用 Boot。不要添加 `Features/` 下的玩法场景。
4. 逐一检查依赖注入使用的有参构造函数。直接在构造函数上标注 `[Inject]` 或 `[Preserve]`。扫描器检查状态、Presenter、存档模型、启动步骤、入口与命令处理器，也检查 `IInstaller` 和 `LifetimeScope` 实现中的 `Register*<T>()` 调用。
5. 仅在 `*Installer`、`LifetimeScope` 或 `*ContainerBuilderExtensions` 的装配代码中使用 `IObjectResolver` 和 `IContainerBuilder`。
6. 发布前替换 `SaveSettings.DefaultIntegritySalt`（`"hcgf-change-me-per-game"`）。开发构建中的警告在发布构建中可能升级为错误。

`HcgfBuildPreprocessor` 实现 `IPreprocessBuildWithReport`。每次构建前都会执行检查，发现阻断性错误时抛出 `BuildFailedException`。
