# AGENTS.md — HCGF Project Development Guide & Hard Constraints

This document is the authoritative engineering guide for both **AI coding agents** and **human developers** working on projects built with **HCGF (Unity Hybrid-Casual Game Framework)** and its **Game Template Feature Kits**.

> **Authoritative Reference Docs**:
> - API, Boot Timeline & Event Cheatsheet: [Docs/CHEATSHEET.md](Docs/CHEATSHEET.md) ([简体中文](Docs/CHEATSHEET.zh-CN.md))
> - Architecture & Multi-Platform Guide: [Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md) ([简体中文](Docs/ARCHITECTURE.zh-CN.md))
> - Directory Structure Specification: [Docs/PROJECT_STRUCTURE.md](Docs/PROJECT_STRUCTURE.md) ([简体中文](Docs/PROJECT_STRUCTURE.zh-CN.md))
> - Feature Development Cookbook: [Docs/FEATURE_COOKBOOK.md](Docs/FEATURE_COOKBOOK.md) ([简体中文](Docs/FEATURE_COOKBOOK.zh-CN.md))
> - YooAsset, Fonts & Subpackage Guide: [Docs/ASSET_AND_YOOASSET_GUIDE.md](Docs/ASSET_AND_YOOASSET_GUIDE.md) ([简体中文](Docs/ASSET_AND_YOOASSET_GUIDE.zh-CN.md))
> - SDK Integration & Mini-Game Release Guide: [Docs/PLATFORM_SDK_AND_RELEASE.md](Docs/PLATFORM_SDK_AND_RELEASE.md) ([简体中文](Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md))
> - Troubleshooting & QA Checklist: [Docs/TROUBLESHOOTING_AND_QA.md](Docs/TROUBLESHOOTING_AND_QA.md) ([简体中文](Docs/TROUBLESHOOTING_AND_QA.zh-CN.md))
> - Module Index & Quickstart: [Docs/INTRODUCTION.md](Docs/INTRODUCTION.md) | [Docs/QUICKSTART.md](Docs/QUICKSTART.md)

---

## 1. Environment & Core Tech Stack

- **Unity Version**: Locked to **Unity `2022.3.62f3`**.
- **Target Platforms**: Native Mobile Apps (iOS / Android IL2CPP), WeChat Mini Games (WebGL/WASM), and Douyin Mini Games (WebGL/WASM).
- **Mandatory Core Libraries**:
  - **Async**: `UniTask` (`Cysharp.Threading.Tasks`) — main-thread `PlayerLoop` async only.
  - **DI**: `VContainer` — lightweight explicit `LifetimeScope` registration.
  - **Assets**: `YooAsset` (`2.3.x`) behind `IAssetService` / `ISceneService`.
  - **Reactive UI Binding**: `R3` (`ReadOnlyReactiveProperty<T>` + `R3.Unity`).
- **Workspace Safety**: Never run headless Unity CLI (`-batchmode`) against a project directory currently open in the desktop Unity Editor (Unity enforces a single-instance lock). Run isolated tests/exports in dedicated isolated project directories or git worktrees.

---

## 2. Three-Tier Architecture & Dependency Boundaries

Strict **unidirectional** dependencies are enforced by `.asmdef` files:

```text
Tier 3: Concrete Game (Assets/Game/)
   Game.Bootstrap -> Game.Gameplay / Game.Features -> Game.Core
        │
        ▼
Tier 2: Game Template Feature Kits (Assets/Template/Modules/)
   Economy | Monetization | LiveOps | UI | Debug
        │
        ▼
Tier 1: Domain-Agnostic Framework (Packages/com.hcgf.framework/)
   Bootstrap -> UI / Audio / Save / Config / Assets / Network / Platform.* -> Core
```

### Hard Architecture Rules
1. **Never put game-specific business logic in `Packages/com.hcgf.framework/`**. The framework must remain 100% domain-agnostic and reusable across games.
2. **Never reference `Assets/Template/` from `Packages/com.hcgf.framework/`**.
3. **Never create circular dependencies between peer features** under `Assets/Game/Features/`. Communicate across peer features strictly via `IEventBus` `struct` events or shared contracts in `Game.Core`.
4. **Never reference YooAsset, WeChatWASM, or TTSDK directly from game code**. Always go through `IAssetService`, `ISceneService`, `IPlatformService`, `IAdsService`, `IHapticsService`, `IGameRecorderService`, `ISidebarService`, and `IKeyValueStorage`.

---

## 3. Project Directory Structure Rules

Follow [Docs/PROJECT_STRUCTURE.md](Docs/PROJECT_STRUCTURE.md) strictly when creating any new file or asset:

- **`Sources/` (Outside `Assets/`)**:
  - `Sources/ConfigSource/`: Excel / Luban source spreadsheets & export scripts.
  - `Sources/ArtSource/`: Raw DCC files (`.psd`, `.blend`, `.max`, `.aep`, uncompressed master audio). Never place raw DCC files or Excel files inside `Assets/`.
- **`Assets/Editor/`**: Project management tools in the Editor-only `HCGF.Project.Editor` assembly. Keep it independent of game and template assemblies. The host wizard and its tests live in `Creation/` until initialization. Platform tools, optional config export and build checks live here. Keep package-level build and validation APIs in `Packages/com.hcgf.framework/Editor/`. Douyin's `StarkBuilderSetting.asset` and its metadata belong only to the Douyin copy.
- **`Assets/Game/`**:
  - `Bootstrap/`: Only `GameLifetimeScope` (subclassing `FrameworkLifetimeScope`), `GameEntry` (`IGameEntry`), `GameFlowNavigator` (`IGameFlowNavigator`), and boot registration steps (`GameConfigBootStep`).
  - `Core/`: Cross-feature contracts, shared events, and `Core/Configs/Generated/` (auto-generated C# config schemas — never hand-edit).
  - `Features/<FeatureName>/`: Vertical feature slices organized as `Scripts/` + `Prefabs/` (large slices like `Gameplay/` group `Scripts/{Core,Entities,UI}/` and hold `Levels/` or `Scenes/`).
    - Gameplay `.unity` scenes under `Features/Gameplay/Scenes/` must **NEVER** be added to Unity `Build Settings` (they are loaded via `ISceneService`).
  - `Shared/`: Sibling to `Features/` holding cross-feature reusable entry assets (`Prefabs/`: common popups, Toast, FlyingReward, shared fonts & base atlases) and shared UI widgets (`Scripts/`).
  - `Scenes/Boot.unity`: **The ONLY scene checked in Unity `Build Settings`**. Must contain only `Main Camera` + `GameLifetimeScope`.
  - `Data/`: In-package config data (`Data/Configs/Tables/`, `Data/Configs/Localization/`, and `Data/ConfigManifest.asset`).
  - `Art/`: Unity-imported art sub-assets (`Models/`, `Materials/`, `Textures/`, `Audio/`) referenced by Prefabs/Scenes/Atlases via GUID (never loaded directly as YooAsset MainAssets).
  - `Editor/`: Optional game-specific tools such as level and prefab editors (`Game.Editor.asmdef`, Editor platform only). Create this folder only when needed.
  - `Tests/`: `EditMode` unit tests and `PlayMode` integration tests (`Game.Tests.asmdef` / `Game.Tests.PlayMode.asmdef`).
- **`Assets/Resources/` is STRICTLY FORBIDDEN**: Never place any asset in any `Resources/` folder; it bloats the `< 4 MB` mini-game main package and fails `MiniGameAssetValidator`.

---

## 4. Framework & Template Usage Guidelines (Anti-Overengineering Rules)

### 4.1 VContainer (DI) — Avoid Code Bloat
- **Use VContainer for**: Macro singletons (`SaveableModel`, domain services, `IState`), MVP `Presenter`s (`builder.RegisterWindow<TPresenter>(...)`), and boot steps (`IBootStep`).
- **Do NOT use VContainer for**:
  - High-frequency gameplay entities (bullets, enemies, VFX, coins, floating damage) — use `IGameObjectPool` + plain `IPoolable` / `Init(...)` methods.
  - Passive UI `ViewBase` prefabs or child widgets — `UIService` deliberately does NOT run recursive `InjectGameObject`.
  - Pure value/helper objects or local undoable commands (`new StrikeBossUndoableCommand(...)`).
- **Composition-Root Isolation**:
  - **Never inject or store `IObjectResolver` or `IContainerBuilder` in framework core services or game business logic** (enforced by `MiniGameAssetValidator`). Use explicit `Func<...>` / registry factories (`UIRegistry`, `GameStateRegistry`) bound inside `*Installer.cs` instead.
  - Keep `*Installer` classes in dedicated `*Installer.cs` files separated from domain services, and prefer `[UnityEngine.Scripting.Preserve]` over `[VContainer.Inject]` on single-constructor services.
- **Root Composition**: Override `ConfigureGame(IContainerBuilder)` in your `FrameworkLifetimeScope` subclass (`Configure` is `sealed`). Always register an `IGameEntry` (`builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>()`), otherwise container build fails fast with an actionable error.
- **Minimal Composition**: Use `MinimalFrameworkLifetimeScope` (`HCGF.Bootstrap`) when explicitly selecting optional modules. The convenient `FrameworkLifetimeScope` and `FrameworkSettings` live in `HCGF.Bootstrap.Preset`; consumer asmdefs must reference that assembly. Physical trimming must also exclude preset-dependent Editor/tests/sample code. BootPipeline only takes `BootSettings`, registered steps, the event bus and game entry; safe-area binding belongs to the explicitly installed UI `SafeAreaBootStep`.

### 4.2 Command Pattern — Avoid Unnecessary Complexity
- **Prefer direct domain service methods** for standard business actions (e.g., `IEconomyService.Grant/TrySpend/TrySpendBundle`, `ICheckInService.PrepareClaim`, `IQuestService.Advance/PrepareClaim`, `IMonetizationService.ShowRewardedAsync/PurchaseProductAsync`, or `IHeroUpgradeService.UpgradeAsync`). Do NOT create a boilerplate `XxxCommand` + `XxxCommandHandler` pair for every button click.
- **Use `IUndoableCommand` + `CommandHistory`** where Undo/Redo is genuinely required (puzzle/merge/sort/combat undo boosters).
- **Use `AsyncCommandQueue`** for serialized async presentation sequences (e.g., sequential reward reveals).
- **Use `ICommandBus`** (explicitly install `CommandBusInstaller`) only when cross-cutting `ICommandInterceptor` pipelines (auditing/throttling/telemetry) are explicitly needed.

### 4.3 MVP UI & R3 Reactive Binding
- **Model (`SaveableModel<TData>`)**: Pure C# class. Expose `ReadOnlyReactiveProperty<T>` publicly; keep mutation methods `internal` or routed through the owning domain service through `Mutate` or a detached `SaveBatch`; DTO state is authoritative and R3 is a read-only projection.
- **View (`ViewBase`)**: Passive `MonoBehaviour` on a nested `Canvas` + `GraphicRaycaster` + `CanvasGroup`. Holds serialized UI widget references and optional `IViewTransition` (`FadeScaleTransition`). Zero business logic, zero service references.
- **Presenter (`Presenter<TView>` / `Presenter<TView, TArgs>`)**:
  - Wire permanent view button clicks in `OnBind()` using `.AddTo(Bindings)`.
  - Wire model reactive subscriptions in `OnOpenAsync(...)` using `.AddTo(OpenBindings)`.
  - Pass `OpenToken` to all async operations started while the window is open so closing the window cancels them automatically.
- **Safe Area**: Place window interactive content inside a `SafeAreaFitter` container (`UIRoot.CreateSafeAreaContainer`) so HUD elements never overlap WeChat/Douyin top-right capsule buttons or phone notches.

### 4.4 Persistence (`HCGF.Save`)
- Register every persistent model via `builder.RegisterSaveable<TModel>()`.
- Every `SaveableModel<TData>` MUST declare a **non-empty, globally unique `SaveKey`** (duplicate or empty keys throw immediately in `SaveService.Register`).
- Use `Mutate(data => ...)` for ordinary local changes (automatic revision/dirty), and one `SaveBatch` for related claims, rewards and debits. Never mutate a registered model through legacy `Load/Save/Reset`; never publish required rewards from EventBus callbacks. `SaveService` flushes ordinary dirty models periodically and synchronously on `AppPauseEvent` (`OnApplicationPause` / `WX.OnHide` / `TT.OnHide`) and `AppQuitEvent`.
- **Before any Release / Mini-Game build**: Override `SaveSettings.integritySalt` in `FrameworkSettings` from the default `"hcgf-change-me-per-game"` to a unique project-specific secret.

### 4.5 Template Feature Kits (`Assets/Template/Modules/`)
- All 5 kits are policy-free and mutually decoupled (no cross-kit `.asmdef` dependencies). Install only the kits your game needs inside `ConfigureGame(builder)`:
  - `new EconomyInstaller(settings).Install(builder);` — string-ID inventory (`ItemIds`), atomic `TrySpendBundle`, and multi-resource configurable regeneration (`RegenRule` + dynamic `maxCapacityProvider`).
  - `new MonetizationInstaller(settings).Install(builder);` — generic `ShowRewardedAsync(placement, operationId, prepareReward)`, interstitial cooldown/gate policy, and generic non-consumable entitlements (`ownedEntitlements` + `HasNoAds`).
  - `new CheckInInstaller(settings).Install(builder);` / `new QuestInstaller(settings).Install(builder);` — independent timezone-aware Daily Check-In and Quest state-machine kernels (concrete reward tables, event bridging, and stage progression live in `Assets/Game/`).
  - `new TemplateUIInstaller(settings).Install(builder);` — customizable prefab-backed `IToastService` and `IFlyingRewardService` with arrival callbacks (domain-agnostic `RedDotViewBase` / `LocalizedTextViewBase` live in Tier 1 `HCGF.UI`).
  - `new DebugToolsInstaller().Install(builder);` — extensible `IDebugCommandRegistry` + dev-only GM / FPS / Memory overlay (zero-overhead no-op in Release).
- Extend item/currency types by defining new string IDs (never modify framework enums).

### 4.6 Config & Network
- Always access read-only design configs via `IConfigService.Get<T>()` (never hardcode file paths or `Resources.Load` in features).
- Choose one source per game including translations. Author JSON definitions in `Sources/ConfigSource/JSON/schema.json` or Excel definitions directly in `Sources/ConfigSource/Luban/Excels/` workbooks. Never mix both. Run `python3 Sources/ConfigSource/export_configs.py`, then `--check`; never edit generated C# or manifest YAML by hand. Query/game policies belong in partial classes outside `Generated/`. Existing Unity GUIDs must be preserved.
- Always use `IHttpService` (`UnityWebRequest` + `UniTask`) — never `System.Net.Http.HttpClient`. Keep `allowRetry = false` (default) on non-idempotent `PostJsonAsync` calls (IAP verification, reward claims).

---

## 5. Multi-Platform & Mini-Game Hard Constraints (WebGL / WeChat / Douyin)

1. **Single-Threaded WASM Only**: Never use `System.Threading.Thread`, `Task.Run`, `.Result`, or `.Wait()`. Always use `UniTask` and `CancellationToken`.
2. **IL2CPP `ManagedStrippingLevel.High` Constructor Preservation**:
   - Putting `[UnityEngine.Scripting.Preserve]` on a `class` ONLY preserves its parameterless constructor, **NOT** parameterized constructors!
   - **MANDATORY**: Every DI-resolved class with parameterized constructor(s) (`IState`, `IPresenter`, `ISaveable`, `IBootStep`, `IGameEntry`, VContainer entry points, `ICommandHandler`, `IAsyncCommandHandler`, or any custom service registered via `Register*<T>()`) MUST annotate its constructor directly with `[VContainer.Inject]` or `[UnityEngine.Scripting.Preserve]` (enforced via IL scanning in `MiniGameAssetValidator`).
3. **WebGL Exception Support**: Keep `PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly` (configured automatically by `PlatformBuildMenu`) so `UniTask` cancellation and save/network `try/catch` blocks do not trigger Emscripten `abort()`.
4. **WeChat & Douyin SDK Isolation**:
   - **NEVER** import both WeChat (`WX-WASM-SDK-V2`) and Douyin (`com.bytedance.starksdk`) SDKs into the same Unity project or commit either into the main trunk `Assets/`.
   - Use separate isolated projects (`IsolatedProjects/WeChatMiniGame`, `IsolatedProjects/DouyinMiniGame`, synced via `Tools/sync_isolated_projects.sh`) or `git worktree`s per mini-game platform.
5. **Memory & GC Hygiene**:
   - Use `Log.Verbose` / `Log.Info` (`[Conditional]` stripped in Release) instead of raw `Debug.Log` with string interpolation.
   - Dispose `AssetLease<T>` deterministically; set `CacheOnClose = false` on heavy or infrequent popups; trigger `IPlatformService.TriggerGC()` on macro state transitions (e.g., entering `HomeState`).
   - Do not enable Texture `Read/Write`, keep textures `<= 2048px` (`<= 1024px` preferred on mini-games), and compress audio clips `> 2s` (ADPCM for SFX, Vorbis for BGM).

---

## 6. Verification & Pre-Merge Checklist

Before considering any feature, refactor, or release complete:

1. **Unit & Integration Tests**: Run Unity `EditMode` (and `PlayMode` when UI/boot/scenes change) tests; all tests must pass with `0` failures.
2. **Build & Asset Guardrails**: Run `HCGF/Validate Mini-Game Assets` (also enforced automatically on build via `HcgfBuildPreprocessor`) and resolve:
   - `0` IL2CPP DI constructor stripping errors;
   - `0` stray `Resources/` assets, unintended Texture Read/Write, oversized textures, or long PCM audio clips;
   - No unchanged `SaveSettings.DefaultIntegritySalt` on Release builds.
3. **Documentation Sync**: When adding or changing public framework/template APIs, modules, or directory conventions, keep both English (`*.md`) and Simplified Chinese (`*.zh-CN.md`) docs synchronized.


## Reliability and compatibility requirements

- Read the support scope and release gates in [Docs/PLATFORM_SDK_AND_RELEASE.md](Docs/PLATFORM_SDK_AND_RELEASE.md) and the verification requirements in [Docs/TROUBLESHOOTING_AND_QA.md](Docs/TROUBLESHOOTING_AND_QA.md) before claiming stable release readiness. Reference/IDE checks do not establish real-channel/device acceptance.
- Await and inspect `OperationResult` / `SaveCommitResult`, especially `PendingRecovery`. Capture `OpenToken` before an await; UI cancellation must not discard an owned purchase or already observed reward.
- Keep reward plans in domain services, with a stable business claim ID; do not generate a new ID every time a result window opens. Required quest progress, claim flags and rewards belong in the same `SaveBatch`.
- Commercial authority mirrors use `SyncEligible = false`; ordinary progress-cloud payloads cannot replace paid entitlements. Changing sync/reset policy requires an explicit schema migration. Never bypass `IPurchaseHistoryGuard` by clearing legacy transaction IDs.
- `IAdsReadiness` / `IPurchaseReadiness` are optional inspection contracts, separate from installed-module metadata. Stop new sales without removing recovery implementations or permanent evidence.
- Run `Tools/verify_contracts.py` after isolated compilation and `Tools/verify_dependencies.py`; normal checks must not rewrite the candidate baseline. Preserve fixed consumers/adapters/serialized fixtures when modifying implementation.
