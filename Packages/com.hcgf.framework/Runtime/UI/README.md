# HCGF.UI

[简体中文](README.zh-CN.md)

The UI uses uGUI, R3, UniTask and VContainer. A passive view exposes controls. A presenter connects those controls to game services.

## Register and open a window

1. Derive a concrete view from `ViewBase`, which implements `IView`. Attach the derived component to a nested `Canvas`. The view controls `Canvas.enabled`, `GraphicRaycaster.enabled` and `CanvasGroup.blocksRaycasts` to reduce layout changes. Supply an `IViewTransition` such as `FadeScaleTransition` for animation.
2. Inject dependencies through the constructor of `Presenter<TView>` or `Presenter<TView, TArgs>`. Keep permanent subscriptions in `Bindings` and per-open subscriptions in `OpenBindings`. Capture `OpenToken` before asynchronous work. The token signals cancellation before opening and after closing.
3. Register the presenter in `UIRegistry`. The registry copies the configuration and rejects duplicates. Use `Replace` only before the first resolution or `Freeze`. Later changes fail.
4. For `IPresenter<TArgs>` use `OpenAsync<TPresenter,TArgs>`. This passes struct arguments without boxing. Missing arguments cause failure before asset loading. `HCGF007` reports calls that the checker can identify.

## Concurrent requests and closing

`IUIService` and `UIService` share one opening result for identical arguments through `UniTaskCompletionSource`. Conflicting arguments fail while the window opens. Canceling a second caller only ends that caller's wait. A failed factory or binding releases the presenter and instance. After disposal, the service rejects new loads.

Custom presenters must implement `IPresenter.BeginClose()`. It cancels the open scope before the hide transition. `OnCloseAsync` runs after the transition. A request to close an obsolete presenter cannot close the new instance.

## Layout and notifications

- Layers run from `Background` through `Screen`, `Popup`, `Overlay`, `Toast` and `Loading`. `Fullscreen = true` calls `SetCovered(true)` on windows below. `InputBlocker` counts active transitions.
- `UIRoot` keeps each layer full-screen. Use `UIRoot.CreateSafeAreaContainer` and `SafeAreaFitter` for interactive content. SDK initialization and `AppPauseEvent(false)` from `WX.OnShow` or `TT.GetAppLifeCycle().OnShow` refresh the safe area. This avoids per-frame JavaScript calls. The root scope cleans up the binding.
- `IRedDotService` uses a trie with `O(depth)` updates. Bind badges through `RedDotViewBase` or `RedDotBadgeView`. `LocalizedTextViewBase` and `LocalizedTextView` refresh on `LanguageChangedEvent`.
- `IPopupQueue` and `PopupQueue` show one popup at a time by priority. They evaluate `canShow` before they show a popup and support `Pause`, `Resume` and `Clear`.
