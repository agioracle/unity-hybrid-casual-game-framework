# HCGF.Platform.WeChat

[English](README.md)

微信小游戏适配程序集，将 `WeChatWASM.WX` 桥接到 HCGF 的平台、存储、震动与广告服务。仅在 `Editor` 与 `WebGL` 平台且两个微信宏定义均生效时编译。

| | |
|---|---|
| Assembly | `HCGF.Platform.WeChat`（命名空间 `HCGF.Platform.WeChat`） |
| Platforms | `Editor`, `WebGL` |
| Define constraints | `HCGF_WECHAT_MINIGAME` 且 `HCGF_WECHAT_SDK_INSTALLED` |
| Depends on | `HCGF.Core`, `HCGF.Platform`, `UniTask`, `VContainer`, `Wx` |
| Installed by | `WeChatPlatformInstaller`（两个宏均生效时由 `FrameworkLifetimeScope` 自动安装） |

## 适用场景

在独立的微信小游戏目标副本（通过 **HCGF → Sync to Target Platforms** 生成或使用独立 Git worktree）中使用本程序集，以接入微信 SDK 的生命周期、安全区、同步存储、震动与激励/插屏广告。

## 配置与安装

1. 打开隔离的微信目标副本。切勿在同一 Unity 工程中同时安装微信和抖音 SDK。
2. 按[微信小游戏 Unity SDK 安装指南](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html)通过 UPM（`com.qq.weixin.minigame`）或 `.unitypackage`（提供 `Wx` 程序集 / `wx-runtime.dll`）安装 SDK。
3. 确认 WebGL 平台的两个宏定义均已生效：
   - `HCGF_WECHAT_MINIGAME` — 由微信目标配置写入。
   - `HCGF_WECHAT_SDK_INSTALLED` — 安装 UPM 包 `com.qq.weixin.minigame` 时由 `versionDefines` 自动定义，或由编辑器检测到 `Wx` 后通过 `PlatformBuildMenu.SyncInstalledSdkDefines` 同步。
4. 在 `PlatformSettings` 中配置 `rewardedAdUnitId`、`interstitialAdUnitId` 及按场景覆盖表（`rewardedPlacements`、`interstitialPlacements`）。

当两个宏都生效时，`FrameworkLifetimeScope.InstallPlatformOverrides` 会在 [`PlatformInstaller`](../Platform/README.zh-CN.md) 之后自动安装 `WeChatPlatformInstaller`：

- 用 `WeChatStorage` 替换 `IKeyValueStorage`，用 `WeChatPlatformService` 替换 `IPlatformService`，用 `WeChatHapticsService` 替换 `IHapticsService`。
- 若已注册 `IAdsService`，则用 `WeChatAdProvider` 替换 `IAdProvider`。
- 在 `UNITY_WEBGL && !UNITY_EDITOR` 下注册 `MiniGameSnapshotStore` 作为 `ISaveSnapshotStore`（单条记录上限 850 KiB）。

### 开发与生产行为说明

- `HCGF_WECHAT_SDK_INSTALLED` 生效时，`WeChatAdProvider` 带有 `[ProductionAdapter("WeChatMiniGame")]` 声明。
- `WeChatStorage` 在 WebGL 构建中通过 `MiniGameSyncStorage`（`HcgfSyncStorage.jslib` 直接调用 `wx.getStorageSync` / `wx.setStorageSync`）绕过 SDK 写回缓存；在 Editor PlayMode 下调用 `WX.Storage*Sync`，EditMode 下回退到 `PlayerPrefs`。
- `WeChatPlatformService.LoginAsync` 调用 `WX.Login` 并在 `AuthUser.AuthCode` 中返回短期 `code`。正式环境仍需在 [`HCGF.Cloud`](../Cloud/README.zh-CN.md) 中提供生产级 `IAccountAuthenticator` 将该 `code` 交由后端换取稳定身份。

## 使用方法

业务代码继续注入 `HCGF.Platform` 接口即可，无需直接引用 `HCGF.Platform.WeChat`。

| 类型 | 实现接口 | 行为说明 |
|---|---|---|
| `WeChatPlatformService` | `IPlatformService`, `IDisposable` | 执行 `WX.InitSDK` 与 `WX.ReportGameStart`（非 Editor）；将 `WX.OnShow`/`OnHide` 映射为 `AppPauseEvent`，`WX.OnMemoryWarning` 映射为 `MemoryWarningEvent`；结合 `WX.GetWindowInfo()` 与 `WX.GetMenuButtonBoundingClientRect()` 计算安全区（胶囊下方预留 4 px）；封装 `WX.Login`、`WX.ShareAppMessage`、`WX.TriggerGC`、`WX.SetKeepScreenOn` 与 `Application.targetFrameRate`。 |
| `WeChatStorage` | `IKeyValueStorage` | WebGL 下走 `MiniGameSyncStorage`，Editor PlayMode 下走 `WX.Storage*Sync` 同步键值存储。 |
| `WeChatAdProvider` | `IAdProvider` | 按广告位 ID 缓存 `WXRewardedVideoAd` 与 `WXInterstitialAd`，每个槽位仅订阅一次 `OnLoad`/`OnError`/`OnClose` 避免监听泄漏，并在关闭后自动预加载下一次激励广告。`ShowBanner`/`HideBanner` 为空实现。 |
| `WeChatHapticsService` | `IHapticsService` | 将 `Light` → `"light"`、`Medium` → `"medium"`、其余样式 → `"heavy"` 映射到 `WX.VibrateShort`。 |

## 规则

- 切勿在同一 Unity 工程中同时安装微信（`Wx`）和抖音（`TTSDK`）SDK：二者的 WebGL 模板、`.jslib` 插件与导出钩子会冲突。
- 切勿将 `WX.Login` 返回的 `AuthUser.AuthCode` 直接用作存档归属 ID；必须通过后端换取稳定的 `account:` 归属 ID。
- 单条存档快照记录必须控制在 `MiniGameSnapshotStore` 的 850 KiB 上限以内。
- 目标副本同步、WebGL 构建设置与发布门禁请参阅 [平台 SDK 与发布指南](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。
