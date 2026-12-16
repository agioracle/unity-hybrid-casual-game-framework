# HCGF.Platform.Douyin

[简体中文](README.zh-CN.md)

The adapter connects `TTSDK.TT` to framework services. Never install the Douyin and WeChat SDKs together. Their WebGL templates, `.jslib` plugins and export hooks can conflict.

## Activate Douyin

1. Open the Douyin copy from **HCGF → Sync to Target Platforms** or use a dedicated Git worktree.
2. Follow the [Douyin installation guide](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk). Check the UPM package `com.bytedance.ttsdk` or the imported `TTSDK.asmdef`.
3. Check both `HCGF_DOUYIN_MINIGAME` and `HCGF_DOUYIN_SDK_INSTALLED`. The editor updates the SDK symbol after detection. The adapter requires both symbols. `FrameworkLifetimeScope` then installs `DouyinPlatformInstaller` automatically.

## Check behavior

- `DouyinStorage` uses synchronous key-value storage. The WebGL player uses `MiniGameSyncStorage`. The SDK path uses `TTStorage`.
- `DouyinPlatformService` maps `TT.GetAppLifeCycle().OnShow` and `OnHide` to `AppPauseEvent`. It removes the listeners on `Dispose()`. It computes the safe area and calls `TT.Login`, `TT.ShareAppMessage` and `TT.TriggerGC`.
- `DouyinAdProvider` registers listeners once per `TTRewardedVideoAd` slot. It handles cancellation, uses each `TTInterstitialAd` once and handles provider errors.
- `DouyinGameRecorderService` implements `IGameRecorderService` with `TT.GetGameRecorder()` for recording and sharing clips.
- `DouyinSidebarService` implements `ISidebarService`. It checks `LaunchOptions.Scene == "021036"` and calls `TT.NavigateToScene("sidebar")` for sidebar revisits.
