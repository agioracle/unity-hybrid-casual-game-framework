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
        [UnityEngine.Scripting.Preserve]
        public SessionScore() { }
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

3. In `GameEntry.OnBootCompletedAsync` add `await _ui.OpenAsync<ScorePresenter>(ct);` **after** the existing `await _ui.OpenAsync<StartupPresenter, string>(...)`. Keep `StartupMessage` and the single `IGameEntry`. The fullscreen score window covers the startup view until closed.
4. Add `ScorePlayTests.cs` deriving from `IsolatedGameTest` under `Assets/Game/Tests/PlayMode/`. Follow the two Boot loads and awaited `ShutdownAsync()` in `StarterPlayTests.cs`. Leave that file intact so Manage Modules can update its service assertions.
   - Wait for `ui.IsOpen<ScorePresenter>()`, locate `ScoreView`, assert `0`, invoke `AddButton.onClick` twice, and assert `2`.
   - Close and reopen `ScorePresenter` through `IUIService`, tap once, and assert `3`.
   - On the second Boot load, assert `0`.
   - Add negative tests for an unassigned `scorePrefab` and a mismatched `ViewBase` type.
5. Run **HCGF → Validate Mini-Game Assets** and fix any errors.

## 6. Extending further

- **Persist a high score:** Register a `SaveableModel<TData>` via `builder.RegisterSaveable<TModel>()` with a unique `SaveKey`, and update it via `Mutate` after load. For linked claims/rewards, edit all affected models inside one `ISaveService.BeginBatch()` / `Commit(batch)` transaction. See [Architecture](ARCHITECTURE.md).
- **Scale to a multi-screen game:** Follow the sample composition root (`Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs`) and result popup presenter (`Samples/Assets/Game/Features/Result/Scripts/ResultPopupPresenter.cs`). Place shared navigation interfaces in `Game.Core` and observe committed outcomes across features via `IEventBus` struct events.

## Result reward use case

The Samples popup uses `IResultAdConfirmation.ConfirmAdAsync` to check the displayed rate. Older implementations can still use `IResultRewardService.ClaimAdAsync(outcomeId, token)`. Capture `OpenToken` and check that the window is open and the outcome is still current after awaiting. Show success only on `Completed`. Keep the original operation on `PendingRecovery` and prevent redispatch. Report `Rejected` or `Unavailable` and do not display success on `Cancelled`.

Prepare the claim flag, coins and quest inside the owning feature. `ShowRewardedAsync` commits them with the operation history. The callback only edits the draft. Never start another commit inside it. Idle mining uses the same call with a harvest ID and an ore increment. Share interfaces through `Game.Core` and bind them in Bootstrap. A direct reference to another feature’s implementation in the same or another checked game assembly triggers `HCGF008`.

### L1 · Samples caller

This section is for Samples only. New games can go straight to L2. After `var response = await ResultClick.Claim(service, outcomeId, token);` retain the original receipt and reason in `response.Result`. Apply `response.Action` only while the window is still open and the outcome ID is unchanged.

This separate consumer maps all five results to UI actions. For `recover` keep the original outcome ID and let the domain service reconcile it. Block redispatch. For `retry_later` let the player retry only after checking eligibility again.

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Core;

namespace Game.Tests
{
    internal static class ResultClick
    {
        public static async UniTask<(OperationResult Result, string Action)> Claim(
            IResultRewardService service, string id, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return (new OperationResult(OperationStatus.Cancelled), "closed");
            var result = await service.ClaimAdAsync(id, ct);
            switch (result.Status)
            {
                case OperationStatus.Completed: return (result, "refresh");
                case OperationStatus.Rejected: return (result, "denied");
                case OperationStatus.Unavailable: return (result, "retry_later");
                case OperationStatus.Cancelled: return (result, "closed");
                case OperationStatus.PendingRecovery: return (result, "recover");
                default: throw new System.InvalidOperationException();
            }
        }
    }
}
```

### L2 · Add a one-time gift to the score screen

Create a JSON or no-config game from a source ZIP and follow steps 1–5. No Samples dependency. Reference `HCGF.Save` from `Game.Features.asmdef` and create `ScoreReward.cs` alongside the score scripts. Each local save gets 10 coins once, eligible again after a save reset. Keep the gift ID stable across taps. Commit the marker and balance together.

```csharp
using System.Threading;
using HCGF.Core;
using HCGF.Save;

namespace Game.Features.Score
{
    [System.Serializable]
    public sealed class ScoreData
    {
        public string claim;
        public int coins;
    }

    public sealed class ScoreReward : SaveableModel<ScoreData>
    {
        private const string ClaimId = "score:first:v1";
        [UnityEngine.Scripting.Preserve]
        public ScoreReward() { }
        public override string SaveKey => "score.reward";
        public int Coins => Data.coins;
        public bool Claimed => Data.claim == ClaimId;

        public OperationResult Claim(ISaveService save, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery);
            if (!save.IsLoaded) return new OperationResult(OperationStatus.Unavailable);
            if (Claimed) return new OperationResult(OperationStatus.Rejected, "already_claimed");
            var batch = save.BeginBatch();
            var draft = batch.Edit(this);
            draft.claim = ClaimId;
            draft.coins = checked(draft.coins + 10);
            return save.Commit(batch).ToOperationResult();
        }
    }
}
```

Add these members inside `ScoreView`. Add a Button and Text under the safe area, assign the font and wire `claimButton` and `rewardLabel`.

```csharp
[SerializeField] private Button claimButton;
[SerializeField] private Text rewardLabel;
public Button ClaimButton => claimButton;
public void RenderReward(int coins, string status, bool enabled)
{
    rewardLabel.text = coins + " " + status;
    claimButton.interactable = enabled;
}
```

Replace `ScorePresenter.cs`.

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Events;
using HCGF.Save;
using HCGF.UI;
using R3;

namespace Game.Features.Score
{
    public sealed class ScorePresenter : Presenter<ScoreView>
    {
        private readonly SessionScore _score;
        private readonly ScoreReward _reward;
        private readonly ISaveService _save;
        private readonly IEventBus _events;

        [UnityEngine.Scripting.Preserve]
        public ScorePresenter(SessionScore score, ScoreReward reward, ISaveService save, IEventBus events)
        { _score = score; _reward = reward; _save = save; _events = events; }

        protected override void OnBind()
        {
            View.AddButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (OpenToken.IsCancellationRequested) return;
                _score.AddPoint();
                View.Render(_score.Points);
            }).AddTo(Bindings);
            View.ClaimButton.OnClickAsObservable().Subscribe(_ =>
            {
                var token = OpenToken;
                if (token.IsCancellationRequested) return;
                var result = _reward.Claim(_save, token);
                if (!token.IsCancellationRequested) Refresh(result.Reason ?? result.Status.ToString());
            }).AddTo(Bindings);
        }

        private void Refresh(string status)
        {
            bool pending = _save.RecoveryRequired;
            View.RenderReward(_reward.Coins, pending ? "PendingRecovery" : status,
                _save.IsLoaded && !pending && !_reward.Claimed);
        }

        protected override UniTask OnOpenAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            View.Render(_score.Points);
            _events.Subscribe<LocalSaveRecoveredEvent>(_ =>
                Refresh(_reward.Claimed ? "claimed" : "ready")).AddTo(OpenBindings);
            Refresh(_reward.Claimed ? "claimed" : "ready");
            return UniTask.CompletedTask;
        }
    }
}
```

Run Boot once with the model registration intentionally omitted. If the console reports `No such registration of type: Game.Features.Score.ScoreReward`, add `builder.RegisterSaveable<ScoreReward>();` after `InstallSelection(builder);` in `GameLifetimeScope.ConfigureGame`. An ordinary singleton will not participate in load and commit. For `Assign Score` check the scene prefab reference first.

Restart and tap twice. Expect 0 → 10 only once. Reopen the window and restart the game with the same save. Expect 10 and a disabled button. A confirmed failed write leaves 0 and permits manual retry. An uncertain write disables the button. The save service retries the original commit. Confirmation refreshes an open window immediately. Closing removes the subscription and reopening reads the confirmed model. This local gift grants no paid or server entitlement.

### L3 · Test a storage fault

Create `ScoreRecoveryTests.cs` under `Assets/Game/Tests/PlayMode/` with this complete example. Run `LostAck` in the PlayMode tab of Test Runner. `IsolatedGameTest` installs test storage that simulates a lost acknowledgement after writing. Recovery must use the same commit ID. Player storage remains untouched.

```csharp
using System.Collections;
using Cysharp.Threading.Tasks;
using Game.Bootstrap;
using Game.Features.Score;
using HCGF.Core;
using HCGF.Core.Storage;
using HCGF.Save;
using HCGF.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer;

namespace Game.Tests.PlayMode
{
    public sealed class ScoreRecoveryTests : IsolatedGameTest
    {
        [UnityTest]
        public IEnumerator LostAck()
        {
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var scope = Object.FindObjectOfType<GameLifetimeScope>();
            var save = scope.Container.Resolve<ISaveService>();
            var ui = scope.Container.Resolve<IUIService>();
            var end = Time.realtimeSinceStartup + 10;
            while (!ui.IsOpen<ScorePresenter>() && Time.realtimeSinceStartup < end) yield return null;
            Assert.IsTrue(ui.IsOpen<ScorePresenter>());
            var reward = scope.Container.Resolve<ScoreReward>();
            Storage.Status = SaveCommitStatus.Indeterminate;
            var pending = reward.Claim(save, default);
            Assert.AreEqual(OperationStatus.PendingRecovery, pending.Status);
            Assert.IsNotEmpty(pending.Receipt);
            int writes = Storage.Writes.Count;
            Assert.AreEqual(OperationStatus.PendingRecovery, reward.Claim(save, default).Status);
            Assert.AreEqual(writes, Storage.Writes.Count);
            Assert.AreEqual(0, reward.Coins);
            Storage.Status = SaveCommitStatus.Committed;
            var recovered = save.RecoverPending();
            Assert.AreEqual(SaveCommitStatus.Committed, recovered.Status);
            Assert.AreEqual(pending.Receipt, recovered.CommitId);
            Assert.AreEqual(10, reward.Coins);
            yield return scope.ShutdownAsync().ToCoroutine();
        }
    }
}
```
