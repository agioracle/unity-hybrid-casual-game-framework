# HCGF.Platform.WeChat

English | [简体中文](README.zh-CN.md)

WeChat Mini Game (`WeChatWASM.WX`) adapter package. Compiled only when `HCGF_WECHAT_MINIGAME` and `HCGF_WECHAT_SDK_INSTALLED` are active (automatically synchronized whether the official WeChat SDK is installed via UPM `com.qq.weixin.minigame` or `.unitypackage` `Wx.asmdef`).

## Implementations

- **`WeChatStorage`**: Synchronous `WX.StorageSetStringSync` / `WX.StorageGetStringSync` to avoid WebGL IndexedDB data loss on swipe-kill.
- **`WeChatPlatformService`**:
  - Bridges `WX.OnShow` / `WX.OnHide` -> `AppPauseEvent` and `WX.OnMemoryWarning` -> `MemoryWarningEvent`.
  - Computes safe area below the top-right WeChat menu capsule (`WX.GetMenuButtonBoundingClientRect()`).
  - Binds `WX.Login`, `WX.ShareAppMessage`, `WX.TriggerGC`, and `WX.SetPreferredFramesPerSecond`.
- **`WeChatAdProvider`**: Multi-placement `WXRewardedVideoAd` & `WXInterstitialAd` slots with single-subscription `OnClose`/`OnError` handling (prevents listener leaks and frequency-cap hangs).
- **`WeChatHapticsService`**: Maps `HapticStyle` to `WX.VibrateShort` (`light` / `medium` / `heavy`).

## Activation (Isolated Project Required)

> **Important — SDK Mutual Exclusion**: WeChat and Douyin Mini-Game SDKs conflict (WebGL templates, `.jslib` plugins, exporter hooks) and **must never be imported into the same Unity project**. Always build WeChat Mini Games from an isolated project workspace or `git worktree` containing only the WeChat SDK.

1. Install the official WeChat Mini-Game Unity SDK following the [WeChat Mini-Game SDK Installation Guide](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html).
2. Click **HCGF -> Switch Profile -> WeChat Mini Game (WebGL)**.
3. `FrameworkLifetimeScope` installs `WeChatPlatformInstaller` automatically.
