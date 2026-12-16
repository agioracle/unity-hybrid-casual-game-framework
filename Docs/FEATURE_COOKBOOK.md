# Build a score screen in a new game

[简体中文](FEATURE_COOKBOOK.zh-CN.md)

Build a score screen in an **initialized main game**. You can use a game with or without tables. The score starts at zero and increases by one per tap. It survives window closure and resets when the game scope ends. This exercise needs no economy, store or network services.

Create the next three files in `Assets/Game/Features/Score/Scripts/` under `Game.Features`. Keep that assembly's references to `HCGF.UI`, `UniTask`, `R3.Unity` and `UnityEngine.UI`. The contract runner compiles these three blocks together.

## 1. SessionScore.cs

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

The service owns the rule. Test two calls producing 2 and an independent instance starting at 0 without constructing any GameObjects.

## 2. ScoreView.cs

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

## 3. ScorePresenter.cs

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

Bind inputs once. If multiple writers can change the score, expose a read-only R3 projection and subscribe in `OnOpenAsync` with `AddTo(OpenBindings)`. Capture `var token = OpenToken` before awaiting UI work. Test it again before rendering to prevent an old request updating a reopened window.

## 4. Connect a prefab to the local loader

1. Create `Assets/Game/Features/Score/Prefabs/Score.prefab` with a full-stretch RectTransform, Canvas, GraphicRaycaster, CanvasGroup and ScoreView on its root. Put a Text and Button inside a SafeAreaFitter child. Assign the font, both fields and a raycastable button graphic. Use the existing UI root and EventSystem.
2. In `GameLifetimeScope` add `[SerializeField] private GameObject scorePrefab;`. In Boot assign the prefab to that field. Keep the existing startup factory and table resolver.
3. In `LocalAssets` add the following method. In `RegisterCustomAssetBackend` append `.WithScore(scorePrefab)` to the existing `new LocalAssets(...)` expression. The Boot scene owns this serialized asset. Dispose only the generated startup object.

```csharp
public LocalAssets WithScore(GameObject prefab)
{
    if (!prefab) throw new InvalidOperationException("Assign Score on GameLifetimeScope");
    _prefabs.Add("UI/Score", prefab);
    return this;
}
```

4. In `LocalAssets.LoadAsync<T>` insert this branch **after the cancellation check and before the startup-only guard**. The existing `IsLocationValid` already queries `_prefabs`. A registry entry by itself cannot load a prefab.

```csharp
if (IsInitialized && !_disposed && location == "UI/Score" &&
    typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var score))
    return UniTask.FromResult(new AssetLease<T>(score as T, Borrowed.Instance));
```

## 5. Register, open and test the score screen

Import `Game.Features.Score` in the scope and entry. In `ConfigureGame` keep `InstallSelection(builder)` and the existing entry registration. Add these lines before resolving any windows.

```csharp
builder.Register<SessionScore>(Lifetime.Singleton);
builder.RegisterWindow<ScorePresenter>(new UIWindowConfig("UI/Score", UILayer.Screen)
    { Fullscreen = true, CloseOnBack = false });
```

For a dedicated first screen, replace the startup open call in `GameEntry.OnBootCompletedAsync` with `await _ui.OpenAsync<ScorePresenter>(ct);`. Remove the unused StartupMessage dependency when retiring that screen. Keep exactly one `IGameEntry`. For a screen requiring arguments use `Presenter<TView,TArgs>` and `OpenAsync<TPresenter,TArgs>(args, ct)`.

Update [StarterPlayTests](../Assets/Game/Tests/PlayMode/StarterPlayTests.cs) in the game copy. Keep the two Boot loads and awaited shutdown. Wait for `IsOpen<ScorePresenter>()`, find ScoreView, assert 0, invoke the button twice, assert 2. Close and reopen via IUIService, tap once and expect 3. On the second boot expect 0. Test an unassigned prefab and a wrong View type separately. Run the asset validator on the built configuration.

## 6. Extend only when the rule changes

- For a saved high score, register a `SaveableModel<T>` via `RegisterSaveable`, give it a unique SaveKey and update the DTO through `Mutate` after load. For a claimed prize, prepare the claim, progress and reward in the same batch. See [persistence](ARCHITECTURE.md).
- For a full game, follow [the sample composition](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) and [result presentation](../Samples/Assets/Game/Features/Result/Scripts/ResultPopupPresenter.cs). Move navigation contracts into Game.Core. Other features observe committed outcomes through struct events.
