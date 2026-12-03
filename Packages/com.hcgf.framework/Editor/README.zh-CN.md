# HCGF.Editor

[English](README.md) | 简体中文

位于 Unity 顶部 `HCGF/` 菜单下的多端配置一键切换、构建前置防呆强门禁与小游戏资源合规质检工具集。

## 菜单命令与构建防呆门禁

- **`HCGF/Switch Profile/Native App (Android | iOS)`**：切换构建平台，自动设置 IL2CPP、ARM64、Medium 代码裁剪并清理小游戏宏。
- **`HCGF/Switch Profile/WeChat Mini Game (WebGL)`** / **`Douyin Mini Game (WebGL)`**：切换至 WebGL，开启 `High` 裁剪、`ExplicitlyThrownExceptionsOnly`、单线程 256 MB 内存，自动检测并同步 `HCGF_*_SDK_INSTALLED` 宏，拦截微信与抖音 SDK 同工程混装冲突。
- **`HCGF/Create Preset FrameworkSettings Assets`**：在 `Assets/Settings/` 下生成 App 与小游戏预设配置资产。
- **`HCGF/Validate Mini-Game Assets`**（`MiniGameAssetValidator` 7 项质检）：
  1. **贴图与音频预算**：检测开启 `Read/Write` 的贴图、超过 `2048px` 的尺寸上限以及超过 2 秒的未压缩 PCM 音频；
  2. **禁用 `Resources/` 强校验**：业务目录下的 `Resources/` 资产直接判定为 **Error**（第三方插件目录给出告警）；
  3. **`Build Settings` 单场景强校验**：拦截误勾选 `Features/` 下的业务/关卡场景或勾选超过 1 个启动场景；
  4. **IL2CPP `High` 裁剪 DI 构造函数全量扫描**：同时覆盖角色接口（`IState`、`IPresenter`、`ISaveable`、`IBootStep`、`IGameEntry`、EntryPoint、`ICommandHandler`、`IAsyncCommandHandler`）与所有 `IInstaller` / `LifetimeScope` 中 `Register*<T>()` 的 CIL 字节码泛型参数，彻底杜绝无标记自定义服务有参构造被裁剪；
  5. **DI 装配根边界扫描**：禁止非 `*Installer` / `LifetimeScope` 类持有或注入 `IObjectResolver` / `IContainerBuilder`；
  6. **Release 存档签名盐值检查**：提醒替换默认 `SaveSettings.DefaultIntegritySalt`（`"hcgf-change-me-per-game"`）。
- **`HcgfBuildPreprocessor`（`IPreprocessBuildWithReport`）**：每次打包前自动执行强门禁检查，发现任何 Error 时直接抛出 `BuildFailedException` 阻断违规包体导出。
