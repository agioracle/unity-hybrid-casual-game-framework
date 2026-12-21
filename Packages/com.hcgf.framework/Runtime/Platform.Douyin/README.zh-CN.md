# HCGF.Platform.Douyin

[English](README.md)

抖音小游戏适配程序集，将 `TTSDK.TT` 桥接到 HCGF 的平台、存储、广告、玩法录屏与侧边栏复访服务。仅在 `Editor` 与 `WebGL` 平台且两个抖音宏定义均生效时编译。

| | |
|---|---|
| Assembly | `HCGF.Platform.Douyin`（命名空间 `HCGF.Platform.Douyin`） |
| Platforms | `Editor`, `WebGL` |
| Define constraints | `HCGF_DOUYIN_MINIGAME` 且 `HCGF_DOUYIN_SDK_INSTALLED` |
| Depends on | `HCGF.Core`, `HCGF.Platform`, `UniTask`, `VContainer`, `TTLitJson`, `com.bytedance.ttsdk.ref`, `TTWebGL` |
| Installed by | `DouyinPlatformInstaller`（两个宏均生效时由 `FrameworkLifetimeScope` 自动安装） |

## 适用场景

在独立的抖音小游戏目标副本（通过 **HCGF → Sync to Target Platforms** 生成或使用独立 Git worktree）中使用本程序集，以接入字节跳动 TTSDK 的生命周期、安全区、同步存储、广告、录屏与侧边栏复访能力。

## 配置与安装

1. 打开隔离的抖音目标副本。切勿在同一 Unity 工程中同时安装抖音和微信 SDK。
2. 按[抖音小游戏 Unity SDK 安装指南](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk)通过 UPM（`com.bytedance.ttsdk` 或 `com.bytedance.starksdk`）或 `.unitypackage` 安装 SDK。
3. 确认 WebGL 平台的两个宏定义均已生效：
   - `HCGF_DOUYIN_MINIGAME` — 由抖音目标配置写入。
   - `HCGF_DOUYIN_SDK_INSTALLED` — 安装 `com.bytedance.ttsdk` / `com.bytedance.starksdk` 时由 `versionDefines` 自动定义，或由编辑器检测到 TTSDK 程序集（`com.bytedance.ttsdk.ref`、`TTWebGL`、`TTLitJson`、`TTSDK`、`StarkSDK`、`ttsdk.dll`）后通过 `PlatformBuildMenu.SyncInstalledSdkDefines` 同步。
4. 在 `PlatformSettings` 中配置 `rewardedAdUnitId`、`interstitialAdUnitId` 及按场景覆盖表（`rewardedPlacements`、`interstitialPlacements`）。

当两个宏都生效时，`FrameworkLifetimeScope.InstallPlatformOverrides` 会在 [`PlatformInstaller`](../Platform/README.zh-CN.md) 之后自动安装 `DouyinPlatformInstaller`：

- 用 `DouyinStorage` 替换 `IKeyValueStorage`，用 `DouyinPlatformService` 替换 `IPlatformService`，用 `DouyinGameRecorderService` 替换 `IGameRecorderService`，用 `DouyinSidebarService` 替换 `ISidebarService`。
- 若已注册 `IAdsService`，则用 `DouyinAdProvider` 替换 `IAdProvider`。
- 在 `UNITY_WEBGL && !UNITY_EDITOR` 下注册 `MiniGameSnapshotStore` 作为 `ISaveSnapshotStore`（单条记录上限 850 KiB）。
- `IHapticsService` 保持为 `DefaultHapticsService`，除非业务自行注册覆盖实现。

### 开发与生产行为说明

- `HCGF_DOUYIN_SDK_INSTALLED` 生效时，`DouyinAdProvider` 带有 `[ProductionAdapter("DouyinMiniGame")]` 声明。
- `DouyinStorage` 在 WebGL 构建中通过 `MiniGameSyncStorage`（`HcgfSyncStorage.jslib` 直接调用 `tt.getStorageSync` / `tt.setStorageSync`）绕过 SDK 写回缓存；在 Editor 下委托给 `TTStorage.*Sync`。
- `DouyinPlatformService.LoginAsync` 调用 `TT.Login`，返回 `AuthUser.AuthCode = code`、`AuthUser.UserId = anonymousCode`、`AuthUser.IsAnonymous = !isLogin`。正式环境仍需在 [`HCGF.Cloud`](../Cloud/README.zh-CN.md) 中提供生产级 `IAccountAuthenticator` 将 `code` 交由后端换取稳定身份。

## 使用方法

业务代码继续注入 `HCGF.Platform` 接口即可，无需直接引用 `HCGF.Platform.Douyin`。

| 类型 | 实现接口 | 行为说明 |
|---|---|---|
| `DouyinPlatformService` | `IPlatformService`, `IDisposable` | 执行 `TT.InitSDK`；将 `TT.GetAppLifeCycle().OnShow`/`OnHide` 映射为 `AppPauseEvent`（在 `Dispose` 中注销）；基于 `TT.GetSystemInfo()` 计算安全区（顶部至少预留 40 px）；封装 `TT.Login`、`TT.ShareAppMessage`、`TT.TriggerGC`（非 Editor）、`TT.SetKeepScreenOn` 与 `Application.targetFrameRate`。 |
| `DouyinStorage` | `IKeyValueStorage` | WebGL 下走 `MiniGameSyncStorage`，Editor 下走 `TTStorage.*Sync` 同步键值存储。 |
| `DouyinAdProvider` | `IAdProvider` | 按广告位 ID 缓存 `TTRewardedVideoAd` 并单次订阅 `OnClose`/`OnError`；插屏广告每次展示新建一次性 `TTInterstitialAd`，取消时主动销毁。`ShowBanner`/`HideBanner` 为空实现。 |
| `DouyinGameRecorderService` | `IGameRecorderService` | 封装 `TT.GetGameRecorder()`，提供 `StartRecording`、`StopRecording` 与带标题/话题的 `ShareRecordingAsync`。 |
| `DouyinSidebarService` | `ISidebarService` | 通过 `TT.GetLaunchOptionsSync().Scene == "021036"` 判断 `LaunchedFromSidebar`，并调用 `TT.NavigateToScene`（`scene = "sidebar"`）跳转侧边栏。 |

## 规则

- 切勿在同一 Unity 工程中同时安装抖音（`TTSDK`）和微信（`Wx`）SDK：二者的 WebGL 模板、`.jslib` 插件与导出钩子会冲突。
- 切勿将 `TT.Login` 返回的 `AuthUser.AuthCode` 直接用作存档归属 ID；必须通过后端换取稳定的 `account:` 归属 ID。
- 单条存档快照记录必须控制在 `MiniGameSnapshotStore` 的 850 KiB 上限以内。
- 目标副本同步、WebGL 构建设置与发布门禁请参阅 [平台 SDK 与发布指南](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。
