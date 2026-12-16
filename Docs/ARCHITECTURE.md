# HCGF Architecture & Multi-Platform Engineering Guide

English | [简体中文](ARCHITECTURE.zh-CN.md)

The root hosts neutral startup and creation tools. Full gameplay and directory examples refer to `Samples/Classic`. New projects create populated folders on demand and default to a settings table and startup text. See [Quickstart](QUICKSTART.md).

## 1. Architectural Goals & Constraints

Hybrid-casual games combine **hyper-casual instant core gameplay** (3-second time-to-fun, tactile 60 FPS feel) with **mid-core meta progression** (currencies, stamina, equipment/talent upgrades, daily live-ops, rewarded ads + IAP hybrid monetization). Shipping the exact same codebase simultaneously on **iOS/Android Apps**, **WeChat Mini Games**, and **Douyin Mini Games** imposes strict engineering constraints:

1. **Single-Threaded WASM Execution**: WeChat and Douyin run WebGL/WASM where `System.Threading.Thread`, blocking `.Result`/`.Wait()`, and `Task.Run` freeze or crash the runtime. Every asynchronous operation in HCGF uses `UniTask` driven by Unity's main-thread `PlayerLoop`.
2. **Startup Package Size (`< 4 MB` Main Subpackage)**: Mini-game platforms enforce strict code + bootstrap subpackage limits. Boot scenes must contain zero heavy assets; bundles must stream on demand (`bootDownloadTags = []` on Web) via YooAsset + CDN.
3. **Aggressive Memory Ceiling (`256–512 MB` on iOS Mini-Games)**: WebGL linear memory cannot shrink once grown. Audio clips, closed popups (`CacheOnClose = false`), and level prefabs must release their `AssetLease<T>` handles deterministically, followed by `IPlatformService.TriggerGC()` (`WX.TriggerGC()` / `TT.TriggerGC()`) on state transitions.
4. **Synchronous Background Persistence**: Mobile users and mini-game players exit by swiping away the host app. `SaveService` tracks model dirty flags and flushes synchronously on `AppPauseEvent` (bridged to `OnApplicationPause`, `WX.OnHide`, and `TT.GetAppLifeCycle().OnHide`) using `WX.StorageSetStringSync` / `TT.Save`.
5. **Capsule Button & Notch Safe Areas**: WeChat and Douyin draw a permanent native capsule menu in the top-right corner. `SafeAreaFitter` queries `IPlatformService.GetSafeArea()` so top currency bars never collide with platform chrome.

---

## 2. Three-Tier Modular Dependencies

HCGF enforces three unidirectional tiers; runtime assembly references are authoritative:
- **Tier 1 — Framework (`Packages/com.hcgf.framework`, v0.2.0)**: Domain-agnostic mechanisms (`Core`, `Network`, `Assets`, `Save`, `Config`, `Audio`, `UI`, `Platform.*`, `Bootstrap`). Shared across projects via UPM with zero gameplay assumptions or UI prefabs.
- **Tier 2 — Game Template Feature Kits (`Assets/Template/Modules/`)**: Pluggable hybrid-casual business kits (`Economy`, `Monetization`, `LiveOps`, `UI`, `Debug`). Kits use explicit assemblies and Installers. Game coordinates required cross-kit mutations in one batch; EventBus carries facts, and CommandBus is installed only for interception pipelines.

- **Tier 3 — Concrete game (`Assets/Game/`)**: Bootstrap composes modules; Features share Game.Core contracts or events without placing game rules in the framework. The diagram shows tier relationships; `.asmdef` files define exact dependencies. LiveOps depends on Save, not UI; minimal Bootstrap does not depend on full modules.

```mermaid
flowchart TD
    Game["Game: Bootstrap / Features / Core"] --> Kits["Template: optional feature kits"]
    Game --> Preset["HCGF.Bootstrap.Preset: full composition"]
    Game --> Bootstrap["HCGF.Bootstrap: minimal composition"]
    Preset --> Bootstrap
    Preset --> Modules["Installed framework modules"]
    Kits --> Modules
    Modules --> Core["HCGF.Core"]
    Bootstrap --> Core
```

---

## 3. Unidirectional MVP + Domain Service + R3 Data Flow

HCGF enforces strict **unidirectional data flow** without unnecessary CQRS/Command boilerplate:

```mermaid
sequenceDiagram
    participant View as ViewBase (uGUI MonoBehaviour)
    participant Presenter as Presenter<TView> (Pure C#)
    participant Service as Domain Service (e.g. IEconomyService)
    participant Model as SaveableModel<T> (R3 Reactive)
    participant Bus as IEventBus (Quests / Analytics / Juice)

    View->>Presenter: Button.OnClickAsObservable()
    Presenter->>Service: _economy.TrySpend(ItemIds.Coin, cost)
    Service->>Model: Mutate / SaveBatch (install DTO after commit)
    Model-->>Presenter: ReadOnlyReactiveProperty<long> emits new balance
    Presenter-->>View: View.CoinText.text = formatted
    Service->>Bus: Publish(ItemChangedEvent)
```

### Engineering Guardrails: Preventing VContainer & Command Bloat
1. **Coarse-Grained VContainer Only**: Register module-level services (`IEconomyService`, `ILiveOpsService`), persistent models, top-level window `Presenter`s, and macro `GameState`s—**never** high-frequency gameplay entities (bullets, VFX, floating text) or passive `ViewBase` prefabs (`UIService` skips `InjectGameObject`, and `GameObjectPool` uses native `Object.Instantiate`). Annotate each DI-resolved parameterized constructor directly with `[Preserve]` / `[Inject]`; a class-level `[Preserve]` alone is insufficient. `Assets/link.xml` need not retain whole assemblies.
2. **Pragmatic Command Pattern (90 / 10 Rule)**:
   - **90% of business mutations** (spending coins, claiming check-ins, upgrading heroes, buying NoAds) use **direct Domain Service methods** (`F12` jumps straight to logic; zero per-command IL2CPP struct generic codegen).
   - **10% specialized cases** use `HCGF.Core.Commands`: **`IUndoableCommand` + `CommandHistory`** when gameplay genuinely needs Undo/Redo/Replay, **`IAsyncCommand` + `AsyncCommandQueue`** for sequential multi-step choreography, and **`ICommandBus`** only when an explicit auditing/throttling/telemetry interceptor pipeline is needed.

---

## 4. UI Architecture & Rendering Performance

Mobile and WebGL frame budgets are often bottlenecked by uGUI Canvas rebuilds and overdraw. `HCGF.UI` addresses both automatically:

1. **Multi-Layer Nested Canvases (`UIRoot`)**: Creates isolated child canvases for `Background (0)`, `Screen (1000)`, `Popup (2000)`, `Overlay (3000)`, `Toast (4000)`, and `Loading (5000)`. Animating a toast or HUD timer never dirties static screen geometry.
2. **`Canvas.enabled` Visibility Toggling (`ViewBase`)**: Hiding a cached screen flips `Canvas.enabled = false` and `CanvasGroup.blocksRaycasts = false` instead of `GameObject.SetActive(false)`—eliminating `OnDisable`/`OnEnable` GC spikes and layout rebuilds.
3. **Automatic Fullscreen Occlusion Culling (`UIService.RefreshCoverage`)**: Opening a window marked `Fullscreen = true` calls `SetCovered(true)` on every window underneath it, dropping hidden overdraw to **zero** without losing window state.
4. **Transition Input Blocker**: Reference-counted transparent raycast shield (`PushInputBlock`/`PopInputBlock`) prevents double-tap bugs while show/hide animations are playing.

---

## 5. Multi-Platform Adaptation Matrix

| Capability | Native App (iOS / Android) | WeChat Mini Game (`HCGF_WECHAT_MINIGAME`) | Douyin Mini Game (`HCGF_DOUYIN_MINIGAME`) |
|---|---|---|---|
| **Asset Play Mode** | `Offline` or `Host` (CDN hot update) | `Web` (`WebPlayModeParameters` + `WX` cache FS) | `Web` (`WebPlayModeParameters` + `TT` cache FS) |
| **Boot Download** | `downloadAllOnBootForApp = true` or `bootDownloadTags` | `[]` (stream on demand for `<3s` startup) | `[]` (stream on demand for `<3s` startup) |
| **KV Storage** | `PlayerPrefsStorage` | `WeChatStorage` (`WX.StorageSetStringSync`) | `DouyinStorage` (`TT.Save` / `TT.LoadSaving`) |
| **Pause / Background** | `OnApplicationPause` | `WX.OnHide` / `WX.OnShow` -> `AppPauseEvent` | `TT.GetAppLifeCycle().OnHide` -> `AppPauseEvent` |
| **Safe Area** | `Screen.safeArea` | `WX.GetWindowInfo` + `WX.GetMenuButtonBoundingClientRect` | `TT.GetSystemInfo().safeArea` + capsule inset |
| **Ads** | `IAdProvider` (plug in AppLovin MAX / LevelPlay) | `WeChatAdProvider` (`WXRewardedVideoAd`) | `DouyinAdProvider` (`TTRewardedVideoAd`) |
| **Viral Video Recorder** | `NullGameRecorderService` | `NullGameRecorderService` | `DouyinGameRecorderService` (`TTGameRecorder`) |
| **Memory Reclamation** | `GC.Collect()` + `UnloadUnusedAsync()` | `GC.Collect()` + `WX.TriggerGC()` | `GC.Collect()` + `TT.TriggerGC()` |

### Integrating Official WeChat / Douyin Unity Exporters
1. Install the official **WeChat MiniGame Unity SDK** (`com.qq.weixin.minigame`) or **ByteDance StarkSDK / TTSDK** (`com.bytedance.starksdk`) and YooAsset's **MiniGame FileSystem extension**.
2. Open the matching copy through `HCGF → Sync to Target Platforms`. This sets `HCGF_WECHAT_MINIGAME` / `HCGF_DOUYIN_MINIGAME`, enables `High` IL2CPP stripping, sets WebGL exception support to `ExplicitlyThrownExceptionsOnly`, and disables redundant Unity WebGL compression.
3. In your `FrameworkLifetimeScope` subclass, override `CreateYooParametersFactory()` to return `WechatFileSystemCreater` / `TiktokFileSystemCreater` from YooAsset's MiniGame sample.

---

## 6. Performance Checklist for Production Hybrid-Casual Games

- **Zero Hot-Path Allocations**: Keep `EventBus` events and `CommandBus` commands as `readonly struct`s; use `ListPool<T>` for temporary collections; leave `Log.Verbose`/`Log.Info` in place (stripped at compile time via `[Conditional]`).
- **Prewarm Gameplay Pools During Level Transition**: Call `await pool.PrewarmAsync("VFX/HitSpark", 24, ct)` inside your `GameplayState.EnterAsync`—prewarming yields every 8 instances so loading animations stay smooth at 60 FPS.
- **Audio Memory Discipline on Mini-Games**: Compress short SFX as `ADPCM`, stream or dynamically unload BGM via `IAudioService.PlayMusicAsync` (which automatically unloads the previous BGM's `AssetLease<AudioClip>`), and rely on `sameClipMinInterval` (default `40 ms`) to prevent coin-shower voice starvation.
- **Enable VContainer Source Generator**: Add `VContainer.SourceGenerator.dll` as a Roslyn analyzer in production builds to turn constructor injection into static factory lambdas with zero reflection.

Bootstrap is split into `HCGF.Bootstrap` (Core/UniTask/VContainer) and `HCGF.Bootstrap.Preset` (full modules/settings). Use `MinimalFrameworkLifetimeScope` for explicit minimal composition; default samples retain the full `FrameworkLifetimeScope`. Trimming modules also requires excluding the full preset and associated Editor/test/sample dependencies.

## Snapshot persistence migration

The save service now requires a ready player session and a confirming snapshot store. Related claims/rewards must use a detached SaveBatch and check the three-state commit result; old raw-KV cloud adapters are rejected. Progress reset preserves commercial and recovery records. See the [Save module](../Packages/com.hcgf.framework/Runtime/Save/README.md) for recovery, import watermarks and test storage isolation. Related business changes must use the current domain entry points, not separated claim/reward callbacks.


## API and data compatibility policy

Public API/SPI contract 1.0.0 is frozen; the package remains 0.2.0. Contract freeze is not production-release approval. The version, freeze date, validated commit, CI links and signatures are recorded in [api-baseline.json](../Tools/contracts/api-baseline.json). Throughout contract 1.x, preserve public/protected signatures, named parameters, defaults, enum values, constraints, inheritance and third-party extension obligations. Pre-freeze development snapshots and independent binary-plugin ABI compatibility are not promised.

Fixed consumers, custom adapters and models are in the [contract fixture](../Tools/contracts/fixtures/FixedConsumer.cs); the fixed Unity configuration is [CompatibilitySettings.asset](../Packages/com.hcgf.framework/Tests/Fixtures/CompatibilitySettings.asset). Every subsequent 1.x implementation must keep validating these fixtures without editing them to conceal regressions. Normal contract checks never update the baseline; `--write-candidate` refuses frozen baselines.

Add capabilities through separate optional interfaces, overloads and explicit Installers, without imposing new required members on existing third-party SPIs. Preserve success/failure/cancellation, owned-operation recovery, notification order and absent-module behavior. Changes to SaveKeys, persisted fields, enum values, script GUIDs and reset/sync policies require explicit migration and old-data recovery tests. Breaking changes require a new major contract, retaining the old baseline and documenting migration, rollback boundaries and support windows. Textual API comparison does not replace behavior tests. New blocking rules also need applicability and migration guidance.

## Module composition and recovery boundaries

Product mode uses explicit composition and `AcceptNewPurchases`, independently of `ReleaseMockPolicy`. IAA omits Purchases, Cloud and AccountSession; IAP-only omits Ads; Hybrid installs selected account, cloud and purchase adapters. Installed metadata must match real registrations. Missing required capabilities fail before side effects; unavailable optional online capabilities restrict only dependent operations. Physical trimming covers minimal, IAA, IAP-only, LiveOps, Hybrid and the full preset, without enumerating every module subset.

Prepare and commit related rewards, claims, debits and required quest progress in one SaveBatch. DTOs are authoritative; R3 is a read-only projection and EventBus is not a required-business-effect delivery mechanism. Inspect OperationResult / SaveCommitResult: PendingRecovery or Indeterminate resumes the original operation, never a fresh reward ID. Format import, guest binding and transition to authoritative economics are separate migrations. Local HMAC does not make historical IAA balances server-trusted; admission policy belongs to the game/backend.

Apps use persistent guest identities. WeChat/Douyin accounts use stable subjects resolved through platform authentication, never login codes as player IDs; platform namespaces remain independent. Guest migration freezes source writes. Applied and Aborted are mutually exclusive durable server outcomes; NotFound, timeout or canceled waiting cannot unfreeze the source. Persist source receipt, target snapshot and active pointer in recoverable order without assuming cross-scope file atomicity. Ordinary account switching never silently imports guest balances.

Commercial entitlements use schema 6, preserve legacy transaction IDs and set `SyncEligible=false`; ordinary cloud state cannot restore revoked entitlements. IPurchaseHistoryGuard blocks intake, replay and binding until legacy orders are reconciled; never clear markers to bypass it. Stopping sales retains original-owner recovery, confirmation, entitlements and permanent evidence. Absent modules retain unknown data. Do not remove owners of unresolved operations or roll back to binaries that ignore newer schemas, freeze records or historical orders.

Pool, scene and UI owners track late results and release their own leases. Closing UI cancels the caller's wait without losing accepted orders. Failed FSM entry cleans acquired resources; failed/timed-out exit retains Faulted state and late cleanup. Lifecycle code must not await its own navigation queue. Only services owning async work need shutdown steps; no general transaction or dynamic plugin framework is required.

See [Save](../Packages/com.hcgf.framework/Runtime/Save/README.md), [Session](../Packages/com.hcgf.framework/Runtime/Session/README.md), [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.md), [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.md) and [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.md) for protocols and extension points. See the [release guide](PLATFORM_SDK_AND_RELEASE.md) for production scope and the [QA guide](TROUBLESHOOTING_AND_QA.md) for regression requirements.
