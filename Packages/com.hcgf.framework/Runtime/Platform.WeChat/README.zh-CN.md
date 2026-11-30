# HCGF.Platform.WeChat

[English](README.md) | 简体中文

微信小游戏（`WeChatWASM.WX`）平台适配包。仅在同时满足宏 `HCGF_WECHAT_MINIGAME` 与 `HCGF_WECHAT_SDK_INSTALLED` 时参与编译（无论通过 UPM `com.qq.weixin.minigame` 还是 `.unitypackage` `Wx.asmdef` 导入官方 SDK 均会自动检测并同步该宏）。

## 核心实现

- **`WeChatStorage`**：同步调用 `WX.StorageSetStringSync` / `WX.StorageGetStringSync`，规避 WebGL IndexedDB 异步落盘在强杀进程时丢档的风险。
- **`WeChatPlatformService`**：
  - 桥接 `WX.OnShow` / `WX.OnHide` -> `AppPauseEvent`，以及 `WX.OnMemoryWarning` -> `MemoryWarningEvent`。
  - 结合 `WX.GetWindowInfo()` 与 `WX.GetMenuButtonBoundingClientRect()` 自动避让右上角微信胶囊按钮。
  - 接入 `WX.Login`、`WX.ShareAppMessage`、`WX.TriggerGC` 与 `WX.SetPreferredFramesPerSecond`。
- **`WeChatAdProvider`**：按广告位 ID 缓存 `WXRewardedVideoAd` / `WXInterstitialAd` 实例，单次绑定 `OnClose` 与 `OnError`（避免回调泄漏及频控拒绝卡死）。
- **`WeChatHapticsService`**：将 `HapticStyle` 映射至 `WX.VibrateShort`。

## 启用方式（必须使用隔离工程）

> **重要提醒 — 小游戏 SDK 互斥**：微信小游戏 SDK 与抖音小游戏 SDK 存在底层冲突（WebGL 模板、`.jslib` 插件、转换导出工具等），**严禁同时导入到同一个 Unity 工程中**。构建微信小游戏包时，请使用独立的隔离项目或 `git worktree` 仅导入微信 SDK。

1. 参考 [微信小游戏 Unity SDK 官方安装指引](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html) 安装微信小游戏 SDK。
2. 在菜单栏点击 **HCGF -> Switch Profile -> WeChat Mini Game (WebGL)**。
3. `FrameworkLifetimeScope` 将自动注入 `WeChatPlatformInstaller`。
