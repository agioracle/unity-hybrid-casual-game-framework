# Introduction to HCGF (Hybrid-Casual Game Framework)

English | [简体中文](INTRODUCTION.zh-CN.md)

**HCGF** is a modular, reusable, high-performance Unity (`2022.3.62f3`) framework and starter template engineered for shipping **multi-platform Hybrid-Casual games** across **iOS / Android Native Apps**, **WeChat Mini Games (微信小游戏)**, and **Douyin Mini Games (抖音小游戏)** from a single codebase.

---

## 1. Two-Tier Modular Philosophy

To keep core infrastructure stable across dozens of titles while letting each game iterate freely on UI, economy, and LiveOps, HCGF is split into two cleanly separated tiers:

1. **Tier 1 — Domain-Agnostic Framework (`Packages/com.hcgf.framework`, v0.2.0)**:
   - Shipped as an embedded UPM package with **zero gameplay enums, zero UI prefabs, and zero business assumptions**.
   - Provides VContainer DI, UniTask async pipelines, YooAsset resource/memory management, Passive View MVP UI, dirty-tracking HMAC-protected saves, WebGL-safe HTTP, voice-pooled audio, and App/WeChat/Douyin platform adapters.
2. **Tier 2 — Pluggable Game Template Kits (`Assets/Template/Modules/`)**:
   - Independent `.asmdef` Feature Kits (`Economy`, `Monetization`, `LiveOps`, `UI`, `Debug`) that communicate solely through `IEventBus` and `ICommandBus`.
   - New games fork the template and pick only the kits they need—removing an unused kit is as simple as deleting its folder and removing one `Installer` line.

---

## 2. Core Guides

- **[Quickstart Guide](QUICKSTART.md)** — Open the project in Unity `2022.3.62f3`, run the Sample in 2 minutes, run EditMode tests, and build for App / WeChat / Douyin.
- **[Architecture & Multi-Platform Engineering Guide](ARCHITECTURE.md)** — Dependency DAG, unidirectional MVP + Command + R3 sequence diagrams, UI rebuild/overdraw optimizations, and mini-game production checklist.
- **[Repository Overview](../README.md)** — Top-level tech stack summary and directory layout.

---

## 3. Tier 1 — Framework Module Documentation (`Packages/com.hcgf.framework`)

| Module | Assembly | Documentation | Summary |
|---|---|---|---|
| **Core** | `HCGF.Core` | [Runtime/Core/README.md](../Packages/com.hcgf.framework/Runtime/Core/README.md) | `EventBus`, scoped `CommandBus`, `CommandHistory`, `AsyncCommandQueue`, `GameStateMachine`, `ITimeService`, `OfflineRegenClock`, `TimerService`, `Pool<T>`, `IKeyValueStorage`, `Log`. |
| **Network** | `HCGF.Network` | [Runtime/Network/README.md](../Packages/com.hcgf.framework/Runtime/Network/README.md) | WebGL/WASM-safe `IHttpService` (`UnityWebRequest` + retries + idempotency-safe `POST`). |
| **Assets** | `HCGF.Assets` | [Runtime/Assets/README.md](../Packages/com.hcgf.framework/Runtime/Assets/README.md) | YooAsset 2.3.x facade (`AssetLease<T>`), `ISceneService`, frame-budgeted scoped `GameObjectPool`, `IMemoryPressureService`, `IPreloadService`. |
| **Save** | `HCGF.Save` | [Runtime/Save/README.md](../Packages/com.hcgf.framework/Runtime/Save/README.md) | Dirty-tracking `SaveService`, `SaveableModel<T>` (`Migrate` hook), HMAC-SHA256 `IntegritySerializer`, `ICloudSaveSync`. |
| **Config** | `HCGF.Config` | [Runtime/Config/README.md](../Packages/com.hcgf.framework/Runtime/Config/README.md) | `IConfigService` (JSON / Luban ready), `IRemoteConfigService` (A/B testing), `ILocalizationService`. |
| **Audio** | `HCGF.Audio` | [Runtime/Audio/README.md](../Packages/com.hcgf.framework/Runtime/Audio/README.md) | BGM fade + auto-unload, idle-first SFX voice pool, spam throttling, isolated pause/ad-interrupt muting. |
| **UI (MVP)** | `HCGF.UI` | [Runtime/UI/README.md](../Packages/com.hcgf.framework/Runtime/UI/README.md) | Passive `ViewBase`, zero-boxing `Presenter<TView, TArgs>`, multi-layer `UIService` with occlusion culling, `SafeAreaFitter`, `IRedDotService` Trie, `IPopupQueue`. |
| **Platform** | `HCGF.Platform` | [Runtime/Platform/README.md](../Packages/com.hcgf.framework/Runtime/Platform/README.md) | Cross-platform contracts (`IPlatformService`, `IAdsService`, `IIapService`, `IHapticsService`, `IAnalyticsService`, `IGameRecorderService`, `ISidebarService`) and App/Editor defaults. |
| **Platform.WeChat** | `HCGF.Platform.WeChat` | [Runtime/Platform.WeChat/README.md](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.md) | `WeChatWASM.WX` adapter: sync storage, capsule safe area, memory warning, multi-placement ads, haptics. |
| **Platform.Douyin** | `HCGF.Platform.Douyin` | [Runtime/Platform.Douyin/README.md](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.md) | `TTSDK.TT` adapter: sync storage, ads, `DouyinGameRecorderService`, `DouyinSidebarService`. |
| **Bootstrap** | `HCGF.Bootstrap` | [Runtime/Bootstrap/README.md](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.md) | `FrameworkSettings`, ordered retryable `BootPipeline`, and `FrameworkLifetimeScope`. |
| **Editor** | `HCGF.Editor` | [Editor/README.md](../Packages/com.hcgf.framework/Editor/README.md) | One-click App / WeChat / Douyin profile switcher, settings preset generator, and `MiniGameAssetValidator`. |

---

## 4. Tier 2 & Tier 3 — Game Template Feature Kits & Starter Game (`Assets/`)

| Kit / Module | Assembly | Documentation | Summary |
|---|---|---|---|
| **Template.Economy** | `HCGF.Template.Economy` | [Economy/README.md](../Assets/Template/Modules/Economy/README.md) | String-ID `InventoryModel`, `OfflineRegenClock` energy recovery, `GrantRewardBundleCommand`, `ItemChangedEvent`. |
| **Template.Monetization** | `HCGF.Template.Monetization` | [Monetization/README.md](../Assets/Template/Modules/Monetization/README.md) | `NoAds` entitlement, `HybridAdsGate` (NoAds + Remote Config), `ClaimAdRewardCommand`, `PurchaseNoAdsCommand`, auto funnel analytics. |
| **Template.LiveOps** | `HCGF.Template.LiveOps` | [LiveOps/README.md](../Assets/Template/Modules/LiveOps/README.md) | Level progression & win streaks, 7-day check-in, event-driven daily quests, offline idle earnings—all auto-wired to `IRedDotService`. |
| **Template.UI** | `HCGF.Template.UI` | [UI/README.md](../Assets/Template/Modules/UI/README.md) | `RedDotBadgeWidget`, `LocalizedTextWidget`, zero-prefab `ToastService`, pooled `FlyingRewardService`. |
| **Template.Debug** | `HCGF.Template.Debug` | [Debug/README.md](../Assets/Template/Modules/Debug/README.md) | Dev-only collapsible FPS/Memory pill + GM cheat overlay (`0 bytes` in Release builds). |
| **Starter Game** | `Game.Bootstrap` / `Game.Core` / `Game.Gameplay` / `Game.Features` | [Assets/Game/README.md](../Assets/Game/README.md) | Zero-asset runnable Hybrid-Casual starter game organized by the three-tier directory spec, combining Tier 1 Framework + all 5 Tier 2 Feature Kits. |
