# HCGF.UI

English | [简体中文](README.zh-CN.md)

High-performance **Passive View MVP** UI framework built on uGUI, R3, UniTask, and VContainer.

## Key Components

- **`ViewBase` / `IView`**: Passive `MonoBehaviour` on a nested `Canvas`. Toggles `Canvas.enabled`, `GraphicRaycaster.enabled`, and `CanvasGroup.blocksRaycasts` instead of `GameObject.SetActive` to eliminate layout rebuilds, hidden raycast traversal, and GC spikes. Supports pluggable `IViewTransition` (e.g. `FadeScaleTransition`).
- **`Presenter<TView>` & `Presenter<TView, TArgs>`**: Pure C# constructor-injected presenters with `Bindings` (view lifetime), `OpenBindings` (open lifetime), and `OpenToken` (cancelled on close). `IPresenter<TArgs>` enables zero-boxing struct argument passing.
- **`IUIService` / `UIService`**:
  - Multi-layer stack (`Background`, `Screen`, `Popup`, `Overlay`, `Toast`, `Loading`).
  - Automatic occlusion culling (`SetCovered(true)`) for windows behind `Fullscreen = true` screens.
  - Transition input blocker (`PushInputBlock`/`PopInputBlock`, disabling its Canvas/Raycaster when idle) and safe close-then-reopen + isolated cancellation handling.
- **`UIRoot` & `SafeAreaFitter`**: Full-bleed (`0..1`) multi-canvas layer hierarchy so fullscreen backgrounds and dimmers cover notches/capsules cleanly, paired with `UIRoot.CreateSafeAreaContainer` / `SafeAreaFitter` for inner window content (re-querying `SafeAreaProvider` only when screen dimensions or revision change—zero per-frame WASM-to-JS bridge polling).
- **`IRedDotService` / `RedDotService`**: Pure C# Trie prefix-tree with R3 reactive aggregation (`"Lobby/Shop/Daily"` bubbles to `"Lobby/Shop"` and `"Lobby"`).
- **`IPopupQueue` / `PopupQueue`**: Priority-ordered async popup scheduler with dynamic `canShow` predicates.

## Quick Usage

```csharp
// Register in ConfigureGame()
builder.RegisterWindow<ResultPopupPresenter>(new UIWindowConfig("UI/ResultPopupView", UILayer.Popup));

// Open with zero-boxing struct payload
await _ui.OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>(new LevelOutcomeArgs(true, 50), ct);
```
