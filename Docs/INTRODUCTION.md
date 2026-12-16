# Introduction to HCGF (Hybrid-Casual Game Framework)

English | [简体中文](INTRODUCTION.zh-CN.md)

The root hosts neutral startup and creation tools. Full gameplay and directory examples refer to `Samples/Classic`. New projects create populated folders on demand and default to a settings table and startup text. See [Quickstart](QUICKSTART.md).

**HCGF** is a modular, reusable, high-performance Unity (`2022.3.62f3`) framework, feature-kit suite, and starter project engineered for shipping **multi-platform Hybrid-Casual games** across **iOS / Android Native Apps**, **WeChat Mini Games (微信小游戏)**, and **Douyin Mini Games (抖音小游戏)** from a single codebase.

---

## 1. Three-Tier Modular Philosophy

To keep core infrastructure stable across multiple titles while letting each game customize economy, progression, UI, and LiveOps without framework forks, HCGF enforces strict unidirectional boundaries across three tiers:

1. **Tier 1 — Domain-Agnostic Framework (`Packages/com.hcgf.framework`, v0.2.0)**:
   - Shipped as an embedded UPM package with **zero gameplay enums, zero UI prefabs, and zero business assumptions**.
   - Provides composition-root-isolated VContainer wiring, UniTask `PlayerLoop` async pipelines, YooAsset resource/memory/preload services, Passive View MVP UI + `RedDotService` + `PopupQueue`, dirty-tracking `.bak`-safe HMAC saves, WebGL-safe HTTP, voice-pooled audio, and App/WeChat/Douyin platform adapters.
2. **Tier 2 — Policy-Free Game Template Kits (`Assets/Template/Modules/`)**:
   - 5 mutually independent `.asmdef` kits (`Economy`, `Monetization`, `LiveOps`, `UI`, `Debug`) with zero cross-kit dependencies.
   - Provide reusable state machines and domain services without hardcoding reward formulas or stage topologies—unneeded kits can be deleted cleanly by removing one `Installer` line.
3. **Tier 3 — Concrete Game Vertical Slices (`Assets/Game/`)**:
   - Owns `Bootstrap/` (the sole composition root), `Core/` (cross-feature contracts, events, and generated config schemas), `Shared/` (reusable prefabs/widgets), and peer-isolated `Features/<Name>/` (`Home`, `Gameplay`, `Result`, `HeroUpgrade`, `Progression`, `Shop`).

---

## 2. Core Engineering & Production Guides

- **[Quickstart Guide](QUICKSTART.md)** — Run the starter game in 2 minutes, execute EditMode/PlayMode tests, scaffold features, and switch App / WeChat / Douyin build profiles.
- **[API, Boot Timeline & Event Cheatsheet](CHEATSHEET.md)** — Fast lookup for `BootOrder`, `UILayer` settings, built-in `struct` events, and DI registration extensions.
- **[Architecture & Multi-Platform Engineering Guide](ARCHITECTURE.md)** — Dependency DAG, unidirectional MVP + Domain Service + R3 data flow, UI optimizations, and mini-game checklist.
- **[Project Directory Structure Specification](PROJECT_STRUCTURE.md)** — Scene strategy, config data flow, art sub-asset vs YooAsset entry routing, and `.asmdef` boundaries.
- **[Feature Development Cookbook](FEATURE_COOKBOOK.md)** — Copy-pasteable recipes for vertical feature slices, popup sequences, gameplay pooling/undo, configs, and save migrations.
- **[YooAsset, Fonts & Subpackage Guide](ASSET_AND_YOOASSET_GUIDE.md)** — Switching from procedural demo to real YooAsset bundles, mini-game VFS caching, and WebGL CJK fonts.
- **[Platform SDK & Mini-Game Release Guide](PLATFORM_SDK_AND_RELEASE.md)** — Real Ads/IAP/Analytics SDK adapters, isolated mini-game build workspaces, and WeChat/Douyin review compliance.
- **[Troubleshooting & QA Checklist](TROUBLESHOOTING_AND_QA.md)** — Diagnosis for WebGL/IL2CPP/DI pitfalls plus Artist, Designer, and QA pre-release checklists.

---

## 3. Tier 1 — Framework Module Reference (`Packages/com.hcgf.framework`)

| Module | Assembly | Documentation | Core Responsibilities |
|---|---|---|---|
| **Core** | `HCGF.Core` | [Runtime/Core/README.md](../Packages/com.hcgf.framework/Runtime/Core/README.md) | `EventBus`, `CommandHistory`, `AsyncCommandQueue`, scoped `CommandBus`, `GameStateMachine`, `ITimeService`, `OfflineRegenClock`, `TimerService`, `Pool<T>`, `IKeyValueStorage`, `Log`. |
| **Rewind** | `HCGF.Rewind` | [Runtime/Rewind/README.md](../Packages/com.hcgf.framework/Runtime/Rewind/README.md) | Fixed-step snapshots, preview, cancel and branch commits. |
| **UtilityAI** | `HCGF.UtilityAI` | [Runtime/UtilityAI/README.md](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.md) | Fixed and curve scoring, selection and action lifecycle. |
| **Network** | `HCGF.Network` | [Runtime/Network/README.md](../Packages/com.hcgf.framework/Runtime/Network/README.md) | WebGL/WASM-safe `IHttpService` (`UnityWebRequest` + transient retries + idempotency-safe `POST`). |
| **Assets** | `HCGF.Assets` | [Runtime/Assets/README.md](../Packages/com.hcgf.framework/Runtime/Assets/README.md) | YooAsset 2.3.x facade (`AssetLease<T>`), `ISceneService`, frame-budgeted `GameObjectPool`, `IMemoryPressureService`, `IPreloadService`. |
| **Save** | `HCGF.Save` | [Runtime/Save/README.md](../Packages/com.hcgf.framework/Runtime/Save/README.md) | Dirty-tracking `SaveService`, `.bak`-safe `SaveableModel<T>` (`Migrate` hook), HMAC-SHA256 `IntegritySerializer`, `ICloudSaveSync`. |
| **Config** | `HCGF.Config` | [Runtime/Config/README.md](../Packages/com.hcgf.framework/Runtime/Config/README.md) | `IConfigService` (JSON / Luban ready), `IRemoteConfigService` (A/B overrides), `ILocalizationService`. |
| **Audio** | `HCGF.Audio` | [Runtime/Audio/README.md](../Packages/com.hcgf.framework/Runtime/Audio/README.md) | BGM cross-fade + auto-unload, idle-first SFX voice pool, spam throttling, pause/ad-interrupt muting. |
| **UI (MVP)** | `HCGF.UI` | [Runtime/UI/README.md](../Packages/com.hcgf.framework/Runtime/UI/README.md) | Passive `ViewBase`, `Presenter<TView, TArgs>`, multi-layer `UIService` with occlusion culling, `SafeAreaFitter`, `IRedDotService` Trie, `RedDotViewBase`, `LocalizedTextViewBase`, `IPopupQueue`. |
| **Platform** | `HCGF.Platform` | [Runtime/Platform/README.md](../Packages/com.hcgf.framework/Runtime/Platform/README.md) | Cross-platform contracts (`IPlatformService`, `IAdsService`, `IIapService`, `IHapticsService`, `IAnalyticsService`, `IGameRecorderService`, `ISidebarService`) and App/Editor defaults. |
| **Platform.WeChat** | `HCGF.Platform.WeChat` | [Runtime/Platform.WeChat/README.md](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.md) | `WeChatWASM.WX` adapter: sync storage, capsule safe area, memory warning, multi-placement rewarded/interstitial ads, haptics. |
| **Platform.Douyin** | `HCGF.Platform.Douyin` | [Runtime/Platform.Douyin/README.md](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.md) | `TTSDK.TT` adapter: sync storage, rewarded/interstitial ads, `DouyinGameRecorderService`, `DouyinSidebarService`. |
| **Bootstrap** | `HCGF.Bootstrap` | [Runtime/Bootstrap/README.md](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.md) | `FrameworkSettings`, ordered retryable `BootPipeline`, and `FrameworkLifetimeScope`. |
| **Editor** | `HCGF.Editor` | [Editor/README.md](../Packages/com.hcgf.framework/Editor/README.md) | One-click App / WeChat / Douyin profile switcher, preset generator, `MiniGameAssetValidator`, and `HcgfBuildPreprocessor`. |

---

## 4. Tier 2 & Tier 3 — Template Feature Kits & Starter Game (`Assets/`)

| Kit / Module | Assembly | Documentation | Core Responsibilities |
|---|---|---|---|
| **Template.Economy** | `HCGF.Template.Economy` | [Economy/README.md](../Assets/Template/Modules/Economy/README.md) | String-ID `InventoryModel`, `IEconomyService` (`Grant`, `TrySpend`, atomic `TrySpendBundle`), multi-resource `RegenRule` + dynamic `maxCapacityProvider`, `ItemChangedEvent`. |
| **Template.Monetization** | `HCGF.Template.Monetization` | [Monetization/README.md](../Assets/Template/Modules/Monetization/README.md) | Policy-free `IMonetizationService`: `ShowRewardedAsync(placement, operationId, prepareReward)`, `PurchaseProductAsync`, generic entitlements (`HasNoAds`), `interstitialGate`, and clock-rollback-safe cooldowns. |
| **Template.LiveOps** | `HCGF.Template.LiveOps` | [LiveOps/README.md](../Assets/Template/Modules/LiveOps/README.md) | Independent timezone-aware `DailyCheckInModel` (`ICheckInService`) and `QuestTrackerModel` (`IQuestService`) kernels with UI-independent reactive claim state and overnight resume sync. |
| **Template.UI** | `HCGF.Template.UI` | [UI/README.md](../Assets/Template/Modules/UI/README.md) | Customizable `ToastViewBase` / `IToastService` and pooled bezier `IFlyingRewardService` (`FlyingRewardRequest` arrival callbacks). |
| **Template.Debug** | `HCGF.Template.Debug` | [Debug/README.md](../Assets/Template/Modules/Debug/README.md) | Extensible `IDebugCommandRegistry` + collapsible dev-only GM / FPS / Memory overlay (`0 bytes` in Release builds). |
| **Starter Game (Tier 3)** | `Game.Bootstrap` / `Game.Core` / `Game.Gameplay` / `Game.Features` | [Assets/Game/README.md](../Samples/Classic/Assets/Game/README.md) | Peer-decoupled zero-asset runnable Hybrid-Casual starter game demonstrating `Boot -> Home -> Shop -> Gameplay -> Result` end-to-end. |
