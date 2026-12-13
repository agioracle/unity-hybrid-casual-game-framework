# HCGF.Platform

English | [简体中文](README.zh-CN.md)

Platform-neutral contracts and default Native App / Editor implementations for cross-platform games (iOS, Android, WebGL, WeChat Mini Game, Douyin Mini Game).

## Key Interfaces

| Interface | Responsibility |
|---|---|
| `IPlatformService` | Host lifecycle, `GetSafeArea()`, `LoginAsync`, `ShareAsync`, `TriggerGC()`, frame rate, screen wake lock. |
| `IAdsService` / `IAdProvider` | Game-facing ad facade (`AdsService`: audio interruption, interstitial cooldown, analytics) + swappable SDK provider (`MockAdProvider`, MAX, WX, TT). |
| `IIapService` | Store purchase & restore abstraction (StoreKit, Google Play, Midas, Douyin Pay). |
| `IHapticsService` | Tactile feedback (`Light`, `Medium`, `Heavy`, `Success`, `Warning`, `Failure`). |
| `IAnalyticsService` | Event & user property telemetry sink. |
| `IGameRecorderService` | Gameplay video recording (active on Douyin Mini Game, no-op elsewhere). |
| `ISidebarService` | Mini-game retention entry points (Douyin sidebar revisit / shortcut). |

`PlatformSettings` supports per-placement ad unit ID overrides (`rewardedPlacements`, `interstitialPlacements`) with fallback to default IDs.

For a dispatched rewarded ad, cancelling the observer leaves the slot busy until the host reports a terminal outcome. Use `PlatformSettings.mockRewardedResult` and `mockAdDelaySeconds` to test development outcomes.
