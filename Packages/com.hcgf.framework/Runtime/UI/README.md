# HCGF.UI

[简体中文](README.zh-CN.md)

MVP window framework built on uGUI, R3, UniTask, and VContainer. Passive `ViewBase` prefabs render state and expose input observables; plain C# `Presenter` classes handle logic, model subscriptions, and service calls without owning Unity objects.

| | |
|---|---|
| Assembly | `HCGF.UI` (namespace `HCGF.UI`) |
| Depends on | `HCGF.Core`, `HCGF.Assets`, `HCGF.Config`, `UniTask`, `VContainer`, `R3.Unity`, `UnityEngine.UI` |
| Installed by | `UIInstaller`; required module `ui` in Create Game; `FrameworkLifetimeScope` |

## When to use

Use `HCGF.UI` for all game screens, popups, overlays, red-dot badges, and sequential popup queues.

## Setup

`UIInstaller(cfg.ui)` registers `UISettings`, `UIRegistry`, `UIRoot`, `UIService` (`IUIService`, shutdown order `900`), `RedDotService` (`IRedDotService`), `PopupQueue` (`IPopupQueue`, shutdown order `950`), and `UIBackButtonHandler` (Android/Editor legacy input).

`FrameworkLifetimeScope` also registers `SafeAreaBootStep` (`BootOrder.Platform + 1`) to bind `SafeAreaFitter.SafeAreaProvider` to `IPlatformService.GetSafeArea`. If you compose a scope manually via `MinimalFrameworkLifetimeScope`, register `SafeAreaBootStep` explicitly when safe-area insets are needed.

Register every window in the root scope (`ConfigureGame`):

```csharp
builder.RegisterWindow<HomePresenter>(new UIWindowConfig("UI/HomeView", UILayer.Screen)
    { CacheOnClose = true, Fullscreen = true, CloseOnBack = false });

builder.RegisterWindow<RewardPopupPresenter>(new UIWindowConfig("UI/RewardPopupView", UILayer.Popup));
```

## Usage

| Type | Purpose |
|---|---|
| `ViewBase` / `IView` | Passive view `MonoBehaviour`. Toggles nested `Canvas.enabled`, `GraphicRaycaster.enabled`, and `CanvasGroup.blocksRaycasts` instead of `SetActive`. Supports an optional `IViewTransition` (e.g. `FadeScaleTransition`). |
| `Presenter<TView>` | Constructor-injected presenter. Wire view inputs once in `OnBind()` (`Bindings`); subscribe to models in `OnOpenAsync` (`OpenBindings`); pass `OpenToken` to open-scoped async work. |
| `Presenter<TView, TArgs>` | Typed-argument presenter (`IPresenter<TArgs>`) that avoids boxing struct payloads. |
| `IUIService` / `UIService` | Opens, closes, and preloads windows; shares in-flight opens for identical arguments; blocks input during transitions; culls windows below `Fullscreen = true` layers; routes back presses (`HandleBack`). |
| `UIWindowConfig` / `UILayer` | Window prefab address, layer (`Background = 0`, `Screen = 1000`, `Popup = 2000`, `Overlay = 3000`, `Toast = 4000`, `Loading = 5000`), `CacheOnClose` (default `false`), `Fullscreen` (default `false`), `CloseOnBack` (default `true`). |
| `UIRoot` / `SafeAreaFitter` | Builds full-bleed layer canvases and ref-counted `InputBlocker`. Attach `SafeAreaFitter` (or call `UIRoot.CreateSafeAreaContainer`) on inner content containers; refreshes only on screen size change or `SafeAreaFitter.InvalidateAll()` (triggered on `AppPauseEvent(false)`). |
| `IPopupQueue` / `PopupQueue` | Priority-ordered sequential popup scheduler with `canShow` predicates, `Pause`, `Resume`, and `Clear`. |
| `IRedDotService` / `RedDotBadgeView` | Hierarchical `'/'`-delimited trie with `O(depth)` updates and R3 `Observe(path)`; bind via `RedDotViewBase` or `RedDotBadgeView`. |
| `LocalizedTextViewBase` / `LocalizedTextView` | Auto-refreshing text binders listening to `LanguageChangedEvent`. |

```csharp
public sealed class RewardPopupPresenter : Presenter<RewardPopupView, RewardArgs>
{
    private readonly IRewardService _rewards;

    [UnityEngine.Scripting.Preserve]
    public RewardPopupPresenter(IRewardService rewards) => _rewards = rewards;

    protected override void OnBind()
    {
        View.CloseButton.OnClickAsObservable()
            .Subscribe(_ => CloseSelfAsync().Forget())
            .AddTo(Bindings);
    }

    protected override async UniTask OnOpenAsync(RewardArgs args, CancellationToken ct)
    {
        var token = OpenToken;
        var detail = await _rewards.LoadDetailAsync(args.Id, token);
        if (token.IsCancellationRequested) return;
        View.Render(detail);
    }
}

// Open with typed arguments (zero boxing for struct payloads)
await _ui.OpenAsync<RewardPopupPresenter, RewardArgs>(new RewardArgs(42), ct);
```

## Rules

- Keep `ViewBase` passive: no service lookups, no model references, and no recursive DI injection into prefab children. Attach `Canvas`, `GraphicRaycaster`, and `CanvasGroup` to the window prefab root, and place interactive controls inside a `SafeAreaFitter` container.
- Bind view inputs once in `OnBind()` using `Bindings`; scope model subscriptions to `OpenBindings` in `OnOpenAsync`. Capture `OpenToken` before the first `await` and check it before touching `View`.
- Mark every DI-resolved presenter constructor with `[UnityEngine.Scripting.Preserve]` (or `[VContainer.Inject]`) so high managed stripping does not remove it.
- Always open `Presenter<TView, TArgs>` windows with `OpenAsync<TPresenter, TArgs>`. Calling the parameterless `OpenAsync<TPresenter>` throws before asset loading (and is flagged as `HCGF007` by contract checks).
- Set `CacheOnClose = false` (the default) for heavy or occasional popups; use `CacheOnClose = true` only for frequently reopened screens such as Home or HUD.
- Register windows in the root scope before first resolution. `UIRegistry` copies configs, rejects duplicates, and freezes on first lookup (use `Replace` only before `Freeze`).
- Custom `IPresenter` implementations must cancel open-scoped work in `BeginClose()` (runs before the hide transition) and perform final cleanup in `CloseAsync()` (runs after the hide transition).
- Keep business recovery (e.g. ad rewards, purchases) independent of window lifetime; closing a window cancels `OpenToken` and must not discard owned grants.

## Tests

- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs): `SafeAreaFitter` invalidation and `UIRoot` disposal, `RedDotService` trie propagation, `PopupQueue` priority ordering, `UIService` cancellation and failure cleanup.
- [FrameworkReliabilityTests.cs](../../Tests/Editor/FrameworkReliabilityTests.cs): failed bind disposal, disposed service rejection, `BeginClose()` cancellation timing.
- [ConfigBoundaryTests.cs](../../Tests/Editor/ConfigBoundaryTests.cs): `UIRegistry` freeze/immutability and missing typed arguments failing before asset creation.
