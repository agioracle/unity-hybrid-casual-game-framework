# HCGF.Platform.Douyin

[简体中文](README.zh-CN.md)

Douyin Mini Game adapter assembly bridging `TTSDK.TT` to HCGF platform, storage, ad, gameplay video recorder, and sidebar revisit services. Compiles only on `Editor` and `WebGL` when both Douyin scripting defines are active.

| | |
|---|---|
| Assembly | `HCGF.Platform.Douyin` (namespace `HCGF.Platform.Douyin`) |
| Platforms | `Editor`, `WebGL` |
| Define constraints | `HCGF_DOUYIN_MINIGAME` and `HCGF_DOUYIN_SDK_INSTALLED` |
| Depends on | `HCGF.Core`, `HCGF.Platform`, `UniTask`, `VContainer`, `TTLitJson`, `com.bytedance.ttsdk.ref`, `TTWebGL` |
| Installed by | `DouyinPlatformInstaller` (auto-installed by `FrameworkLifetimeScope` when both defines are active) |

## When to use

Use this assembly in a dedicated Douyin Mini Game target copy (created via **HCGF → Sync to Target Platforms** or an isolated Git worktree) to bind ByteDance TTSDK lifecycle, safe area, synchronous storage, ads, screen recording, and sidebar revisit flows.

## Setup

1. Open your isolated Douyin target copy. Never install Douyin and WeChat SDKs in the same Unity project.
2. Install the [Douyin Mini Game Unity SDK](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk) via UPM (`com.bytedance.ttsdk` or `com.bytedance.starksdk`) or `.unitypackage`.
3. Verify both scripting define symbols on WebGL:
   - `HCGF_DOUYIN_MINIGAME` — set by the Douyin target profile.
   - `HCGF_DOUYIN_SDK_INSTALLED` — auto-defined by `versionDefines` for `com.bytedance.ttsdk` / `com.bytedance.starksdk` or synced by the Editor (`PlatformBuildMenu.SyncInstalledSdkDefines`) when TTSDK assemblies (`com.bytedance.ttsdk.ref`, `TTWebGL`, `TTLitJson`, `TTSDK`, `StarkSDK`, `ttsdk.dll`) are detected.
4. Configure `PlatformSettings.rewardedAdUnitId`, `interstitialAdUnitId`, and any per-placement overrides (`rewardedPlacements`, `interstitialPlacements`).

When both symbols are defined, `FrameworkLifetimeScope.InstallPlatformOverrides` installs `DouyinPlatformInstaller` automatically after [`PlatformInstaller`](../Platform/README.md):

- Replaces `IKeyValueStorage` with `DouyinStorage`, `IPlatformService` with `DouyinPlatformService`, `IGameRecorderService` with `DouyinGameRecorderService`, and `ISidebarService` with `DouyinSidebarService`.
- Replaces `IAdProvider` with `DouyinAdProvider` if `IAdsService` is registered.
- On `UNITY_WEBGL && !UNITY_EDITOR`, registers `MiniGameSnapshotStore` as `ISaveSnapshotStore` (850 KiB per-record cap).
- Leaves `IHapticsService` on `DefaultHapticsService` unless your game registers a custom override.

### Development vs. production behavior

- `DouyinAdProvider` is annotated with `[ProductionAdapter("DouyinMiniGame")]` when `HCGF_DOUYIN_SDK_INSTALLED` is active.
- `DouyinStorage` uses `MiniGameSyncStorage` (`HcgfSyncStorage.jslib` calling `tt.getStorageSync` / `tt.setStorageSync` directly) in WebGL builds to bypass SDK write-behind caches; in Editor it delegates to `TTStorage.*Sync`.
- `DouyinPlatformService.LoginAsync` calls `TT.Login` and returns `code` in `AuthUser.AuthCode`, `anonymousCode` in `AuthUser.UserId`, and `!isLogin` in `AuthUser.IsAnonymous`. Supply a production `IAccountAuthenticator` in [`HCGF.Cloud`](../Cloud/README.md) to exchange the code on your backend.

## Usage

Game code continues to inject `HCGF.Platform` interfaces—no direct references to `HCGF.Platform.Douyin` are needed.

| Type | Implements | Behavior |
|---|---|---|
| `DouyinPlatformService` | `IPlatformService`, `IDisposable` | Runs `TT.InitSDK`; maps `TT.GetAppLifeCycle().OnShow`/`OnHide` to `AppPauseEvent` (unsubscribed in `Dispose`); computes safe area from `TT.GetSystemInfo()` (reserves at least 40 px top clearance); wraps `TT.Login`, `TT.ShareAppMessage`, `TT.TriggerGC` (non-Editor), `TT.SetKeepScreenOn`, and `Application.targetFrameRate`. |
| `DouyinStorage` | `IKeyValueStorage` | Synchronous key-value storage via `MiniGameSyncStorage` on WebGL and `TTStorage.*Sync` in Editor. |
| `DouyinAdProvider` | `IAdProvider` | Caches `TTRewardedVideoAd` per unit ID with single-subscription `OnClose`/`OnError` handlers; creates a single-use `TTInterstitialAd` per impression and destroys it on cancellation. `ShowBanner`/`HideBanner` are no-ops. |
| `DouyinGameRecorderService` | `IGameRecorderService` | Wraps `TT.GetGameRecorder()` for `StartRecording`, `StopRecording`, and `ShareRecordingAsync` (with optional title and topics). |
| `DouyinSidebarService` | `ISidebarService` | Checks `TT.GetLaunchOptionsSync().Scene == "021036"` for `LaunchedFromSidebar` and navigates via `TT.NavigateToScene` (`scene = "sidebar"`). |

## Rules

- Never install both Douyin (`TTSDK`) and WeChat (`Wx`) SDKs in one Unity project: their WebGL templates, `.jslib` plugins, and export hooks conflict.
- Never use `AuthUser.AuthCode` from `TT.Login` as a save owner ID; exchange it on your backend for a stable `account:` owner ID.
- Keep each save snapshot record under `MiniGameSnapshotStore`'s 850 KiB limit.
- For target sync, WebGL build settings, and release gates, see [Platform SDK & Release Guide](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.md).
