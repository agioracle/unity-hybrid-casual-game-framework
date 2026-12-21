# Feature cookbook: build a score screen

[简体中文](FEATURE_COOKBOOK.zh-CN.md)

This walkthrough builds a complete score screen in an **initialized main game** (with or without config tables). The score starts at `0`, increments by `1` per tap, survives closing and reopening the window, and resets when the game scope ends. No economy, store, or network modules are required.

Create the first three scripts under `Assets/Game/Features/Score/Scripts/` inside the `Game.Features` assembly (keep its references to `HCGF.UI`, `UniTask`, `R3.Unity`, and `UnityEngine.UI`). `Tools/verification/verify_contracts.py` compiles the first three C# blocks below together against `Game.Features`.

## 1. Domain service (`SessionScore.cs`)

```csharp
namespace Game.Features.Score
{
    public sealed class SessionScore
    {
        public int Points { get; private set; }
        public void AddPoint() => Points = checked(Points + 1);
    }
}
```

Keep rules in plain C# services so they can be unit-tested without GameObjects (e.g., verify two `AddPoint()` calls yield `2` and a fresh instance starts at `0`).

## 2. Passive view (`ScoreView.cs`)

```csharp
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Score
{
    public sealed class ScoreView : ViewBase
    {
        [SerializeField] private Text valueLabel;
        [SerializeField] private Button addButton;

        public Button AddButton => addButton;
        public void Render(int points) => valueLabel.text = points.ToString();
    }
}
```

`ScoreView` holds serialized UI references and a render method only—no DI injection and no game logic.

## 3. Presenter (`ScorePresenter.cs`)

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.UI;
using R3;

namespace Game.Features.Score
{
    public sealed class ScorePresenter : Presenter<ScoreView>
    {
        private readonly SessionScore _score;

        [UnityEngine.Scripting.Preserve]
        public ScorePresenter(SessionScore score) => _score = score;

        protected override void OnBind()
        {
            View.AddButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (OpenToken.IsCancellationRequested) return;
                _score.AddPoint();
                View.Render(_score.Points);
            }).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            View.Render(_score.Points);
            return UniTask.CompletedTask;
        }
    }
}
```

Key presenter rules:

- Bind view inputs once in `OnBind()` with `AddTo(Bindings)` (disposed with the presenter).
- If external writers can also change the score, expose a read-only R3 `ReadOnlyReactiveProperty<int>` on the model/service and subscribe in `OnOpenAsync` with `AddTo(OpenBindings)` (cleared on close).
- Before awaiting async work inside a handler, capture `var token = OpenToken` and recheck `token.IsCancellationRequested` before touching `View` so a stale request never updates a reopened window.

## 4. Create the prefab and wire `LocalAssets`

1. Create `Assets/Game/Features/Score/Prefabs/Score.prefab`:
   - Root object: full-stretch `RectTransform`, `Canvas`, `GraphicRaycaster`, `CanvasGroup`, and `ScoreView`.
   - Child object: `SafeAreaFitter` containing a `Text` and a `Button` with a raycastable graphic.
   - Assign the font and wire `valueLabel` and `addButton` on `ScoreView`. Reuse the framework's `UIRoot` and `EventSystem`.
2. In `Assets/Game/Bootstrap/GameLifetimeScope.cs`, add `[SerializeField] private GameObject scorePrefab;` and assign `Score.prefab` in `Assets/Game/Scenes/Boot.unity`. Keep the existing startup factory and table resolver.
3. In `Assets/Game/Bootstrap/LocalAssets.cs`, add `WithScore`:

```csharp
public LocalAssets WithScore(GameObject prefab)
{
    if (!prefab) throw new InvalidOperationException("Assign Score on GameLifetimeScope");
    _prefabs.Add("UI/Score", prefab);
    return this;
}
```

4. In `GameLifetimeScope.RegisterCustomAssetBackend`, append `.WithScore(scorePrefab)` to the existing `new LocalAssets(...)` expression. The Boot scene owns the serialized prefab, so `LocalAssets.Dispose()` continues to destroy only `_generated`.
5. In `LocalAssets.LoadAsync<T>`, insert the following branch **after `ct.ThrowIfCancellationRequested()` and before the `_screen`-only guard** (`IsLocationValid` already checks `_prefabs`):

```csharp
if (IsInitialized && !_disposed && location == "UI/Score" &&
    typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var score))
    return UniTask.FromResult(new AssetLease<T>(score as T, Borrowed.Instance));
```

## 5. Register, open and verify

1. Import `Game.Features.Score` in `Assets/Game/Bootstrap/GameLifetimeScope.cs` and `Assets/Game/Bootstrap/GameEntry.cs`.
2. In `GameLifetimeScope.ConfigureGame`, keep `InstallSelection(builder)` and the `IGameEntry` registration, and add:

```csharp
builder.Register<SessionScore>(Lifetime.Singleton);
builder.RegisterWindow<ScorePresenter>(new UIWindowConfig("UI/Score", UILayer.Screen)
    { Fullscreen = true, CloseOnBack = false });
```

3. To make the score screen the first screen, replace the `OpenAsync` call in `GameEntry.OnBootCompletedAsync` with `await _ui.OpenAsync<ScorePresenter>(ct);` and remove the unused `StartupMessage` parameter. Keep exactly one `IGameEntry`. (For screens requiring arguments, inherit `Presenter<TView, TArgs>` and open via `OpenAsync<TPresenter, TArgs>(args, ct)`.)
4. Update `Assets/Game/Tests/PlayMode/StarterPlayTests.cs` in your game copy (keep the two Boot loads and awaited `ShutdownAsync()`):
   - Wait for `ui.IsOpen<ScorePresenter>()`, locate `ScoreView`, assert `0`, invoke `AddButton.onClick` twice, and assert `2`.
   - Close and reopen `ScorePresenter` through `IUIService`, tap once, and assert `3`.
   - On the second Boot load, assert `0`.
   - Add negative tests for an unassigned `scorePrefab` and a mismatched `ViewBase` type.
5. Run **HCGF → Validate Mini-Game Assets** and fix any errors.

## 6. Extending further

- **Persist a high score:** Register a `SaveableModel<TData>` via `builder.RegisterSaveable<TModel>()` with a unique `SaveKey`, and update it via `Mutate` after load. For linked claims/rewards, edit all affected models inside one `ISaveService.BeginBatch()` / `Commit(batch)` transaction. See [Architecture](ARCHITECTURE.md).
- **Scale to a multi-screen game:** Follow the [sample composition root](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) and [result popup presenter](../Samples/Assets/Game/Features/Result/Scripts/ResultPopupPresenter.cs). Place shared navigation interfaces in `Game.Core` and observe committed outcomes across features via `IEventBus` struct events.
