# HCGF API, Boot Timeline & Event Cheatsheet

English | [简体中文](CHEATSHEET.zh-CN.md)

Single-page lookup table for human engineers and AI coding agents. Read this before wiring boot steps, UI windows, events, or custom platform services.

---

## 1. Boot Pipeline Timeline (`BootOrder`)

`BootPipeline` (`IAsyncStartable`) executes all registered `IBootStep`s sequentially in ascending `Order`, then calls `IGameEntry.OnBootCompletedAsync`.

| `Order` | Step / Constant | Retryable | What Becomes Ready After This Step | Common Pitfall to Avoid |
|---:|---|:---:|---|---|
| `0` | `BootOrder.Platform` (`PlatformBootStep`) | No | `WX.InitSDK` / `TT.InitSDK`, `IAdProvider`, `IIapService`, `SafeAreaFitter` capsule inset | Never call `WX.*` / `TT.*` inside constructors before `Order 0`. |
| `100` | `BootOrder.Assets` (`AssetsBootStep`) | **Yes** | `IAssetService` (`YooAssetService`), manifest + boot tags downloaded | Never call `IUIService.OpenAsync` or `IGameObjectPool.PrewarmAsync` before `Order 100`. |
| `199` | `BootOrder.Config - 1` (`GameConfigBootStep`) | No | Game table parsers registered on `IConfigService`; `ILocalizationService` seeded | Register table parsers **before** `BootOrder.Config` (`200`) runs `LoadAllAsync`. |
| `200` | `BootOrder.Config` (`ConfigBootStep`) | **Yes** | `IConfigService.Get<T>()` and `IRemoteConfigService` fetched | Do not call `IConfigService.Get<T>()` inside constructors. |
| `300` | `BootOrder.Save` (`SaveBootStep`) | No | `ICloudSaveSync.PullAsync` + `ISaveService.LoadAll()` (`SaveableModel.OnLoaded`) | **Never read `SaveableModel` values in constructors or `IInitializable.Initialize()`** — read in `IGameEntry` / `OnOpenAsync` or subscribe via `Observe()`. |
| `400` | `BootOrder.Services` | Custom | Optional custom post-save account/backend initialization steps | Use `Order >= 301` when your boot step depends on hydrated save data. |
| `1000` | `BootOrder.Game` -> `IGameEntry.OnBootCompletedAsync` | — | Everything initialized; start event coordinators, GM commands, and enter `HomeState` | Missing `IGameEntry` fails container build immediately with an actionable error. |

---

## 2. UI Layer & `UIWindowConfig` Selection Matrix

| `UILayer` | SortingOrder | Consumes Back (`Escape`) | Intended Usage | Recommended `UIWindowConfig` |
|---|---:|:---:|---|---|
| `Background` | `0` | Yes | Dynamic 2D/UI wallpaper behind screens | `Fullscreen = false, CacheOnClose = true, CloseOnBack = false` |
| `Screen` | `1000` | Yes | Full-screen primary views (`HomeView`, `GameplayHudView`) | `Fullscreen = true, CacheOnClose = true, CloseOnBack = false` |
| `Popup` | `2000` | **Yes** | Modal dialogs (`ShopPopupView`, `ResultPopupView`, `CheckInPopup`) | Frequent: `CacheOnClose = true`; Heavy/rare: `CacheOnClose = false`; `Fullscreen = false` |
| `Overlay` | `3000` | No | Non-modal FX (`FlyingRewardService`, tutorial hand pointers) | Managed by service or `CloseOnBack = false` |
| `Toast` | `4000` | No | Non-blocking floating messages (`ToastService`) | Managed by `IToastService` |
| `Loading` | `5000` | No | Scene transition curtains, network spinners | `Fullscreen = true, CloseOnBack = false` |

### `Presenter<TView>` Subscription Lifetimes

| Member | Lifetime | What Belongs Here |
|---|---|---|
| `Bindings` | Entire `View` instance lifetime (wired once in `OnBind()`) | `View.Button.OnClickAsObservable().Subscribe(...).AddTo(Bindings)` |
| `OpenBindings` | Cleared automatically every time the window closes (wired in `OnOpenAsync`) | `_model.Observe(...).Subscribe(...).AddTo(OpenBindings)`, `_bus.Subscribe<...>(...).AddTo(OpenBindings)` |
| `OpenToken` | Cancelled automatically when window starts closing | `await _monetization.ShowRewardedAsync("x3", onRewarded, OpenToken)` |

---

## 3. Built-in `struct` Event Catalog (`IEventBus`)

| Tier / Assembly | Event Struct | Published When | Typical Subscribers |
|---|---|---|---|
| `HCGF.Core` | `AppPauseEvent(bool IsPaused)` | `OnApplicationPause`, `WX.OnHide/OnShow`, `TT.OnHide/OnShow` | `SaveService` (sync flush on `true`), `AudioService`, `UIRoot` (`SafeAreaFitter`), `DailyCheckInModel`, `QuestTrackerModel` |
| `HCGF.Core` | `AppQuitEvent` | `OnApplicationQuit` | `SaveService.SaveDirty()` |
| `HCGF.Core` | `AudioInterruptEvent(bool Interrupted)` | Fullscreen ad starts/ends in `AdsService` | `AudioService` (`AudioListener.pause`) |
| `HCGF.Core` | `MemoryWarningEvent(int Level)` | `WX.OnMemoryWarning` (`Level = 1` when `>= 10`) | `MemoryPressureService.TrimMemoryAsync` |
| `HCGF.Core` | `BootProgressEvent(float Progress, string Description)` | Each `IBootStep` progress update (`0..1`) | Splash / Loading UI |
| `HCGF.Core` | `BootFailedEvent(string Step, Exception Exception)` | `IBootStep` exhausted all retries | Error dialog / retry prompt |
| `HCGF.Config` | `LanguageChangedEvent(string LanguageCode)` | `ILocalizationService.SetLanguage` | `LocalizedTextViewBase`, active `Presenter`s |
| `Template.Economy` | `ItemChangedEvent(string ItemId, long Delta, long Balance, string Source)` | `IEconomyService.Grant` / `TrySpend` / `TrySpendBundle` | Quest trackers, economy funnel analytics, HUD FX |
| `Template.Monetization` | `RewardedAdCompletedEvent(string Placement)` | Rewarded video completed (`AdResult.Rewarded`) | Daily quests ("Watch N ads"), BattlePass |
| `Template.Monetization` | `EntitlementGrantedEvent(string EntitlementId)` | Non-consumable IAP granted (`NoAds`, `VIP`) | Shop UI, feature unlockers |
| `Template.LiveOps` | `DailyCheckInClaimedEvent(int DayNumber)` | `ICheckInService.TryClaim` succeeds (`1..cycleDays`) | Game reward coordinator, analytics |
| `Template.LiveOps` | `QuestClaimedEvent(string QuestId)` | `IQuestService.TryClaim` succeeds | Game reward coordinator, activity chest |

---

## 4. Composition-Root Registration Helpers (`ConfigureGame`)

```csharp
// 1. Persistent Model (singleton + auto-enrolled in ISaveService)
builder.RegisterSaveable<HeroUpgradeModel>();

// 2. Direct Domain Service (prefer [Preserve] on constructor!)
builder.Register<ShopService>(Lifetime.Singleton).As<IShopService>();

// 3. Macro Flow State (singleton factory registered in GameStateRegistry)
builder.RegisterState<HomeState>();

// 4. MVP Window (Transient Presenter + UIWindowConfig registered in UIRegistry)
builder.RegisterWindow<ShopPopupPresenter>(new UIWindowConfig("UI/ShopPopupView", UILayer.Popup)
{
    CacheOnClose = false,
    Fullscreen = false,
    CloseOnBack = true,
});

// 5. Boot Handoff (MANDATORY — exactly one IGameEntry)
builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
```

---

## 5. Swappable Production Extension Seams

| Seam Interface | Default (Editor / Prototype) | Production Override Hook (`ConfigureGame` or `FrameworkLifetimeScope`) |
|---|---|---|
| `IAssetService` | `YooAssetService` (or `ProceduralSampleAssetService` in starter) | Remove `RegisterCustomAssetBackend` override to use `YooAssetService` |
| `IYooInitParametersFactory` | `DefaultYooInitParametersFactory` | Override `CreateYooParametersFactory()` for WeChat/Douyin VFS cache |
| `IAdProvider` | `MockAdProvider` (WeChat/Douyin auto-override when SDK installed) | Register `AppLovinMaxAdProvider : IAdProvider` on iOS/Android |
| `IIapService` | `MockIapService` | Register `UnityIapService` / `WeChatMidasIapService` / `DouyinPayService` |
| `IAnalyticsService` | `DebugAnalyticsService` | Register `ThinkingDataAnalyticsService` / `FirebaseAnalyticsService` |
| `IRemoteConfigService` | `RemoteConfigService` (in-memory dictionary) | Push overrides via `ApplyOverrides(...)` or register custom backend |
| `ICloudSaveSync` | `NullCloudSaveSync` | Register custom `ICloudSaveSync` (pulled automatically before `SaveService.LoadAll`) |
| `ITimeService` | `SystemTimeService` | Call `_time.SyncServerTime(serverUtcSeconds)` after login for monotonic anti-cheat time |
