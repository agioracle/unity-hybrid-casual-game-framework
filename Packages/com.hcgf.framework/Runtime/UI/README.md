# HCGF.UI

English | [简体中文](README.zh-CN.md)

High-performance **Passive View MVP** UI framework built on uGUI, R3, UniTask, and VContainer.

## Key Components

- **`ViewBase` / `IView`**: Passive `MonoBehaviour` attached to a nested `Canvas`; toggles `Canvas.enabled` + `GraphicRaycaster.enabled` + `CanvasGroup.blocksRaycasts` instead of `GameObject.SetActive` to avoid layout rebuilds and GC spikes; supports pluggable `IViewTransition` (`FadeScaleTransition`).
- **`Presenter<TView>` / `Presenter<TView, TArgs>`**: Pure C# constructor-injected Presenter providing `Bindings` (view lifetime), `OpenBindings` (open scope), and `OpenToken` (auto-canceled on close). `IPresenter<TArgs>` passes struct payloads with zero boxing.
- **`IUIService` / `UIService`**:
  - Multi-layer stack (`Background / Screen / Popup / Overlay / Toast / Loading`).
  - Full-screen occlusion culling (`Fullscreen = true` calls `SetCovered(true)` on covered windows below to eliminate overdraw).
  - Reference-counted transition `InputBlocker`, safe reopen-while-closing handling, and multi-waiter creation deduplication (`UniTaskCompletionSource`).
- **`UIRoot` & `SafeAreaFitter`**: Full-bleed (`0..1`) layer canvases paired with inner `UIRoot.CreateSafeAreaContainer` / `SafeAreaFitter` that automatically re-applies on `BootPipeline` SDK init and `AppPauseEvent(false)` (`WX.OnShow` / `TT.OnShow`) without per-frame JS bridge polling, and disposes cleanly with the root `LifetimeScope`.
- **`IRedDotService` & `RedDotViewBase` (`RedDotBadgeView`)**: O(depth) Trie-based reactive notification badge service and extensible UI binder base class.
- **`LocalizedTextViewBase` (`LocalizedTextView`)**: Extensible localization text binder refreshing automatically on `LanguageChangedEvent`.
- **`IPopupQueue` / `PopupQueue`**: Priority-ordered sequential popup scheduler with lazy `canShow` predicates and `Pause / Resume / Clear`.

## Lifecycle boundaries (pre-release revision)

`IPresenter.BeginClose()` cancels the open scope before the hide transition; `OnCloseAsync` remains after hiding. `OpenToken` is canceled before opening and after closing. Capture it before starting async work. Failed factory/binding initialization disposes the presenter and instance. Disposed UI services reject new loading. Custom `IPresenter` implementations must implement `BeginClose` before adopting this pre-release revision.

`UIRegistry` rejects duplicate registrations. Explicit `Replace` is allowed before first resolution/`Freeze`; later mutation fails. Registered configuration is copied. Windows implementing `IPresenter<TArgs>` require the typed `OpenAsync<TPresenter,TArgs>` overload: missing arguments fail before asset loading; semantic rule HCGF007 diagnoses known call sites.

Calls opening the same window with equal arguments share the opening result. Conflicting arguments during opening are rejected. A cancelled follower only stops waiting. Closing an obsolete presenter cannot dismiss a newer instance.
