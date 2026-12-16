# HCGF.Platform.WeChat

[简体中文](README.zh-CN.md)

The adapter connects `WeChatWASM.WX` to framework services. Never install the WeChat and Douyin SDKs together. Their WebGL templates, `.jslib` plugins and export hooks can conflict.

## Activate WeChat

1. Open the WeChat copy from **HCGF → Sync to Target Platforms** or use a dedicated Git worktree.
2. Follow the [WeChat installation guide](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html). Check the UPM package `com.qq.weixin.minigame` or the imported `Wx.asmdef`.
3. Check both `HCGF_WECHAT_MINIGAME` and `HCGF_WECHAT_SDK_INSTALLED`. The editor updates the SDK symbol after detection. The adapter requires both symbols. `FrameworkLifetimeScope` then installs `WeChatPlatformInstaller` automatically.

## Check behavior

- `WeChatStorage` uses synchronous storage to reduce data loss on forced exit. The WebGL player uses `MiniGameSyncStorage`. The SDK path uses `WX.StorageSetStringSync` and `WX.StorageGetStringSync`.
- `WeChatPlatformService` maps `WX.OnShow` and `WX.OnHide` to `AppPauseEvent`. It maps `WX.OnMemoryWarning` to `MemoryWarningEvent`. It uses `WX.GetMenuButtonBoundingClientRect()` to keep controls below the menu capsule.
- The service uses `WX.Login`, `WX.ShareAppMessage`, `WX.TriggerGC` and `WX.SetPreferredFramesPerSecond`.
- `WeChatAdProvider` manages `WXRewardedVideoAd` and `WXInterstitialAd` per placement. Each slot subscribes once to `OnClose` and `OnError` to avoid duplicate callbacks and waits after a frequency limit.
- `WeChatHapticsService` maps `HapticStyle` to `WX.VibrateShort` with `light`, `medium` or `heavy` intensity.
