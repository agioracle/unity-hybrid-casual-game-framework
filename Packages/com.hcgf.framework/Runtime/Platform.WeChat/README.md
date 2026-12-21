# HCGF.Platform.WeChat

[简体中文](README.zh-CN.md)

WeChat Mini Game adapter assembly bridging `WeChatWASM.WX` to HCGF platform, storage, haptics, and ad services. Compiles only on `Editor` and `WebGL` when both WeChat scripting defines are active.

| | |
|---|---|
| Assembly | `HCGF.Platform.WeChat` (namespace `HCGF.Platform.WeChat`) |
| Platforms | `Editor`, `WebGL` |
| Define constraints | `HCGF_WECHAT_MINIGAME` and `HCGF_WECHAT_SDK_INSTALLED` |
| Depends on | `HCGF.Core`, `HCGF.Platform`, `UniTask`, `VContainer`, `Wx` |
| Installed by | `WeChatPlatformInstaller` (auto-installed by `FrameworkLifetimeScope` when both defines are active) |

## When to use

Use this assembly in a dedicated WeChat Mini Game target copy (created via **HCGF → Sync to Target Platforms** or an isolated Git worktree) to bind WeChat SDK lifecycle, safe area, synchronous storage, haptics, and video/interstitial ads.

## Setup

1. Open your isolated WeChat target copy. Never install WeChat and Douyin SDKs in the same Unity project.
2. Install the [WeChat Mini Game Unity SDK](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html) via UPM (`com.qq.weixin.minigame`) or `.unitypackage` (`Wx` assembly / `wx-runtime.dll`).
3. Verify both scripting define symbols on WebGL:
   - `HCGF_WECHAT_MINIGAME` — set by the WeChat target profile.
   - `HCGF_WECHAT_SDK_INSTALLED` — auto-defined by `versionDefines` for `com.qq.weixin.minigame` or synced by the Editor (`PlatformBuildMenu.SyncInstalledSdkDefines`) when `Wx` is detected.
4. Configure `PlatformSettings.rewardedAdUnitId`, `interstitialAdUnitId`, and any per-placement overrides (`rewardedPlacements`, `interstitialPlacements`).

When both symbols are defined, `FrameworkLifetimeScope.InstallPlatformOverrides` installs `WeChatPlatformInstaller` automatically after [`PlatformInstaller`](../Platform/README.md):

- Replaces `IKeyValueStorage` with `WeChatStorage`, `IPlatformService` with `WeChatPlatformService`, and `IHapticsService` with `WeChatHapticsService`.
- Replaces `IAdProvider` with `WeChatAdProvider` if `IAdsService` is registered.
- On `UNITY_WEBGL && !UNITY_EDITOR`, registers `MiniGameSnapshotStore` as `ISaveSnapshotStore` (850 KiB per-record cap).

### Development vs. production behavior

- `WeChatAdProvider` is annotated with `[ProductionAdapter("WeChatMiniGame")]` when `HCGF_WECHAT_SDK_INSTALLED` is active.
- `WeChatStorage` uses `MiniGameSyncStorage` (`HcgfSyncStorage.jslib` calling `wx.getStorageSync` / `wx.setStorageSync` directly) in WebGL builds to bypass SDK write-behind caches; in Editor PlayMode it calls `WX.Storage*Sync`, and in EditMode it falls back to `PlayerPrefs`.
- `WeChatPlatformService.LoginAsync` calls `WX.Login` and returns the short-lived `code` in `AuthUser.AuthCode`. You must still supply a production `IAccountAuthenticator` in [`HCGF.Cloud`](../Cloud/README.md) to exchange that code on your backend.

## Usage

Game code continues to inject `HCGF.Platform` interfaces—no direct references to `HCGF.Platform.WeChat` are needed.

| Type | Implements | Behavior |
|---|---|---|
| `WeChatPlatformService` | `IPlatformService`, `IDisposable` | Runs `WX.InitSDK` and `WX.ReportGameStart` (non-Editor); maps `WX.OnShow`/`OnHide` to `AppPauseEvent` and `WX.OnMemoryWarning` to `MemoryWarningEvent`; computes safe area from `WX.GetWindowInfo()` and `WX.GetMenuButtonBoundingClientRect()` (reserves 4 px below the capsule); wraps `WX.Login`, `WX.ShareAppMessage`, `WX.TriggerGC`, `WX.SetKeepScreenOn`, and `Application.targetFrameRate`. |
| `WeChatStorage` | `IKeyValueStorage` | Synchronous key-value storage via `MiniGameSyncStorage` on WebGL and `WX.Storage*Sync` in Editor PlayMode. |
| `WeChatAdProvider` | `IAdProvider` | Caches `WXRewardedVideoAd` and `WXInterstitialAd` per unit ID, subscribes once to `OnLoad`/`OnError`/`OnClose` to avoid listener leaks, and preloads the next rewarded ad on close. `ShowBanner`/`HideBanner` are no-ops. |
| `WeChatHapticsService` | `IHapticsService` | Maps `Light` → `"light"`, `Medium` → `"medium"`, and other styles → `"heavy"` via `WX.VibrateShort`. |

## Rules

- Never install both WeChat (`Wx`) and Douyin (`TTSDK`) SDKs in one Unity project: their WebGL templates, `.jslib` plugins, and export hooks conflict.
- Never use `AuthUser.AuthCode` from `WX.Login` as a save owner ID; exchange it on your backend for a stable `account:` owner ID.
- Keep each save snapshot record under `MiniGameSnapshotStore`'s 850 KiB limit.
- For target sync, WebGL build settings, and release gates, see [Platform SDK & Release Guide](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.md).
