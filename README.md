# HCGF — Unity Hybrid-Casual Game Framework

English | [简体中文](README.zh-CN.md)

A modular, reusable, high-performance Unity (`2022.3.62f3`) framework and three-tier starter project purpose-built for **multi-platform Hybrid-Casual games** targeting:
- **Native Mobile Apps** (iOS & Android — IL2CPP, 60–120 FPS, CDN hot-patching or offline bundles)
- **WeChat Mini Games (微信小游戏)** (WebGL/WASM single-threaded, `<4 MB` first package, on-demand streaming, `WX` sync storage/login/ads/capsule safe-area/memory warnings)
- **Douyin Mini Games (抖音小游戏)** (WebGL/WASM, `TTSDK` sync storage/login/ads, gameplay video recorder sharing, sidebar revisit entry)

Use **HCGF → Create Game** to initialize this checkout. Select any combination under **Target Platforms** or leave it blank. Refresh all platform copies from the main project with **HCGF → Sync to Target Platforms → Sync All**. See the [quickstart](Docs/QUICKSTART.md).

---

## Core Industry Tech Stack

| Layer | Library | Why Chosen for Hybrid-Casual & Mini-Games |
|---|---|---|
| **Async Model** | **UniTask** (`com.cysharp.unitask`) | Zero-allocation struct `UniTask<T>` running 100% on Unity's main-thread `PlayerLoop` without `System.Threading.Thread` (WebGL / WASM safe). |
| **Dependency Injection (IoC)** | **VContainer** (`jp.hadashikick.vcontainer`) | Lightweight explicit `LifetimeScope` composition isolated strictly to `*Installer` / `Bootstrap`, keeping domain code pure C# and IL2CPP-stripping friendly. |
| **Asset Management & Hot Update** | **YooAsset** (`com.tuyoogame.yooasset` 2.3.x) | Unified support for Editor simulation, Offline APK/IPA, CDN Host hot-update, and WeChat/Douyin WebGL virtual file-system caching behind `IAssetService`. |
| **Reactive State Binding** | **R3** (`Cysharp.R3` + `R3.Unity`) | High-performance `ReadOnlyReactiveProperty<T>` streams for zero-polling Model-to-Presenter UI binding. |
| **Data / Config Pipeline** | `IConfigService` (**Luban** / JSON / Binary ready) | Parallel boot-time parsing that immediately releases raw `TextAsset` handles to minimize resident memory. |

---

## Design Principles & Patterns

1. **Three-Tier Unidirectional Architecture**: Domain-Agnostic UPM Framework (`Tier 1`) -> Policy-Free Template Feature Kits (`Tier 2`) -> Concrete Game Vertical Slices (`Tier 3`).
2. **Passive View MVP + Direct Domain Services**:
   - **Model** (`SaveableModel<TData>`): Pure C# state + `R3` reactive properties + dirty-flag `.bak`-safe persistence.
   - **Domain Service**: Direct C# methods (`IEconomyService.TrySpend`, `ICheckInService.TryClaim`, `IMonetizationService.ShowRewardedAsync`) for 90% of business logic—`F12` jumps straight to implementation with zero CQRS generic bloat.
   - **View** (`ViewBase`): Passive `MonoBehaviour` on nested `Canvas`es (`Canvas.enabled` visibility, zero `SetActive` rebuild spikes).
   - **Presenter** (`Presenter<TView, TArgs>`): Pure C# class binding `View` inputs (`Bindings`), `Model` streams (`OpenBindings`), and `OpenToken` cancellation.
3. **Pragmatic Command Pattern**: Reserved strictly for genuine **Undo/Redo** (`IUndoableCommand` + `CommandHistory`), **serialized async sequences** (`AsyncCommandQueue`), or optional cross-cutting interceptor pipelines (`ICommandBus`).
4. **Queued Async State Machine (`IGameStateMachine`)**: Deterministic macro flow (`HomeState -> GameplayState -> ResultState -> HomeState`).
5. **Zero-Allocation Struct EventBus (`IEventBus`)**: Array-indexed O(1) dispatch safe against mid-publish unsubscription.
6. **Multi-Platform Adapter & Poka-Yoke Guardrails**: Build-time `MiniGameAssetValidator` + `HcgfBuildPreprocessor` catch IL2CPP constructor stripping, `IObjectResolver` leaks, forbidden `Resources/`, multi-scene mistakes, and default Release save salts before export.

---

## Repository Layout (Three-Tier Architecture)

```text
unity-hybrid-casual-game-framework/
├── Packages/
│   ├── manifest.json                        # Locked UPM dependencies (UniTask, VContainer, YooAsset, R3.Unity)
│   └── com.hcgf.framework/                  # [Tier 1] Domain-Agnostic UPM Framework Package (v0.2.0)
│       ├── Runtime/                         # Core, Network, Assets, Save, Config, Audio, UI, Platform(.WeChat/.Douyin), Bootstrap
│       ├── Editor/                          # Profile switcher (App/WeChat/Douyin) & MiniGameAssetValidator + BuildPreprocessor
│       └── Tests/Editor/                    # Framework EditMode unit tests (HCGF.Tests)
├── Assets/
│   ├── Template/                            # [Tier 2] Policy-Free, Mutually Decoupled Feature Kits
│   │   ├── Modules/
│   │   │   ├── Economy/                     # String-ID InventoryModel, atomic TrySpendBundle, multi-resource regen
│   │   │   ├── Monetization/                # Generic ShowRewardedAsync, PurchaseProductAsync, entitlements & cooldown gate
│   │   │   ├── LiveOps/                     # Timezone-aware DailyCheckInModel & QuestTrackerModel kernels + RedDot sync
│   │   │   ├── UI/                          # Prefab-customizable ToastService & bezier FlyingRewardService
│   │   │   └── Debug/                       # Extensible IDebugCommandRegistry + dev-only GM overlay (0 bytes in Release)
│   │   └── Tests/Editor/                    # Template EditMode unit tests (HCGF.Template.Tests)
│   ├── Game/                                # Neutral startup and authoring tools
│   ├── Settings/                            # Multi-platform presets (FrameworkSettings_App / MiniGame)
│   ├── Packages/                            # Pre-bundled R3 1.3.1 NuGet DLLs (zero Safe Mode on fresh clone)
│   └── link.xml                             # Minimal IL2CPP preservation
├── Sources/                                 # Outside Assets/: ConfigSource (JSON/Excel/Luban) & ArtSource (raw DCC files)
├── Samples/Classic/                         # Independent examples and gameplay tests for Tools/create_sample.py
├── Tools/                                   # Isolated mini-game workspace sync & CI/CD helper scripts
├── .agents/skills/                          # Workspace AI Agent skills (feature scaffolding, config pipeline, mini-game verification)
├── Docs/                                    # Bilingual (EN / zh-CN) engineering guides, cookbooks, and release checklists
└── AGENTS.md                                # Authoritative guide & hard constraints for AI agents and developers
```

---

## Documentation Map

- **[Introduction & Module Index](Docs/INTRODUCTION.md)** — Three-tier overview and index of all 18 module `README`s.
- **[Quickstart Guide](Docs/QUICKSTART.md)** — Run the starter game in 2 minutes, execute tests, scaffold features, and switch build profiles.
- **[API, Boot Timeline & Event Cheatsheet](Docs/CHEATSHEET.md)** — Single-page reference for `BootOrder`, `UILayer` matrix, built-in events, and extension seams.
- **[Architecture & Multi-Platform Guide](Docs/ARCHITECTURE.md)** — Dependency DAG, MVP + Domain Service + R3 data flow, and WebGL optimization rules.
- **[Project Directory Structure Specification](Docs/PROJECT_STRUCTURE.md)** — Scene/config/art asset routing, `.asmdef` boundaries, and team ownership.
- **[Feature Development Cookbook](Docs/FEATURE_COOKBOOK.md)** — End-to-end copy-pasteable recipes (new feature slice, popup queue, object pooling, configs, save migration).
- **[YooAsset, Fonts & Subpackage Guide](Docs/ASSET_AND_YOOASSET_GUIDE.md)** — Graduating from procedural demo to YooAsset bundles, WeChat/Douyin VFS caching, and CJK TMP fonts.
- **[Platform SDK & Mini-Game Release Guide](Docs/PLATFORM_SDK_AND_RELEASE.md)** — Integrating real Ads/IAP/Analytics SDKs, isolated WeChat/Douyin workspaces, and store/review compliance.
- **[Troubleshooting & QA Checklist](Docs/TROUBLESHOOTING_AND_QA.md)** — Common WebGL/IL2CPP/DI failure fixes plus Artist/Designer/QA pre-release checklists.
- **[AGENTS.md](AGENTS.md)** — Hard architectural constraints and coding rules for AI coding agents and human engineers.
