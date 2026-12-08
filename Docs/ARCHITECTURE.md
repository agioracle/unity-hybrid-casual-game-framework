# HCGF Architecture & Multi-Platform Engineering Guide

English | [简体中文](ARCHITECTURE.zh-CN.md)

## 1. Architectural Goals & Constraints

Hybrid-casual games combine **hyper-casual instant core gameplay** (3-second time-to-fun, tactile 60 FPS feel) with **mid-core meta progression** (currencies, stamina, equipment/talent upgrades, daily live-ops, rewarded ads + IAP hybrid monetization). Shipping the exact same codebase simultaneously on **iOS/Android Apps**, **WeChat Mini Games**, and **Douyin Mini Games** imposes strict engineering constraints:

1. **Single-Threaded WASM Execution**: WeChat and Douyin run WebGL/WASM where `System.Threading.Thread`, blocking `.Result`/`.Wait()`, and `Task.Run` freeze or crash the runtime. Every asynchronous operation in HCGF uses `UniTask` driven by Unity's main-thread `PlayerLoop`.
2. **Startup Package Size (`< 4 MB` Main Subpackage)**: Mini-game platforms enforce strict code + bootstrap subpackage limits. Boot scenes must contain zero heavy assets; bundles must stream on demand (`bootDownloadTags = []` on Web) via YooAsset + CDN.
3. **Aggressive Memory Ceiling (`256–512 MB` on iOS Mini-Games)**: WebGL linear memory cannot shrink once grown. Audio clips, closed popups (`CacheOnClose = false`), and level prefabs must release their `AssetLease<T>` handles deterministically, followed by `IPlatformService.TriggerGC()` (`WX.TriggerGC()` / `TT.TriggerGC()`) on state transitions.
4. **Synchronous Background Persistence**: Mobile users and mini-game players exit by swiping away the host app. `SaveService` tracks model dirty flags and flushes synchronously on `AppPauseEvent` (bridged to `OnApplicationPause`, `WX.OnHide`, and `TT.GetAppLifeCycle().OnHide`) using `WX.StorageSetStringSync` / `TT.Save`.
5. **Capsule Button & Notch Safe Areas**: WeChat and Douyin draw a permanent native capsule menu in the top-right corner. `SafeAreaFitter` queries `IPlatformService.GetSafeArea()` so top currency bars never collide with platform chrome.

---

## 2. Two-Tier Modular Dependency Graph (Framework UPM + Game Template Kits)

HCGF enforces a strict two-tier separation:
- **Tier 1 — Framework (`Packages/com.hcgf.framework`, v0.2.0)**: Domain-agnostic mechanisms (`Core`, `Network`, `Assets`, `Save`, `Config`, `Audio`, `UI`, `Platform.*`, `Bootstrap`). Shared across projects via UPM with zero gameplay assumptions or UI prefabs.
- **Tier 2 — Game Template Feature Kits (`Assets/Template/Modules/`)**: Pluggable hybrid-casual business kits (`Economy`, `Monetization`, `LiveOps`, `UI`, `Debug`). Each kit owns its own `.asmdef` and `IInstaller` and communicates across kits strictly via `IEventBus` / `ICommandBus`, so unused kits can be deleted with zero compile breakage.

```mermaid
flowchart TD
    Game["Concrete Game (Assets/Game/)"] --> T_Econ["Template.Economy"]
    Game --> T_Mon["Template.Monetization"]
    Game --> T_Live["Template.LiveOps (CheckIn / Quest)"]
    Game --> T_UI["Template.UI (Toast, FlyingReward)"]
    Game --> T_Dbg["Template.Debug (Command Registry)"]
    Game --> Bootstrap["HCGF.Bootstrap"]

    T_Econ --> Save["HCGF.Save (+HMAC Integrity)"]
    T_Mon --> Platform["HCGF.Platform"]
    T_Live --> UI["HCGF.UI (MVP, RedDot, Widgets, PopupQueue)"]
    T_UI --> UI
    T_Dbg --> Save

    Bootstrap --> UI
    Bootstrap --> Network["HCGF.Network (WebGL HTTP)"]
    Bootstrap --> Audio["HCGF.Audio"]
    Bootstrap --> Config["HCGF.Config (+RemoteConfig, Loc)"]
    Bootstrap --> Save
    Bootstrap --> Assets["HCGF.Assets (+MemoryPressure, Preload)"]
    Bootstrap --> PlatformWX["HCGF.Platform.WeChat"]
    Bootstrap --> PlatformDY["HCGF.Platform.Douyin"]

    PlatformWX --> Platform
    PlatformDY --> Platform

    UI --> Assets
    UI --> Config
    Audio --> Assets
    Config --> Assets

    Assets --> Core["HCGF.Core (DI, EventBus, Scoped CommandBus, FSM, Time, Timer, Pool)"]
    Network --> Core
    Save --> Core
    Platform --> Core
    UI --> Core
    Audio --> Core
    Config --> Core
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
    Service->>Model: TrySpendInternal() -> MarkDirty()
    Model-->>Presenter: ReadOnlyReactiveProperty<long> emits new balance
    Presenter-->>View: View.CoinText.text = formatted
    Service->>Bus: Publish(ItemChangedEvent)
```

### Engineering Guardrails: Preventing VContainer & Command Bloat
1. **Coarse-Grained VContainer Only**: Register module-level services (`IEconomyService`, `ILiveOpsService`), persistent models, top-level window `Presenter`s, and macro `GameState`s—**never** high-frequency gameplay entities (bullets, VFX, floating text) or passive `ViewBase` prefabs (`UIService` skips `InjectGameObject`, and `GameObjectPool` uses native `Object.Instantiate`). DI-constructed classes use `[Preserve]` / `[Inject]` so `Assets/link.xml` does not lock entire assemblies against IL2CPP stripping.
2. **Pragmatic Command Pattern (90 / 10 Rule)**:
   - **90% of business mutations** (spending coins, claiming check-ins, upgrading heroes, buying NoAds) use **direct Domain Service methods** (`F12` jumps straight to logic; zero per-command IL2CPP struct generic codegen).
   - **10% specialized cases** use `HCGF.Core.Commands`: **`IUndoableCommand` + `CommandHistory`** when gameplay genuinely needs Undo/Redo/Replay, **`IAsyncCommand` + `AsyncCommandQueue`** for sequential multi-step choreography, and **`ICommandBus`** strictly as an optional tool when decoupling unknown cross-module callers.

---

## 5. UI Architecture & Rendering Performance

Mobile and WebGL frame budgets are often bottlenecked by uGUI Canvas rebuilds and overdraw. `HCGF.UI` addresses both automatically:

1. **Multi-Layer Nested Canvases (`UIRoot`)**: Creates isolated child canvases for `Background (0)`, `Screen (1000)`, `Popup (2000)`, `Overlay (3000)`, `Toast (4000)`, and `Loading (5000)`. Animating a toast or HUD timer never dirties static screen geometry.
2. **`Canvas.enabled` Visibility Toggling (`ViewBase`)**: Hiding a cached screen flips `Canvas.enabled = false` and `CanvasGroup.blocksRaycasts = false` instead of `GameObject.SetActive(false)`—eliminating `OnDisable`/`OnEnable` GC spikes and layout rebuilds.
3. **Automatic Fullscreen Occlusion Culling (`UIService.RefreshCoverage`)**: Opening a window marked `Fullscreen = true` calls `SetCovered(true)` on every window underneath it, dropping hidden overdraw to **zero** without losing window state.
4. **Transition Input Blocker**: Reference-counted transparent raycast shield (`PushInputBlock`/`PopInputBlock`) prevents double-tap bugs while show/hide animations are playing.

---

## 6. Multi-Platform Adaptation Matrix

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
2. Click `HCGF -> Switch Profile -> WeChat Mini Game (WebGL)` (or `Douyin Mini Game (WebGL)`). This sets `HCGF_WECHAT_MINIGAME` / `HCGF_DOUYIN_MINIGAME`, enables `High` IL2CPP stripping, disables WASM C++ exceptions, and disables redundant Unity WebGL compression.
3. In your `FrameworkLifetimeScope` subclass, override `CreateYooParametersFactory()` to return `WechatFileSystemCreater` / `TiktokFileSystemCreater` from YooAsset's MiniGame sample.

---

## 7. Performance Checklist for Production Hybrid-Casual Games

- **Zero Hot-Path Allocations**: Keep `EventBus` events and `CommandBus` commands as `readonly struct`s; use `ListPool<T>` for temporary collections; leave `Log.Verbose`/`Log.Info` in place (stripped at compile time via `[Conditional]`).
- **Prewarm Gameplay Pools During Level Transition**: Call `await pool.PrewarmAsync("VFX/HitSpark", 24, ct)` inside your `GameplayState.EnterAsync`—prewarming yields every 8 instances so loading animations stay smooth at 60 FPS.
- **Audio Memory Discipline on Mini-Games**: Compress short SFX as `ADPCM`, stream or dynamically unload BGM via `IAudioService.PlayMusicAsync` (which automatically unloads the previous BGM's `AssetLease<AudioClip>`), and rely on `sameClipMinInterval` (default `40 ms`) to prevent coin-shower voice starvation.
- **Enable VContainer Source Generator**: Add `VContainer.SourceGenerator.dll` as a Roslyn analyzer in production builds to turn constructor injection into static factory lambdas with zero reflection.

Bootstrap is split into `HCGF.Bootstrap` (Core/UniTask/VContainer) and `HCGF.Bootstrap.Preset` (full modules/settings). Use `MinimalFrameworkLifetimeScope` for explicit minimal composition; default samples retain the full `FrameworkLifetimeScope`. Trimming modules also requires excluding the full preset and associated Editor/test/sample dependencies.

## Snapshot persistence migration

The save service now requires a ready player session and a confirming snapshot store. Related claims/rewards must use a detached SaveBatch and check the three-state commit result; old raw-KV cloud adapters are rejected. Progress reset preserves commercial and recovery records. See the [Save module](../Packages/com.hcgf.framework/Runtime/Save/README.md) for recovery, import watermarks and test storage isolation. Domain API migration is still in progress.
