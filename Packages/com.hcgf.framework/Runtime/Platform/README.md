# HCGF.Platform

[简体中文](README.zh-CN.md)

Platform service interfaces, default Editor/App implementations, ad orchestration, and the mini-game synchronous storage bridge for HCGF. Game code depends on these interfaces instead of calling platform SDKs directly.

| | |
|---|---|
| Assembly | `HCGF.Platform` (namespace `HCGF.Platform`) |
| Depends on | `HCGF.Core`, `UniTask`, `VContainer` |
| Installed by | `PlatformInstaller` (always included; module ID `platform` in Create Game), optional `AdsInstaller` (module ID `ads`) |

## When to use

Use `HCGF.Platform` in every HCGF game to access host lifecycle, safe area, login, sharing, haptics, analytics, ads, gameplay recording, sidebar revisits, and key-value storage across Editor, Android, iOS, WebGL, WeChat, and Douyin.

## Setup

`FrameworkLifetimeScope` installs `PlatformInstaller(PlatformSettings, installAds)` automatically. `PlatformInstaller` registers:

- `PlayerPrefsStorage` (`IKeyValueStorage`) and `AppPlatformService` (`IPlatformService`)
- `DefaultHapticsService` (`IHapticsService`) and `DebugAnalyticsService` (`IAnalyticsService`)
- `NullGameRecorderService` (`IGameRecorderService`) and `NullSidebarService` (`ISidebarService`)
- `PlatformBootStep` (`BootOrder.Platform`)

When `installAds` is `true`, `PlatformInstaller` also runs `AdsInstaller`, which registers `AdsService` (`IAdsService`, `IAdsReadiness`), `AdsBootStep` (`BootOrder.Platform + 1`), and a shutdown drain step (order `1030`).

The installer adds `MockAdProvider` only when no `IAdProvider` is registered. Later platform overrides still apply. Query the optional probe on the selected `IAdsService`. If absent, display unknown, keep the service and use the result of an explicit request. Directly injected `IAdsReadiness` returns `Unavailable` with reason `readiness_unknown` for a missing probe. For a custom facade use `installAds: false` and own its startup and shutdown. Installing the default facade over an existing `IAdsService` binding raises a duplicate registration error.

On WeChat and Douyin WebGL builds, [`WeChatPlatformInstaller`](../Platform.WeChat/README.md) or [`DouyinPlatformInstaller`](../Platform.Douyin/README.md) overrides these bindings and registers `MiniGameSnapshotStore` (850 KiB per-record limit), which calls `MiniGameSyncStorage` (`Plugins/HcgfSyncStorage.jslib`) directly so saves bypass SDK write-behind caches.

### Development vs. production adapters

| Type | Role | Production requirement |
|---|---|---|
| `MockAdProvider` | Simulates rewarded/interstitial ads using `PlatformSettings.mockAdDelaySeconds` and `mockRewardedResult`. | Replace with a real `IAdProvider` (e.g. MAX, AdMob, `WeChatAdProvider`, `DouyinAdProvider`). |
| `MockIapService` | Simulates `IIapService` purchases in Editor/Development builds. | Do not ship; use [`HCGF.Purchases`](../Purchases/README.md) with a real store channel, or `NullIapService` for ad-only builds. |
| `AppPlatformService.LoginAsync` | Generates a local anonymous GUID in `IKeyValueStorage`. | Exchange real platform auth codes on your backend via [`HCGF.Cloud`](../Cloud/README.md). |
| `DebugAnalyticsService` | Logs events via `Log.Info` in Editor/Development builds. | Replace with a production `IAnalyticsService` sink. |

`PlatformSettings.releaseAdsPolicy` and `releaseIapPolicy` default to `ReleaseMockPolicy.FailClosedInRelease`: mocks run in Editor and Development builds, but return `NotReady` / failure in Release builds. Switch to `ReleaseMockPolicy.RequireProductionAdapter` before commercial launch so build validation rejects unreplaced mocks.

## Usage

| Type | Purpose |
|---|---|
| `IPlatformService` | `Kind`, `IsMiniGame`, `GetSafeArea()`, `InitializeAsync`, `LoginAsync`, `ShareAsync`, `TriggerGC()`, frame rate, and wake lock. |
| `IAdsService` / `AdsService` | Publishes `AudioInterruptEvent`, tracks analytics and exposes `IAdsReadiness`. Only `TryShowInterstitialAsync` checks `interstitialCooldownSeconds`. Direct display still checks contention and readiness. Neither entry reads kit ad removal or remote switches. |
| `IAdProvider` | Platform-specific ad SDK adapter behind `AdsService`. |
| `IIapService` | Low-level store purchase/restore callback interface. Use `HCGF.Core.IPurchaseService` in [`HCGF.Purchases`](../Purchases/README.md) for verified fulfillment. |
| `IHapticsService` | Tactile feedback (`Light`, `Medium`, `Heavy`, `Success`, `Warning`, `Failure`) with persisted `Enabled` toggle. |
| `IAnalyticsService` | Event and user-property telemetry sink. |
| `IGameRecorderService` | Gameplay video recording and sharing (active on Douyin; no-op elsewhere). |
| `ISidebarService` | Mini-game sidebar revisit detection and navigation (active on Douyin; no-op elsewhere). |
| `MiniGameSyncStorage` / `MiniGameSnapshotStore` | Direct synchronous `wx`/`tt` storage bridge (`HcgfSyncStorage.jslib`) and `ISaveSnapshotStore` for mini-game WebGL builds. |
| `PlatformSettings` | Frame rate, wake lock, release mock policies, interstitial cooldown, default ad unit IDs, and per-placement overrides (`rewardedPlacements`, `interstitialPlacements`). |

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Platform;

public sealed class RewardedAdHelper
{
    private readonly IAdsService _ads;

    public RewardedAdHelper(IAdsService ads) => _ads = ads;
    public CapabilityReadiness? Inspect(string placement)
        => (_ads as IAdsReadiness)?.GetRewardedReadiness(placement);

    public async UniTask<bool> TryWatchAsync(string placement, CancellationToken ct)
    {
        if (Inspect(placement)?.IsReady == false)
            return false;

        var result = await _ads.ShowRewardedAsync(placement, ct);
        return result == AdResult.Rewarded;
    }
}
```

## Rules

- Never call `WeChatWASM`, `TTSDK`, or native ad/IAP SDKs directly from gameplay code; always go through `HCGF.Platform` interfaces.
- Configure placement-specific unit IDs in `PlatformSettings.rewardedPlacements` / `interstitialPlacements` and list mandatory placements in `requiredRewardedPlacements` / `requiredInterstitialPlacements`.
- After rewarded or interstitial dispatch, canceling the UI `CancellationToken` ends only the wait. `AdsService` holds the slot and audio interruption until the host finishes. Adapters must return a terminal result for every impression.
- A display request reserves the slot before probing provider readiness. Cancellation or shutdown during the audio interruption notification restores audio and prevents provider dispatch. There is no initial cooldown.
- Inspect the selected `IAdsService` for optional capabilities. `IInterstitialReadiness.GetInterstitialReadiness` checks direct display readiness without platform cooldown or audio interruption. For kit-owned requests, `IGuardedAdDisplay.ShowGuardedAsync` checks the request synchronously after readiness and audio callbacks. A false check restores audio and returns `NotReady` without display or cooldown. Do not probe recursively while the slot is occupied.
- Never grant paid items directly from an `IIapService` callback alone; callbacks do not prove ownership or survive crashes without [`HCGF.Purchases`](../Purchases/README.md).
- Test `AdResult.Dismissed` and `AdResult.NotReady` flows in Editor/Development builds by setting `PlatformSettings.mockRewardedResult`.

## Tests

- [AdsReliabilityTests.cs](../../Tests/Editor/AdsReliabilityTests.cs) — verifies rewarded slot isolation after observer cancellation, readiness states during init failure and shutdown, `mockRewardedResult` outcomes, and resilience when audio/analytics listeners throw.
