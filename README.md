# HCGF — Unity Hybrid-Casual Game Framework

English | [简体中文](README.zh-CN.md)

A modular, reusable, high-performance Unity framework purpose-built for **multi-platform Hybrid-Casual games** targeting:
- **Native Mobile Apps** (iOS & Android — IL2CPP, 60–120 FPS, CDN hot-patching or offline bundles)
- **WeChat Mini Games (微信小游戏)** (WebGL/WASM single-threaded, `<4 MB` first subpackage, instant streaming, `WX` SDK storage/login/ads/safe-area)
- **Douyin Mini Games (抖音小游戏)** (WebGL/WASM, `TTSDK` storage/login/ads, gameplay screen recorder viral sharing)

---

## Core Industry Tech Stack

| Layer | Library | Why Chosen for Hybrid-Casual & Mini-Games |
|---|---|---|
| **Async / Coroutine Replacement** | **UniTask** (`com.cysharp.unitask`) | Zero-allocation struct `UniTask<T>`, runs entirely on Unity's `PlayerLoop` without `System.Threading.Thread` (100% WebGL / WASM compatible). |
| **Dependency Injection (IoC)** | **VContainer** (`jp.hadashikick.vcontainer`) | 5–10x faster than Zenject, minimal reflection/codegen footprint, explicit `LifetimeScope` hierarchy, IL2CPP-friendly. |
| **Asset Management & Hot Update** | **YooAsset** (`com.tuyoogame.yooasset` 2.3.x) | First-class support for Editor simulation, Offline APK/IPA, CDN Host hot-update, and WeChat/Douyin WebGL virtual file-system caching. |
| **Reactive State Binding** | **R3** (`Cysharp.R3` + `R3.Unity`) | Next-gen reactive properties (`ReadOnlyReactiveProperty<T>`) for zero-boilerplate Model-to-Presenter UI binding without per-frame polling. |
| **Data / Config Pipeline** | `IConfigService` (**Luban** / JSON / Binary ready) | Pluggable `IConfigSource` loads config assets asynchronously during boot and releases raw `TextAsset` handles immediately. |

---

## Design Patterns Applied

1. **MVP (Model-View-Presenter — Passive View)**:
   - **Model** (`SaveableModel<TData>`): Pure C# state + `R3.ReactiveProperty<T>` streams + dirty-flag persistence.
   - **View** (`ViewBase` / `IView`): Passive `MonoBehaviour` on nested `Canvas`es; exposes `UnityEngine.UI` widgets and plays `IViewTransition` animations. Zero business logic.
   - **Presenter** (`Presenter<TView>`): Plain C# class injected via VContainer; binds Model observables to View labels and View clicks to Commands.
2. **Command Pattern (Dual Mode)**:
   - **CQRS-lite Value Commands** (`ICommandBus`, struct commands + singleton handlers + `ICommandInterceptor`): Every state mutation (`SpendCurrencyCommand`, `CompleteLevelCommand`, `ClaimAdRewardCommand`) flows through one auditable, zero-GC pipeline with automatic analytics and save triggers.
   - **Undoable & Queued Commands** (`CommandHistory` for puzzle/merge/sort undo boosters; `AsyncCommandQueue` for non-overlapping post-level reward/popup sequences).
3. **State Pattern (`IGameStateMachine`)**:
   - Async, DI-resolved macro flow (`Boot -> HomeState -> GameplayState -> ResultState -> HomeState`) with transition queuing and optional `ITickableState`.
4. **Observer Pattern (`IEventBus`)**:
   - Zero-allocation `struct` event bus safe against mid-dispatch unsubscription (`AppPauseEvent`, `CurrencyChangedEvent`, `AudioInterruptEvent`).
5. **Strategy & Adapter Pattern (`HCGF.Platform.*`, `YooInitParametersFactory`, `IKeyValueStorage`)**:
   - Swaps Native App (`PlayerPrefs`, Mock/MAX Ads, Handheld Haptics), WeChat (`WeChatWASM.WX`), and Douyin (`TTSDK.TT` + `IGameRecorderService`) without touching a single line of gameplay or UI code.
6. **Object Pool Pattern (`Pool<T>`, `IGameObjectPool`)**:
   - Frame-sliced async prewarming, VContainer `[Inject]` support on pooled prefabs, cached `IPoolable[]` components, and reference-counted YooAsset handle cleanup.
7. **Pipeline / Chain of Responsibility (`BootPipeline` + `IBootStep`)**:
   - Ordered, weighted startup steps with automatic exponential retry for network/CDN stages.

---

## Repository Layout (Two-Tier Modular Architecture)

```text
unity-hybrid-casual-game-framework/
├── Assets/
│   ├── Template/                            # Tier 2: Pluggable Hybrid-Casual Game Template Feature Kits
│   │   ├── Modules/
│   │   │   ├── Economy/                     # ID-driven InventoryModel, Energy regen, RewardBundle commands
│   │   │   ├── Monetization/                # NoAds权益, HybridAdsGate, ClaimAdReward, IAP, Funnel analytics
│   │   │   ├── LiveOps/                     # Progression, 7-day Check-In, Event-driven Quests, Offline Earnings
│   │   │   ├── UI/                          # RedDotBadgeWidget, LocalizedTextWidget, Toast, FlyingReward bursts
│   │   │   └── Debug/                       # Dev-only GM / FPS / Memory overlay (0 bytes in Release)
│   │   └── Tests/Editor/                    # Template EditMode integration tests
│   ├── Game/                                # Tier 3: Concrete Game (Bootstrap, Core, Features, Scenes/Boot.unity, Data, Art, Bundles, Editor, Tests)
│   ├── Settings/                            # Multi-platform presets (FrameworkSettings_App / MiniGame, YooAsset, Rendering)
│   ├── ThirdParty/                          # Non-UPM third-party plugins
│   ├── Packages/                            # Pre-bundled R3 1.3.1 NuGet DLLs (zero Safe Mode on fresh clone)
│   ├── Plugins/                             # Native plugins (Android / iOS / WebGL .jslib)
│   └── link.xml                             # IL2CPP managed stripping preservation
├── Sources/                                 # Outside Assets/: ConfigSource (Excel/Luban) & ArtSource (DCC masters)
├── Tools/                                   # CI/CD & mini-game export scripts
├── Docs/
│   └── ARCHITECTURE.md                      # Deep-dive architecture, data flow, and mini-game optimization guide
└── Packages/
    ├── manifest.json                        # UPM dependencies (UniTask, VContainer, YooAsset, R3.Unity)
    └── com.hcgf.framework/                  # Tier 1: Domain-Agnostic UPM Framework Package (v0.2.0)
        ├── Runtime/
        │   ├── Core/                        # EventBus, Scoped CommandBus, FSM, Pool, TimeService, OfflineRegenClock, TimerService
        │   ├── Network/                     # WebGL-safe IHttpService (UnityWebRequest + retries + JSON)
        │   ├── Assets/                      # YooAsset facade, AssetLease<T>, Scoped Pool, MemoryPressureService, PreloadService
        │   ├── Save/                        # SaveService, SaveableModel<T> (+Migrate), IntegritySerializer (HMAC), ICloudSaveSync
        │   ├── Config/                      # ConfigService, RemoteConfigService (A/B), LocalizationService
        │   ├── Audio/                       # Voice-pooled AudioService, idle-first selection, ad/pause isolation
        │   ├── UI/                          # MVP ViewBase, zero-boxing Presenter<TView,TArgs>, UIService, RedDotService, PopupQueue
        │   ├── Platform/                    # IPlatformService, AdsService (+placements), IAP, Haptics, Sidebar
        │   ├── Platform.WeChat/             # WeChat Mini Game adapter (HCGF_WECHAT_MINIGAME)
        │   ├── Platform.Douyin/             # Douyin Mini Game adapter (HCGF_DOUYIN_MINIGAME)
        │   └── Bootstrap/                   # FrameworkSettings, BootPipeline, FrameworkLifetimeScope
        ├── Editor/                          # Profile switcher (App/WeChat/Douyin) & MiniGameAssetValidator
        └── Tests/Editor/                    # Pure Framework EditMode unit tests
```

---

## Documentation

- **[Introduction & Module Index](Docs/INTRODUCTION.md)** — Full overview of the two-tier architecture and links to every module's `README.md`.
- **[Quickstart Guide](Docs/QUICKSTART.md)** — Setup in Unity `2022.3.62f3`, running the Sample, creating a new game from Template kits, and switching App / WeChat / Douyin build profiles.
- **[Architecture & Multi-Platform Guide](Docs/ARCHITECTURE.md)** — Dependency diagrams, MVP + Command + R3 data flow, UI optimization, and mini-game production checklist.
- **[Project Directory Structure Specification](Docs/PROJECT_STRUCTURE.md)** — Modular three-tier directory layout (`Sources/`, `Assets/Game/`, `Assets/Template/`, `Packages/`), scene/config/art boundaries, `.asmdef` DAG, and team collaboration rules.
- **[AGENTS.md](AGENTS.md)** — Complete development guide and hard engineering constraints for AI coding agents and human developers.

---

## Quick Start (5 Minutes)

1. Open this folder in **Unity 2022.3.62f3**. UPM packages (`UniTask`, `VContainer`, `YooAsset`, `R3.Unity`) resolve automatically, and `R3` core NuGet DLLs are pre-bundled under `Assets/Packages/`.
2. Open `Assets/Game/Scenes/Boot.unity` (pre-wired with `Game.Bootstrap.GameLifetimeScope` — [Assets/Game/README.md](Assets/Game/README.md)).
3. Press **Play**:
   - Claim your daily bonus or upgrade Tap Power on the **Home Screen** (MVP + R3 reactive bindings).
   - Spend 5 Energy to enter **Gameplay**, tap to damage the boss, and test **Undo Move** (`CommandHistory`).
   - Clear the boss to open the **Result Popup**, watch a simulated **x3 Rewarded Ad** (`ClaimAdRewardCommand`), and return to Home.
4. Switch target profiles anytime from the top menu:
   - `HCGF -> Switch Profile -> Native App (Android / iOS)`
   - `HCGF -> Switch Profile -> WeChat Mini Game (WebGL)`
   - `HCGF -> Switch Profile -> Douyin Mini Game (WebGL)`

See [Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md) for the complete architecture guide, diagrams, and WeChat/Douyin mini-game production checklist.
