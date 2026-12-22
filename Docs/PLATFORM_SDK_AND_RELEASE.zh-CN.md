# 平台 SDK 配置与发布指南

[English](PLATFORM_SDK_AND_RELEASE.md)

本文档说明如何将主游戏同步到隔离的平台目标副本、安装各平台 SDK、配置 `FrameworkSettings` 覆盖资产、设置小游戏 WebGL 参数、替换开发期模拟实现，以及按证据等级完成发布门禁核验。

## 目标副本与同步流程

HCGF 将**主游戏工程**（含 `game-profile.json`，不含任何平台 SDK）与位于 `TargetPlatforms/{GameName}_{PlatformName}` 的各平台**目标副本**（含 `.hcgf-profile.json` 标记）分离。目标副本用于隔离平台 SDK，避免微信与抖音 SDK 在同一个 Unity 工程中发生冲突。

目录前缀取自 **Game Name**（命令行的 `--name`，保存在 `game-profile.json` 的 `displayName` 字段中）。中文、空格和下划线都会保留。例如，游戏名为 `Orbit`，选择全部四个平台后，主工程下的目录如下。

```text
TargetPlatforms/
├── Orbit_Android/
├── Orbit_iOS/
├── Orbit_WeChat/
└── Orbit_Douyin/
```

以下操作均从主工程发起。`IsolatedProjects/` 仅用于测试和验证。

1. 在主游戏工程中打开 **HCGF → Sync to Target Platforms**，勾选目标平台并点击 **Sync All**（或在命令行运行 `python3 Tools/sync_profiles.py --add WeChat`）。执行前请先关闭所有目标平台的 Unity Editor；若存在 `Temp/UnityLockfile`，同步会拒绝执行。
2. 在 `.hcgf/last-sync.json` 或同步窗口中查看每个目标的结果（`verified`、`updated`、`removed` 及备份路径）。
3. 使用 Unity 2022.3.62f3 打开 `TargetPlatforms/{GameName}_{PlatformName}`。首次打开时，`PlatformSyncWindow.ApplyOnOpen()` 会自动应用对应平台的构建配置与宏定义，请等待重编译完成。
4. 共享代码、场景、配置表和设置**只在主游戏工程中修改**，修改后再次运行 **Sync All**。同步会覆盖或删除目标副本中的托管共享文件，同时保留目标本地的 SDK 文件。

### 同步后如何检查平台设置

创建和每次同步都会以主工程的 `ProjectSettings/ProjectSettings.asset` 为基础，在写入副本前应用下表中的平台设置。即使尚未打开 Unity，Android 副本也应为 ARM64 和 IL2CPP，iOS 最低版本应不低于 15.0，微信和抖音的 WebGL 宏应分别包含 `HCGF_WECHAT_MINIGAME` 和 `HCGF_DOUYIN_MINIGAME`，两者互斥。通用设置和业务宏仍在主工程维护。若主工程没有 Android 图标槽，同步会保留 Android 编辑器自动生成的空槽，避免每次重开后重写设置。

打开副本时，Unity 会切换构建目标并检测实际安装的 SDK。同步会保留目标副本中已有的对应 SDK 宏，选择平台本身不会启用 SDK。增删 SDK 后请重新打开副本，等待 Unity 重新检测和编译。

若同步过程意外中断，请关闭 Unity 并运行 `python3 Tools/sync_profiles.py --recover <Target>` 恢复（详见 [TROUBLESHOOTING.zh-CN.md](TROUBLESHOOTING.zh-CN.md)）。

### 迁移旧版平台副本

关闭所有目标工程，在主工程运行 **Sync All**。例如，游戏名为 `Orbit` 时，同步工具会检查旧副本的平台标记和游戏 ID，再将 `IsolatedProjects/Profiles/WeChat` 整体移动到 `TargetPlatforms/Orbit_WeChat`，保留本地 SDK 和设置。无需重新执行 **Create Game**。

在 `.hcgf/last-sync.json` 中核对每个平台的 `action` 和 `output`，再从同步窗口点击 **Open** 打开新路径。某个平台迁移失败时，其他平台仍会继续同步。遇到目录冲突或同步中断时，请参阅[故障排查](TROUBLESHOOTING.zh-CN.md)。

## 各平台 SDK 配置

每个平台 SDK **只能**安装在对应的目标副本中，严禁在同一 Unity 工程内同时安装微信和抖音 SDK。

| 目标平台 | 所需 Unity 模块与 SDK | 自动配置与包依赖说明 | 真机验收路径 |
|---|---|---|---|
| **Android** | Android Build Support | IL2CPP、ARM64、Medium 代码裁剪，清除小游戏宏。 | 安装正式 APK/AAB，测试覆盖旧版本升级、切后台与恢复。 |
| **iOS** | iOS Build Support、Xcode | Medium 代码裁剪；若 `iOSTargetOSVersionString` 低于 `15.0` 则自动升至 `15.0`。`IosPackageBuildProcessor` 会在 Xcode 工程中移除 `com.hcgf.framework` 的原生 Frameworks 误链接。 | 在 Xcode 编译 arm64，核对签名并装机测试；启用内购时验证 StoreKit 沙箱。 |
| **WeChat** | WebGL Build Support、`Assets/WX-WASM-SDK-V2`（`Wx.asmdef` / `wx-runtime.dll`）、`Assets/WebGLTemplates` | 单线程 WebGL、High 裁剪、`HCGF_WECHAT_MINIGAME`。同步时自动将默认 Boot 改绑为 `FrameworkSettings_MiniGame.asset`。 | 确认 SDK 已识别，导出小游戏并在微信开发者工具及真机测试。 |
| **Douyin** | WebGL Build Support、`Packages/com.bytedance.starksdk`（`TTSDK.asmdef` / `com.bytedance.ttsdk.ref` / `ttsdk.dll`）、本地 `Assets/Editor/StarkBuilderSetting.asset` | 单线程 WebGL、High 裁剪、`HCGF_DOUYIN_MINIGAME`。自动注入 `com.unity.nuget.newtonsoft-json` `3.2.1`；TTSDK 6.2.0 及以上不再复制独立的 `com.bytedance.starksdk.unitytools`。同步时将默认 Boot 改绑为 `FrameworkSettings_MiniGame.asset`。 | 确认 SDK 识别与本地 Stark 配置，导出并在抖音开发者工具及真机测试。 |

同步微信或抖音时，若 `IsolatedProjects/WeChatMiniGame` 或 `IsolatedProjects/DouyinMiniGame` 存在可用的 SDK 供体工程，`Tools/sync_profiles.py` 会自动将 SDK 输入复制到新的目标副本中。请将 `StarkBuilderSetting.asset` 及其 `.meta` 保留在抖音副本本地，`Assets/Editor.meta` 由主工程提供。

### 编译宏定义

由 [PlatformBuildMenu.cs](../Packages/com.hcgf.framework/Editor/PlatformBuildMenu.cs) 自动维护：

- **目标宏：** `HCGF_WECHAT_MINIGAME` 或 `HCGF_DOUYIN_MINIGAME`（切换小游戏配置时设置在 WebGL 上；切换 Android/iOS 时清除）。
- **SDK 检测宏：** 当检测到 `Wx` / `wx-runtime.dll` 或 `TTSDK` / `com.bytedance.ttsdk.ref` / `ttsdk.dll` 程序集时，WebGL 上的 `HCGF_WECHAT_SDK_INSTALLED` 与 `HCGF_DOUYIN_SDK_INSTALLED` 会自动同步。切勿手动强加这些宏；若未检测到，应排查 SDK 导入状态。SDK 未安装前 Unity 仍可使用回退服务打开工程，解读测试结果前请确认实际生效的适配器。

### 小游戏 WebGL 与裁剪配置

切换到微信或抖音配置时，会自动应用以下 WebGL `PlayerSettings`：

| 配置项 | 取值 | 原因 |
|---|---|---|
| Managed Stripping Level | `High` | 控制首包在 4 MB 预算内。 |
| Strip Engine Code | `true` | 移除未使用的引擎模块。 |
| WebGL Exception Support | `ExplicitlyThrownExceptionsOnly` | 避免 `UniTask` / `try-catch` 触发 Emscripten 中止，同时控制包体开销。 |
| WebGL Compression Format | `Disabled` | 由微信/抖音导出工具自行压缩。 |
| WebGL Memory Size | `256`（MB） | 基线初始堆内存。 |
| WebGL Data Caching | `false` | 由小游戏文件系统外部管理缓存。 |
| WebGL Threads Support | `false` | 小游戏为单线程运行，所有回调必须回到 Unity PlayerLoop。 |

显式声明 VContainer 解析的构造函数，包括无参构造函数，并在构造函数上标注 `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`。类级 `[Preserve]` 只能保留默认构造函数。

保持 High 裁剪，分别将新导出的微信和抖音小游戏导入对应开发者工具。确认模拟器显示游戏名和主工程同步后的启动文案，检查控制台是否有 VContainer 异常。Unity PlayMode 通过和导出成功均不能证明裁剪后的玩家端能启动。

## FrameworkSettings 预设与平台覆盖资产

生成的游戏在 `Assets/Settings/` 下包含两套预设：
- `FrameworkSettings_App.asset`（`Boot.unity` 默认引用，供 Android 与 iOS 使用）
- `FrameworkSettings_MiniGame.asset`（同步微信/抖音时自动绑定到默认 `Boot.unity`，若 `Boot.unity` 使用了自定义引用则会保留）

Inspector 在 Edit Mode 下会自动检查 `Boot.unity` 的服务注册（不进入 Play Mode）；手动修改场景或安装器后可点击 **Refresh Boot status** 刷新。关于 **registered** 与 **selected** 的区别以及 **Show all modules**，详见 [HCGF.Editor 说明](../Packages/com.hcgf.framework/Editor/README.zh-CN.md)。

### 配置平台覆盖资产

如需在不复制整套预设的前提下按平台区分接口地址或广告位 ID：

1. 在主游戏工程中选中 `FrameworkSettings_App.asset`（Android/iOS）或 `FrameworkSettings_MiniGame.asset`（微信/抖音）。
2. 点击 **Create `<Target>` overrides**，在 `Assets/Settings/Platforms/<Target>.asset` 创建 `PlatformSettingsOverride` 资产。
3. 配置覆盖字段：
   - `targetFrameRate`：`0` 表示继承基础预设，正数则覆盖。
   - 四个独立开关分组：**Override Api**（`baseUrl`）、**Override Cdn**（`hostServer`、`fallbackHostServer`）、**Override Rewarded**（`rewardedAdUnitId`、`rewardedPlacements`）、**Override Interstitial**（`interstitialAdUnitId`、`interstitialPlacements`）。未勾选的分组继承预设；勾选后整组覆盖（包括空值）。
4. 在基础预设中声明业务必需广告位（`requiredRewardedPlacements`、`requiredInterstitialPlacements`），在各目标覆盖资产中映射到对应平台的广告位 ID。
5. 保存并运行 **Sync All**。同步会将覆盖资产绑定到目标副本的默认 `Boot.unity` 作用域上；运行时仅应用到私有拷贝，不修改主工程的 `gameId` 或 `save.integritySalt`。如需恢复继承，在主工程中删除该覆盖资产并重新同步即可。

## 替换开发期模拟实现

检查 `game-profile.json` 中的 `simulations` 以及是否存在 `Assets/Editor/Validation/DevelopmentAdapterGuard.cs`。只要仍有开发期模拟项启用，`DevelopmentAdapterGuard`（`callbackOrder = -1000`）就会在任何非 Development 构建中抛出 `BuildFailedException` 中止打包。

发布前请按顺序完成：
1. 将所有 mock/开发期提供方（广告、内购渠道/校验器/权威端、账号认证器、云存档传输、账号迁移传输）替换为在目标平台上标注了 `[ProductionAdapter]` 的正式实现。
2. 确认 `game-profile.json` 中所有开发期提供方均已替换后，再移除 `DevelopmentAdapterGuard.cs`。
3. 将默认的 `save.integritySalt`（`"hcgf-change-me-per-game"`）替换为项目专属的非空密钥，并确认 `gameId` 与 `game-profile.json` 一致。
4. 面向商店或小游戏平台发布时，将 `releaseAdsPolicy` 与 `releaseIapPolicy` 设为 `RequireProductionAdapter`（`AllowMockInRelease` 会产生警告，严禁对外发布）。
5. 运行 **HCGF → Validate Mini-Game Assets**。`HcgfBuildPreprocessor` 在每次打包前都会运行同一套检查，并在 Release 构建中拦截默认盐值、非 HTTPS 的正式 CDN 地址、不完整的广告位映射（仅配置 Banner ID 无法通过）以及非生产环境的变现/联网适配器。

## 框架 SDK 集成验证（框架维护者）

在 macOS 上未初始化的框架仓库中，日常示例与创建回归请使用临时隔离副本（若 `IsolatedProjects` 在其他路径，追加 `--sdk-root <dir>`；需临时导出小游戏加 `--export`；需保留工作区加 `--keep-project`）：

```sh
python3 Tools/verification/verify_sample.py --target wechat
python3 Tools/verification/verify_sample.py --target douyin
python3 Tools/verification/verify_sample.py --target ios
python3 Tools/verification/verify_creation.py --case generated --case workflow --case ios
```

针对持久化的隔离 SDK 验证工程（`IsolatedProjects/WeChatMiniGame` 与 `IsolatedProjects/DouyinMiniGame`，已预装对应 SDK、`Assets/MiniGameVerification/Editor` 测试以及 [Tools/verification/platforms/exporters](../Tools/verification/platforms/exporters)），请使用 [Tools/verification/platforms/minigames.py](../Tools/verification/platforms/minigames.py) 的审阅式同步流程。可在 `check`、`plan-sync`、`test`、`validate`、`export` 中加 `--target wechat` 或 `--target douyin` 指定单平台（`apply-sync` 始终以计划文件内记录的目标为准）：

```sh
runner=Tools/verification/platforms/minigames.py
python3 "$runner" check
python3 "$runner" plan-sync --plan /tmp/hcgf-review.json
# 核对 target、path 与前后哈希（after 为 null 表示删除该文件）。
# 仅在需要保留现有隔离预设时对 plan-sync 追加 --keep-settings。
python3 "$runner" apply-sync --plan /tmp/hcgf-review.json
python3 "$runner" test
python3 "$runner" validate
python3 "$runner" export --fresh
```

`export --fresh` 会将干净的构建输入复制到临时工作区，并把导出的小游戏产物保存在新的证据目录下，可直接导入微信或抖音开发者工具验收。

## 发布门禁清单与证据等级

汇报发布就绪度时必须明确区分证据等级——低等级验证不能替代高等级验证：

| 证据等级 | 能证明什么 | 不能证明什么 |
|---|---|---|
| **1. 本地模拟 / EditMode 与 PlayMode 测试** | DI 装配、状态机、存档原子性、契约合规 | 真实 SDK 回调、WebGL 裁剪、真机内存 |
| **2. 隔离 SDK 校验与批处理导出** | `MiniGameAssetValidator`、WebGL/iOS 编译、裁剪与包体产物 | 运行时广告填充、真实支付结算、真机性能 |
| **3. 平台开发者工具 / Xcode 验收** | 导出包正常加载、胶囊安全区、控制台与网络无异常 | 低端机内存、真实商店/渠道计费 |
| **4. 真机与沙箱实测** | 冷启动耗时、存档延迟、前后台切换、真实广告/内购/登录链路 | 渠道/商店审核放行 |
| **5. 渠道 / 商店审核通过** | 正式版本获准面向玩家发布 | — |

### 发布前核对清单

- **身份与完整性：** 已设置唯一且非空的 `save.integritySalt`，`gameId` 与 `game-profile.json` 一致，替换全部模拟实现后已移除 `DevelopmentAdapterGuard.cs`，发布凭据保存在仓库之外。
- **广告：** 所有必需广告位均已配置真实平台 ID，已在真机实测加载就绪、取消播放与重复回调去重。（纯离线广告游戏无需内购后端。）
- **内购：** 已在对应平台沙箱实测账号归属绑定、服务端验单发货、延迟审批、恢复购买、重试、确认、退款与权益回收。自动续费订阅需单独设计。
- **联网与云存档：** 已对接真实后端验证平台登录 code 换取、凭据刷新、同平台多设备冲突、游客导入、账号切换以及丢包对账。未经明确的验收策略，不得将历史本地余额直接导入权威经济系统。
- **小游戏运行时：** 已在转换后的包体上验证前后台切换、胶囊安全区、存储配额、权限拒绝、弱网、低内存警告（`MemoryWarningEvent`）及杀进程恢复。
- **性能预算（在最低支持机型上实测）：**
  - 小游戏主包 `< 4 MB`；冷启动首屏 `< 3 s`。
  - 实测 `64 KiB`（典型）与 `256 KiB`（压力）快照，确保单条记录（含双槽位、迁移证据与订单历史）在 `SnapshotStoreCapabilities.MaxRecordBytes` 预算内（小游戏为 `850 KiB`）。
  - 至少 `100` 次真实同步写盘：`p95 <= 20 ms`，`p99 <= 40 ms`。
  - 预热后连续运行 10 轮游戏循环，无持续增长的周期性分配与泄漏句柄。

签核时请完整记录提交 SHA、目标平台、SDK 与工具版本、产物哈希、设备型号、网络条件、样本量、实测结果与未解风险。验收场景详见 [TESTING.zh-CN.md](TESTING.zh-CN.md)。

## 规则

- **严禁在同一 Unity 工程中同时安装微信与抖音 SDK**，两者的 WebGL 模板、`.jslib` 插件与导出器相互冲突。
- **切勿在目标副本中编辑共享文件**，下次 **Sync All** 会直接覆盖托管路径。
- **切勿对已打开的 Unity 工程执行 batchmode 或同步**，且严禁手动删除 `Temp/UnityLockfile`。
- **严禁发布包含 mock 提供方或测试 ID 的构建**，也切勿将本地模拟或 Editor 测试等同于生产发布批准。
