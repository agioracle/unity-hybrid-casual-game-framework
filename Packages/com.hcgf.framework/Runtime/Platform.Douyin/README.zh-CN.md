# HCGF.Platform.Douyin

[English](README.md) | 简体中文

抖音小游戏（`TTSDK.TT`）平台适配包。仅在同时满足宏 `HCGF_DOUYIN_MINIGAME` 与 `HCGF_DOUYIN_SDK_INSTALLED` 时参与编译（无论通过 UPM `com.bytedance.ttsdk` 还是 `.unitypackage` `TTSDK.asmdef` 导入官方 SDK 均会自动检测并同步该宏）。

## 核心实现

- **`DouyinStorage`**：同步调用 `TT.Save` / `TT.LoadSaving` 键值存储。
- **`DouyinPlatformService`**：桥接 `TT.GetAppLifeCycle().OnShow`/`OnHide` -> `AppPauseEvent`（并在 `Dispose()` 中规范反注册），计算安全区并接入 `TT.Login`、`TT.ShareAppMessage` 与 `TT.TriggerGC`。
- **`DouyinAdProvider`**：按广告位 ID 管理的 `TTRewardedVideoAd` 槽位（单次注册防回调泄漏、支持取消保护）与单次实例化的 `TTInterstitialAd` 插屏广告兜底。
- **`DouyinGameRecorderService`**：基于 `TT.GetGameRecorder()` 实现 `IGameRecorderService`，支持抖音录屏裂变领奖。
- **`DouyinSidebarService`**：基于 `LaunchOptions.Scene == "021036"` 与 `TT.NavigateToScene("sidebar")` 实现抖音侧边栏复访（`ISidebarService`）。

## 启用方式（必须使用隔离工程）

> **重要提醒 — 小游戏 SDK 互斥**：抖音小游戏 SDK 与微信小游戏 SDK 存在底层冲突（WebGL 模板、`.jslib` 插件、转换导出工具等），**严禁同时导入到同一个 Unity 工程中**。构建抖音小游戏包时，请使用独立的隔离项目或 `git worktree` 仅导入抖音 SDK。

1. 参考 [抖音小游戏 Unity SDK 官方安装指引](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk) 安装抖音小游戏 SDK。
2. 在菜单栏点击 **HCGF -> Switch Profile -> Douyin Mini Game (WebGL)**。
3. `FrameworkLifetimeScope` 将自动注入 `DouyinPlatformInstaller`。
