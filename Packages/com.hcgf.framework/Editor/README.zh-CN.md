# HCGF.Editor

[English](README.md) | 简体中文

位于 Unity 顶部 `HCGF/` 菜单下的多端一键配置、构建期防呆拦截与小游戏资源合规质检工具集。

## 菜单命令与构建防呆

- **`HCGF/Switch Profile/Native App (Android | iOS)`**：切换目标平台，配置 IL2CPP、ARM64、Medium 代码裁剪并清除小游戏宏定义。
- **`HCGF/Switch Profile/WeChat Mini Game (WebGL)`** / **`Douyin Mini Game (WebGL)`**：切换至 WebGL，开启 `High` 代码裁剪、配置 `ExplicitlyThrownExceptionsOnly`（保障 Wasm 下 `UniTask` 取消与存档防篡改等 `try/catch` 安全生效）、关闭冗余 Unity 压缩、配置单线程 256 MB 内存、设置对应平台宏，并自动检测是否存在微信与抖音 SDK 同项目冲突（不同小游戏平台需在各自隔离的项目 / `git worktree` 中单独导入对应 SDK）。
- **`HCGF/Create Preset FrameworkSettings Assets`**：在 `Assets/Settings/` 下生成 App 与小游戏预设配置资产。
- **`HCGF/Validate Mini-Game Assets`**：一键扫描 `Assets/` 与运行时程序集中的小游戏及生产发布踩坑项：
  - 开启 `Read/Write` 的纹理、超过 `2048px` 的贴图、超过 2 秒的未压缩 PCM 音频以及 `Resources/` 残留资源；
  - **IL2CPP `High` 裁剪构造函数静态检查**：自动检测所有 DI 托管类（`IState`、`IPresenter`、`ISaveable`、`IBootStep`、`IGameEntry`、VContainer EntryPoint、`ICommandHandler` 及标记了 `[Preserve]` 的服务类）是否存在漏标 `[VContainer.Inject]` 或 `[UnityEngine.Scripting.Preserve]` 的有参构造函数；
  - **Release 存档签名盐值检查**：检测 `FrameworkSettings` 是否仍保留默认 `SaveSettings.DefaultIntegritySalt`（`"hcgf-change-me-per-game"`）。
- **`HcgfBuildPreprocessor`（`IPreprocessBuildWithReport`）**：在每次 Unity / 微信小游戏 / 抖音小游戏打包前自动执行 IL2CPP DI 构造函数扫描与 Release 默认盐值检查，提前暴露隐患。
