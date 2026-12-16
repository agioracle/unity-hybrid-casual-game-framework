# HCGF Feature Development Cookbook

English | [简体中文](FEATURE_COOKBOOK.zh-CN.md)

Copy-pasteable, production-grade recipes for the 5 most common Hybrid-Casual development tasks. Every recipe strictly obeys [AGENTS.md](../AGENTS.md) constraints (IL2CPP constructor preservation, peer feature isolation, zero-GC hot paths, and anti-overengineering).

---

## Recipe 1: Add a New Pluggable Vertical Feature Slice (End-to-End)

Suppose we are adding a **Lucky Spin (`SpinWheel`)** feature under `Assets/Game/Features/SpinWheel/` that can be opened from `HomePresenter` without coupling `Home` to `SpinWheel`.

Run `python3 Tools/create_sample.py levels com.example.wheel ../Wheel --module wheel`. The new project includes the scripts below, a separate lobby button and a test. The shop stays available. Open Boot in the new project, choose **HCGF → Starter → Create Spin Wheel Prefab** and save the scene. Repeating this selects the existing asset. Press Play and choose SPIN WHEEL in the lobby. Follow the steps below for manual integration into the full game.

### 1. Define Cross-Feature Contract in `Assets/Game/Core/` (`Game.Core`)
```csharp
// Assets/Game/Core/Contracts/ISpinWheelService.cs
using R3;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;

namespace Game.Core
{
    public interface ISpinWheelService
    {
        ReadOnlyReactiveProperty<int> FreeSpinsRemaining { get; }
        OperationResult Spin();
        UniTask<OperationResult> ClaimAdBonusAsync(CancellationToken ct = default);
    }
}
```
*(Also add `UniTask OpenSpinWheelAsync(CancellationToken ct = default);` to `IGameFlowNavigator` in `Game.Core` and implement it in `Game.Bootstrap.GameFlowNavigator` via `_ui.OpenAsync<SpinWheelPopupPresenter>(ct).AsUniTask()`.)*

### 2. Persistent Model + Direct Domain Service (`Features/SpinWheel/Scripts/SpinWheelFeature.cs`)
```csharp
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Template.Monetization;
using Game.Core;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.UI;
using R3;

namespace Game.Features.SpinWheel
{
    [Serializable]
    public sealed class SpinWheelSaveDto
    {
        public int version = 1;
        public int freeSpins = 3;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SpinWheelModel : SaveableModel<SpinWheelSaveDto>, IDisposable
    {
        private readonly ReactiveProperty<int> _freeSpins = new ReactiveProperty<int>(3);

        [UnityEngine.Scripting.Preserve]
        public SpinWheelModel() { }

        public override string SaveKey => "game.spin_wheel"; // Globally unique!
        public ReadOnlyReactiveProperty<int> FreeSpins => _freeSpins;

        internal bool PrepareSpin(SaveBatch batch)
        {
            var data = batch.Edit(this);
            if (data.freeSpins <= 0) return false;
            data.freeSpins--;
            return true;
        }

        protected override void OnLoaded() => _freeSpins.Value = Math.Max(0, Data.freeSpins);
        public void Dispose() => _freeSpins.Dispose();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SpinWheelService : ISpinWheelService
    {
        private const string RedDotPath = "Lobby/SpinWheel";
        private readonly SpinWheelModel _model;
        private readonly IEconomyService _economy;
        private readonly IRedDotService _redDots;
        private readonly ISaveService _save;
        private readonly IMonetizationService _monetization;

        // MANDATORY: Annotate parameterized constructor for WebGL High Stripping!
        [UnityEngine.Scripting.Preserve]
        public SpinWheelService(SpinWheelModel model, IEconomyService economy, IRedDotService redDots, ISaveService save, IMonetizationService monetization)
        {
            _model = model;
            _economy = economy;
            _redDots = redDots; _save = save; _monetization = monetization;
        }

        public ReadOnlyReactiveProperty<int> FreeSpinsRemaining => _model.FreeSpins;

        // One introductory ad bonus per saved owner. Reopening the window cannot create another claim.
        public UniTask<OperationResult> ClaimAdBonusAsync(CancellationToken ct = default)
            => _monetization.ShowRewardedAsync("spin_extra", "game.spin_wheel:intro:v1", batch =>
            {
                _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 200) }, "spin_ad");
                return true;
            }, ct);

        public OperationResult Spin()
        {
            if (!_save.IsLoaded || _save.RecoveryRequired)
                return new OperationResult(OperationStatus.Unavailable, "save_not_ready");
            var batch = _save.BeginBatch();
            if (!_model.PrepareSpin(batch))
                return new OperationResult(OperationStatus.Rejected, "no_spins");
            _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 150) }, "spin_wheel");
            var result = _save.Commit(batch).ToOperationResult();
            if (result.Succeeded) _redDots.SetLeafCount(RedDotPath, _model.FreeSpins.CurrentValue);
            return result;
        }
    }
}
```

### 3. Passive `ViewBase` + `Presenter` (`Features/SpinWheel/Scripts/SpinWheelPopupView.cs`)
- Prefab root (`Features/SpinWheel/Prefabs/SpinWheelPopupView.prefab`) MUST have: `RectTransform` + `Canvas` + `GraphicRaycaster` + `CanvasGroup` (+ optional `FadeScaleTransition`), with interactive buttons inside a `SafeAreaFitter` child.

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.SpinWheel
{
    public sealed class SpinWheelPopupView : ViewBase
    {
        public Text SpinsText;
        public Button SpinButton;
        public Button AdSpinButton;
        public Button CloseButton;
    }

    public sealed class SpinWheelPopupPresenter : Presenter<SpinWheelPopupView>
    {
        private readonly ISpinWheelService _spin;
        private readonly HCGF.Core.Events.IEventBus _bus;
        private readonly IFlyingRewardService _flying;

        [UnityEngine.Scripting.Preserve]
        public SpinWheelPopupPresenter(
            ISpinWheelService spin,
            IFlyingRewardService flying, HCGF.Core.Events.IEventBus bus)
        {
            _bus = bus;
            _spin = spin;
            _flying = flying;
        }

        protected override void OnBind()
        {
            View.SpinButton.OnClickAsObservable().Subscribe(_ => SpinAsync(OpenToken).Forget()).AddTo(Bindings);
            View.AdSpinButton.OnClickAsObservable().Subscribe(_ => ClaimAdAsync(OpenToken).Forget()).AddTo(Bindings);

            View.CloseButton.OnClickAsObservable().Subscribe(_ => CloseSelfAsync().Forget()).AddTo(Bindings);
        }

        private async UniTask SpinAsync(CancellationToken token)
        {
            var result = _spin.Spin();
            if (result.Status == HCGF.Core.OperationStatus.PendingRecovery)
            {
                View.SpinButton.interactable = false;
                View.SpinsText.text = "Saving…";
                await HCGF.Save.LocalSaveRecoveredEvent.WaitAsync(_bus, result.Receipt, token);
            }
            else if (!result.Succeeded)
            {
                View.SpinsText.text = result.Reason;
                return;
            }
            if (!token.IsCancellationRequested)
                _flying.PlayBurst(Vector2.zero, new Vector2(0, 420), Color.yellow, 8);
        }

        private async UniTask ClaimAdAsync(CancellationToken token)
        {
            View.AdSpinButton.interactable = false;
            var result = await _spin.ClaimAdBonusAsync(token);
            if (token.IsCancellationRequested) return;
            if (result.Succeeded) _flying.PlayBurst(Vector2.zero, new Vector2(0, 420), Color.yellow, 8);
            else if (result.Status == HCGF.Core.OperationStatus.PendingRecovery)
                View.SpinsText.text = "Reward needs recovery"; // Localize in the game; resume the original claim after save recovery.
            View.AdSpinButton.interactable = !result.Succeeded && result.Status != HCGF.Core.OperationStatus.PendingRecovery;
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _spin.FreeSpinsRemaining
                .Subscribe(left =>
                {
                    View.SpinsText.text = $"Free Spins: {left}";
                    View.SpinButton.interactable = left > 0;
                })
                .AddTo(OpenBindings);

            return UniTask.CompletedTask;
        }
    }
}
```

### 4. Wire in `GameLifetimeScope.ConfigureGame` (`Assets/Game/Bootstrap/`)
Add `using Game.Features.SpinWheel;` at file scope. Insert this block on the full-game path in `ConfigureGame`.

```csharp
builder.RegisterSaveable<SpinWheelModel>();
builder.Register<SpinWheelService>(Lifetime.Singleton).As<ISpinWheelService>();
builder.RegisterWindow<SpinWheelPopupPresenter>(new UIWindowConfig("UI/SpinWheelPopupView", UILayer.Popup)
{
    CacheOnClose = false,
    Fullscreen = false,
    CloseOnBack = true,
});
```

### 5. Save and reopen the window

Attach the matching `SpinWheelPopupView` script to the root. Create one Text and three Buttons in the safe area, assign all four fields and save as `SpinWheelPopupView.prefab`. With Boot open, select the prefab in Project, choose **HCGF → Starter → Bind Selected Prefab**, run **Check Prefabs** and save the scene. Double-click any missing-field warning in Console, fix the field and check again. Keep `UI/SpinWheelPopupView` when switching to YooAsset.

For a first exercise, temporarily change the shop handler in `HomePresenter` from `_navigator.OpenShopAsync(OpenToken)` to `_navigator.OpenSpinWheelAsync(OpenToken)`, keeping `.Forget()`. Starting with three spins, spin once, close and reopen. Expect two spins left and 150 coins added once. Observe the original receipt while a local commit is pending. Closing cancels the observer. Reopening reads the committed model. Run `python3 Tools/verify_starters.py --case cookbook` to check this flow in a fresh project.

---

## Recipe 2: Lobby Return Popup Sequence (`IPopupQueue` + `IFlyingRewardService`)

Prevent overlapping popups when returning to Lobby (e.g., Daily Check-In -> Starter Offer):

```csharp
// Higher priority runs first; canShow is evaluated lazily right before opening!
_popupQueue.Enqueue(
    showAndWaitClose: async ct =>
    {
        var presenter = await _ui.OpenAsync<CheckInPopupPresenter>(ct);
        await UniTask.WaitUntil(() => !_ui.IsOpen<CheckInPopupPresenter>(), cancellationToken: ct);
    },
    priority: 100,
    canShow: () => _checkIn.CanClaim);

_popupQueue.Enqueue(
    showAndWaitClose: async ct =>
    {
        await _ui.OpenAsync<StarterPackPopupPresenter>(ct);
        await UniTask.WaitUntil(() => !_ui.IsOpen<StarterPackPopupPresenter>(), cancellationToken: ct);
    },
    priority: 50,
    canShow: () => !_monetizationModel.HasNoAds.CurrentValue);

// When entering GameplayState, pause or clear pending lobby popups:
_popupQueue.Clear();
```

---

## Recipe 3: High-Frequency Gameplay Entities, Timers & Undo

Never resolve bullets, enemies, or floating damage via VContainer:

```csharp
// 1. Prewarm during GameplayState.EnterAsync (automatically sliced at <= 2.5 ms/frame):
await _pool.PrewarmAsync("Gameplay/EnemySlime", count: 24, cancellationToken);

// 2. Zero-await synchronous spawn in hot combat loops:
if (_pool.TryRent("Gameplay/EnemySlime", spawnPos, Quaternion.identity, arenaRoot, out var rental))
{
    rental.Instance.GetComponent<EnemySlime>().Init(hp: 50, rental: rental);
    // EnemySlime captures this rental per operation and calls rental.TryReturn() on completion.
}

// 3. Logical combat cooldowns via ITimerService (zero UniTask state-machine allocations, respects Time.timeScale):
var buffTimer = _timers.Schedule(durationSeconds: 5f, onComplete: EndFrenzyBuff, unscaled: false);

// 4. Trim parked instances when leaving GameplayState:
_pool.TrimInactive();
```

---

## Recipe 4: Design Config Tables + Remote Config A/B Overrides

[Configuration tables and localization guide](CONFIG_PIPELINE.md)

1. Author source data in `Sources/ConfigSource/` (one format per game, JSON or Excel) — never commit `.xlsx` inside `Assets/`.
2. Define fields and bindings in `Sources/ConfigSource/JSON/schema.json` or directly in the Excel workbooks. The exporter generates DTOs, table data and `ConfigManifest.asset`, preserving existing Unity GUIDs. Never hand-edit outputs; keep query/game policies in partial classes in `Core/Configs/GameConfigQueries.cs`.
3. Use **HCGF → Config → Export Configs** to export and verify Unity references. The CLI export command is `python3 Sources/ConfigSource/export_configs.py`. Use **Validate Configs** for a read-only check. CI runs `python3 Sources/ConfigSource/export_configs.py --check`. Modular games generate table registrations. In Classic Levels, register new tables explicitly in `GameConfigBootStep`.
4. Layer `IRemoteConfigService` overrides over static table defaults for live tuning:

```csharp
var baseHp = _configs.Get<LevelConfigTable>().GetLevel(level).bossHp;
var difficultyMul = _remoteConfig.GetFloat("ab.boss_hp_multiplier", defaultValue: 1.0f);
var finalHp = Mathf.RoundToInt(baseHp * difficultyMul);
```

---

## Recipe 5: Safe Save Schema Migration (`SaveableModel.Migrate`)

**Never rename an existing `SaveKey`** in a live game (doing so wipes player progress). Instead, bump `version` on your DTO and migrate in-place inside `Migrate`:

```csharp
[Serializable]
public sealed class HeroSaveDto
{
    public int version = 2;
    public int powerLevel = 1;      // v1 field
    public int critRateLevel = 1;   // Added in v2
}

protected override void Migrate(HeroSaveDto data)
{
    if (data.version < 2)
    {
        // Existing v1 players start with bonus crit level proportional to their v1 power:
        data.critRateLevel = Math.Max(1, data.powerLevel / 2);
        data.version = 2;
    }
}
```

## Snapshot persistence migration

The save service now requires a ready player session and a confirming snapshot store. Related claims/rewards must use a detached SaveBatch and check the three-state commit result; old raw-KV cloud adapters are rejected. Progress reset preserves commercial and recovery records. See the [Save module](../Packages/com.hcgf.framework/Runtime/Save/README.md) for recovery, import watermarks and test storage isolation. Related business changes must use the current domain entry points, not separated claim/reward callbacks.
