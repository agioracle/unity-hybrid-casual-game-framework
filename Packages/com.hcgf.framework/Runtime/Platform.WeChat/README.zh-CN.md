# HCGF.Platform.WeChat

[English](README.md)

适配器将 `WeChatWASM.WX` 接入框架服务。禁止在同一工程安装微信和抖音 SDK。两者的 WebGL 模板、`.jslib` 插件和导出钩子可能冲突。

## 启用微信适配器

1. 通过 **HCGF → Sync to Target Platforms** 打开微信副本，或使用独立 Git 工作树。
2. 按[微信安装指南](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html)安装 SDK。检查 UPM 包 `com.qq.weixin.minigame` 或导入的 `Wx.asmdef`。
3. 检查 `HCGF_WECHAT_MINIGAME` 和 `HCGF_WECHAT_SDK_INSTALLED`。编辑器检测到 SDK 后更新安装宏。两个宏都生效时才会编译适配器，随后 `FrameworkLifetimeScope` 自动安装 `WeChatPlatformInstaller`。

## 检查运行行为

- `WeChatStorage` 使用同步存储，降低强制退出时的数据丢失风险。WebGL 运行时使用 `MiniGameSyncStorage`，SDK 路径使用 `WX.StorageSetStringSync` 和 `WX.StorageGetStringSync`。
- `WeChatPlatformService` 将 `WX.OnShow` 和 `WX.OnHide` 转换为 `AppPauseEvent`，将 `WX.OnMemoryWarning` 转换为 `MemoryWarningEvent`。服务通过 `WX.GetMenuButtonBoundingClientRect()` 让控件避开右上角胶囊菜单。
- 平台服务调用 `WX.Login`、`WX.ShareAppMessage`、`WX.TriggerGC` 和 `WX.SetPreferredFramesPerSecond`。
- `WeChatAdProvider` 按广告位管理 `WXRewardedVideoAd` 和 `WXInterstitialAd`。每个广告位只订阅一次 `OnClose` 和 `OnError`，避免重复回调或触发频次限制后一直等待。
- `WeChatHapticsService` 将 `HapticStyle` 映射到 `WX.VibrateShort`，强度为 `light`、`medium` 或 `heavy`。
