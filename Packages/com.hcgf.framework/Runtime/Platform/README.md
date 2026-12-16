# HCGF.Platform

[简体中文](README.zh-CN.md)

Use these interfaces in game code for the Editor, Android, iOS, WebGL, WeChat and Douyin. The platform installer selects the implementation. Check the active provider before testing a channel.

## Choose an interface

- `IPlatformService` handles lifecycle events, `GetSafeArea()`, `LoginAsync`, `ShareAsync`, `TriggerGC()`, frame rate and screen wake locks.
- `IAdsService` exposes ads to the game. `AdsService` manages audio interruptions, interstitial cooldown and analytics. `IAdProvider` separates providers such as `MockAdProvider` from SDK integrations such as MAX, WX or TT.
- `IIapService` abstracts purchase and restore callbacks for stores such as StoreKit, Google Play, Midas and Douyin Pay. Use `IPurchaseService` for verified fulfillment. A callback alone cannot prove ownership.
- `IHapticsService` provides `Light`, `Medium`, `Heavy`, `Success`, `Warning` and `Failure` feedback. `IAnalyticsService` records events and user properties.
- `IGameRecorderService` records gameplay on Douyin. Other default implementations do nothing. `ISidebarService` supports sidebar revisits and shortcuts.

## Configure ad placements

Set `rewardedPlacements` and `interstitialPlacements` in `PlatformSettings` to override the default unit IDs for specific placements. Other placements use the default IDs.

After dispatch, canceling the observer does not release the rewarded slot. The slot stays busy until the host reports a final result. Use `PlatformSettings.mockRewardedResult` and `mockAdDelaySeconds` to test development outcomes.
