# HCGF.Platform.Douyin

English | [简体中文](README.zh-CN.md)

Douyin Mini Game (`TTSDK.TT`) adapter package. Compiled only when `HCGF_DOUYIN_MINIGAME` and `HCGF_DOUYIN_SDK_INSTALLED` are active (automatically synchronized whether the official ByteDance SDK is installed via UPM `com.bytedance.ttsdk` or `.unitypackage` `TTSDK.asmdef`).

## Implementations

- **`DouyinStorage`**: Synchronous `TT.Save` / `TT.LoadSaving` KV storage.
- **`DouyinPlatformService`**: Bridges `TT.GetAppLifeCycle().OnShow`/`OnHide` -> `AppPauseEvent` (unsubscribed on `Dispose()`), computes safe area, and binds `TT.Login`, `TT.ShareAppMessage`, and `TT.TriggerGC`.
- **`DouyinAdProvider`**: Placement-keyed `TTRewardedVideoAd` slots (single listener registration per slot, cancellation-safe) and single-use `TTInterstitialAd` lifecycle with error fallbacks.
- **`DouyinGameRecorderService`**: Implements `IGameRecorderService` via `TT.GetGameRecorder()` for Douyin viral gameplay clip recording & sharing.
- **`DouyinSidebarService`**: Implements `ISidebarService` (`LaunchOptions.Scene == "021036"` + `TT.NavigateToScene("sidebar")`) for Douyin sidebar revisit rewards.

## Activation (Isolated Project Required)

> **Important — SDK Mutual Exclusion**: Douyin and WeChat Mini-Game SDKs conflict (WebGL templates, `.jslib` plugins, exporter hooks) and **must never be imported into the same Unity project**. Always build Douyin Mini Games from an isolated project workspace or `git worktree` containing only the Douyin SDK.

1. Install the official Douyin Mini-Game Unity SDK following the [Douyin Mini-Game SDK Installation Guide](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk).
2. Open the corresponding copy from **HCGF → Sync to Target Platforms**.
3. `FrameworkLifetimeScope` installs `DouyinPlatformInstaller` automatically.
