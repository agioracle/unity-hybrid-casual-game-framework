# HCGF.Editor

[English](README.md)

框架包内置的 Unity 编辑器工具，提供 `FrameworkSettings` 自定义检视面板、平台构建配置切换、小游戏资源与 DI 规则校验，以及打包前守卫。

| | |
|---|---|
| 程序集 | `HCGF.Editor`（命名空间 `HCGF.Editor`，仅 Editor） |
| 依赖 | `HCGF.Core`、`HCGF.Assets`、`HCGF.Bootstrap`、`HCGF.Bootstrap.Preset`、`HCGF.Platform`、`HCGF.Save`、`HCGF.Session`、`HCGF.UI`、`VContainer` |
| 接入方式 | 随 `com.hcgf.framework` 自动包含 |

## 模块组成

| 文件 / 类型 | 用途 |
|---|---|
| [FrameworkSettingsInspector.cs](FrameworkSettingsInspector.cs)（`FrameworkSettingsInspector`、`PlatformOverrideInspector`） | `FrameworkSettings` 与 `PlatformSettingsOverride` 的检视面板；在 Edit Mode 检查 Boot 注册，并创建分平台覆盖资源。 |
| [PlatformBuildMenu.cs](PlatformBuildMenu.cs)（`PlatformBuildMenu`） | `[InitializeOnLoad]` SDK 宏同步器及平台配置切换方法（`SwitchToAndroidApp`、`SwitchToIosApp`、`SwitchToWeChatMiniGame`、`SwitchToDouyinMiniGame`、`CreatePresetSettings`）。 |
| [MiniGameAssetValidator.cs](MiniGameAssetValidator.cs)（`MiniGameAssetValidator`、`HcgfBuildPreprocessor`） | 菜单 `HCGF → Validate Mini-Game Assets`、批处理入口 `ValidateProjectAssetsBatch` 及自动执行的 `IPreprocessBuildWithReport` 构建守卫。 |
| [CompositionAudit.cs](CompositionAudit.cs) 与 [SettingsChecks.cs](SettingsChecks.cs) | 内部 Boot 作用域审查、`ProductionAdapterAttribute` 校验、存档标识校验、远程 YooAsset URL 校验及广告位校验。 |
| [IosPackageBuildProcessor.cs](IosPackageBuildProcessor.cs)（`IosPackageBuildProcessor`） | iOS 导出后的 `[PostProcessBuild(100)]` 回调，将托管包目录 `Frameworks/com.hcgf.framework` 从 Xcode 工程中移除引用（Unity 2022 会将 `.framework` 后缀误判为原生插件）。 |

## Framework Settings 检视面板

在 Edit Mode 中选中任意 `FrameworkSettings` 资源。面板会在打开、已启用场景保存、`EditorBuildSettings.scenes` 变更以及退出 Play Mode 返回 Edit Mode 时自动检查唯一启用的 Boot 场景（不启动游戏）。修改脚本或注册后点击 **Refresh Boot status** 手动刷新。

| 检测到的工作区 | 面板行为 |
|---|---|
| Framework host（干净宿主） | 只读显示初始默认值并提示使用 `HCGF → Create Game`；禁用 Boot 刷新。 |
| Main game（主游戏工程） | 可编辑预设；显示 Boot 资产后端及 Ads/IAP 注册状态；存在 `game-platforms.json` 时提供在 `Assets/Settings/Platforms/` 下 **Create/Select \<Platform\> overrides** 按钮。 |
| Samples（示例工程） | 可编辑预设；检查常规示例 Boot 注册，且不会消耗待启动的沙盒标记。 |
| Platform copy（`.hcgf-profile.json`） | 只读；显示目标平台名称，选中 Boot 引用的预设时预览叠加 `PlatformSettingsOverride` 后的生效配置。请在主游戏工程修改后重新同步。 |

- **registered** 表示 Boot 作用域已注册对应服务（不保证运行时 SDK 已就绪）；**selected** 表示 Boot 检查未完成或不可用时从 `game-profile.json` 读取的模块选择。
- **Show all modules** 仅展开 YooAsset、Ads 和 IAP 字段，不会自动注册对应服务。
- 在 `PlatformOverrideInspector` 中，未勾选的分组继承基础预设；勾选的分组会整组替换基础预设（包括空值）。
- 旧序列化字段（`applySafeArea`、`enableIntegrityInRelease`、`bannerAdUnitId`）已在面板中隐藏；安全区需在视图上挂载 `SafeAreaFitter`，存档快照完整性校验始终启用。

## 平台构建配置与 SDK 宏

- `PlatformBuildMenu` 在编辑器加载时执行 `SyncInstalledSdkDefines()`，根据检测到的 SDK 程序集（微信：`Wx`/`WxEditor`/`wx-runtime.dll`；抖音：`com.bytedance.ttsdk.ref`/`TTWebGL`/`TTLitJson`/`TTSDK`/`StarkSDK`/`ttsdk.dll`）在 WebGL 上维护 `HCGF_WECHAT_SDK_INSTALLED` 与 `HCGF_DOUYIN_SDK_INSTALLED`。
- `SwitchToAndroidApp` 切换至 Android、IL2CPP、ARM64 和 `Medium` 裁剪；`SwitchToIosApp` 切换至 iOS 和 `Medium` 裁剪；两者都会清除小游戏宏。
- `SwitchToWeChatMiniGame` 与 `SwitchToDouyinMiniGame` 切换至 WebGL，配置 `High` 裁剪、引擎代码裁剪、`ExplicitlyThrownExceptionsOnly`、关闭 WebGL 压缩、`256` MB 初始内存、`dataCaching = false`、单线程（`threadsSupport = false`），并写入 `HCGF_WECHAT_MINIGAME` 或 `HCGF_DOUYIN_MINIGAME`。

## 构建与资源校验

执行 `HCGF → Validate Mini-Game Assets`（或在批处理模式下调用 `MiniGameAssetValidator.ValidateProjectAssetsBatch`）。`HcgfBuildPreprocessor` 会在每次播放器构建前运行同一套检查，发现错误时抛出 `BuildFailedException` 中止构建。

| 检查项 | 级别 | 规则说明 |
|---|---|---|
| 媒体资源 | Warning | 标记开启 `Read/Write` 或 `maxTextureSize > 2048` 的 Texture2D，以及时长超过 `2s` 的未压缩 PCM `AudioClip`。 |
| `Resources/` 资源 | Error（第三方 SDK 路径为 Warning） | 禁止在 `Assets/**/Resources/` 下放置项目资源。 |
| Build Settings 场景 | Error | 仅允许启用 `Assets/Game/Scenes/Boot.unity`；禁止将 `/Features/` 下的场景加入 Build Settings。 |
| IL2CPP DI 构造函数 | Error | 要求 DI 角色类（`IExitableState`、`IPresenter`、`ISaveable`、`IBootStep`、`IGameEntry`、VContainer 入口点、命令处理器）及安装器/作用域中 `Register*<T>()` 目标的有参构造函数直接标注 `[VContainer.Inject]` 或 `[UnityEngine.Scripting.Preserve]`。 |
| DI 边界 | Error | 禁止在 `IInstaller`、`LifetimeScope` 和 `*ContainerBuilderExtensions` 之外持有或注入 `IObjectResolver`、`IContainerBuilder`。 |
| Boot 组合与发布门禁 | 开发版 Warning，发布版 Error | 要求唯一 Boot 作用域、可检查的 `SaveSettings`/`PlatformSettings` 实例、非默认 `SaveSettings.integritySalt`（`"hcgf-change-me-per-game"`）、非空 `gameId`、远程 YooAsset 使用非本地 HTTPS 地址、有效广告位配置，以及发布策略要求的 `ProductionAdapterAttribute`。 |

## 规则

- 切勿在同一个 Unity 工程中同时导入微信和抖音小游戏 SDK；两者的 WebGL 模板和 `.jslib` 插件冲突，`PlatformBuildMenu` 会报 SDK 冲突错误。
- 始终通过 `RegisterInstance` 注册 `SaveSettings` 和 `PlatformSettings`，以便 `CompositionAudit` 在不执行运行时工厂的情况下检查发布配置。
- 始终在主游戏工程中修改设置与平台覆盖资产，不要在同步出来的目标副本中直接编辑。

## 测试

- EditMode 测试：[FrameworkEditModeTests.cs](../Tests/Editor/FrameworkEditModeTests.cs) 与 [ModuleCompositionTests.cs](../Tests/Editor/ModuleCompositionTests.cs)。
