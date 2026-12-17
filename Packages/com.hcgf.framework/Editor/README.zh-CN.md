# HCGF.Editor

[English](README.md)

在游戏主工程的 **HCGF → Sync to Target Platforms** 窗口打开平台副本。副本启动时应用对应配置。微信和抖音 SDK 必须分别安装在不同工程中。

## 平台设置

- `PlatformBuildMenu` 切换原生构建目标并清除小游戏宏。Android 使用 IL2CPP 和 ARM64。Android 与 iOS 均采用 Medium 裁剪级别。
- 小游戏使用单线程 WebGL，初始内存为 256 MB，裁剪级别为 High，异常支持设为 `ExplicitlyThrownExceptionsOnly`。编辑器检查 SDK 冲突并更新 `HCGF_*_SDK_INSTALLED` 宏。
- **HCGF → Create Game** 会将游戏 ID 和项目专属的存档完整性校验盐写入 `Assets/Settings/` 下的两份预设。需要调整预设时，先在主工程中修改，再同步到平台副本。
- Boot 默认引用 `FrameworkSettings_App.asset`。同步到微信或抖音时，同步工具会将平台副本中 Boot 的默认引用改为 `FrameworkSettings_MiniGame.asset`，保留自定义引用。

## 查看 Framework Settings 面板

在编辑模式下选中预设。打开面板、保存已启用的场景、更改构建场景列表或退出运行模式时，面板会自动检查 Boot。其他改动后可点击 **Refresh Boot status** 手动刷新。检查只读取服务注册情况，不启动游戏。

| 工程 | 面板显示 |
|---|---|
| 干净宿主 | 只读的初始配置和 Create Game 提示。此时还没有游戏启动作用域，隐藏刷新按钮。 |
| 游戏主工程 | Boot 注册的资源加载后端、广告和内购服务。选中其他预设不会切换 Boot 引用。 |
| Samples | 默认示例的 Boot 注册结果。检查会保留下一次沙盒试玩标记。 |
| 平台副本 | 目标平台名称及只读配置。选中 Boot 引用的预设，可查看合并平台覆盖后的值。修改请回到主工程，保存后重新同步。 |

**registered** 表示 Boot 中已注册服务，SDK 是否就绪仍需运行验证。等待检查或无法检查时，**selected** 表示游戏档案中选择了该模块。检查失败时按照警告提示处理后刷新。**Show all modules** 仅展开可选字段，不会安装服务。

在已初始化的主工程选中基础预设，即可按需在 `Assets/Settings/Platforms/` 下创建平台覆盖资产。保存后同步生效。勾选广告分组会同时替换默认 ID 和该类全部映射。必需的业务广告位在基础预设中声明。

各窗口通过 `SafeAreaFitter` 启用安全区适配。存档快照始终校验完整性。为兼容已有项目，保留 `applySafeArea`、`enableIntegrityInRelease` 和 `bannerAdUnitId` 的序列化字段，并在 Inspector 中隐藏。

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
