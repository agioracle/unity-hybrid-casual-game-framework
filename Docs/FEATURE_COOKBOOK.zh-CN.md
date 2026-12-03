# HCGF 业务研发实战手册（Cookbook）

[English](FEATURE_COOKBOOK.md) | 简体中文

本手册汇总混合休闲游戏研发最高频的 **5 个端到端标准代码配方（Copy-Pasteable Recipes）**。所有配方均严格遵循 [AGENTS.md](../AGENTS.md) 规范（IL2CPP 构造函数防裁剪、同级 Feature 零互引、热路径零 GC 与反过度工程）。

---

## 配方 1：从零新增一个独立可插拔的业务特性（以幸运转盘 `SpinWheel` 为例）

目标：在 `Assets/Game/Features/SpinWheel/` 下新增转盘系统，并从大厅 `HomePresenter` 打开它，同时保证删除 `SpinWheel/` 目录时大厅无需大改且同级零直接引用。

### 第 1 步：在 `Assets/Game/Core/` 下沉跨特性契约（`Game.Core`）
```csharp
// Assets/Game/Core/Contracts/ISpinWheelService.cs
using R3;

namespace Game.Core
{
    public interface ISpinWheelService
    {
        ReadOnlyReactiveProperty<int> FreeSpinsRemaining { get; }
        bool TrySpin(out long wonCoins);
    }
}
```
*（同时在 `IGameFlowNavigator` 中增加 `UniTask OpenSpinWheelAsync(CancellationToken ct = default);`，并在唯一装配入口 `Game.Bootstrap.GameFlowNavigator` 中调用 `_ui.OpenAsync<SpinWheelPopupPresenter>(ct).AsUniTask()`。）*

### 第 2 步：编写持久化 Model 与直观 Domain Service（`Features/SpinWheel/Scripts/SpinWheelFeature.cs`）
```csharp
using System;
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

        public override string SaveKey => "game.spin_wheel"; // 必须全局唯一！
        public ReadOnlyReactiveProperty<int> FreeSpins => _freeSpins;

        internal bool ConsumeSpinInternal()
        {
            if (_freeSpins.CurrentValue <= 0) return false;
            _freeSpins.Value--;
            MarkDirty();
            return true;
        }

        protected override void OnLoaded() => _freeSpins.Value = Math.Max(0, Data.freeSpins);
        protected override void OnBeforeSave() => Data.freeSpins = _freeSpins.CurrentValue;
        public void Dispose() => _freeSpins.Dispose();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SpinWheelService : ISpinWheelService
    {
        private const string RedDotPath = "Lobby/SpinWheel";
        private readonly SpinWheelModel _model;
        private readonly IEconomyService _economy;
        private readonly IRedDotService _redDots;

        // 必加：防止小游戏 WebGL High Stripping 裁掉有参构造函数！
        [UnityEngine.Scripting.Preserve]
        public SpinWheelService(SpinWheelModel model, IEconomyService economy, IRedDotService redDots)
        {
            _model = model;
            _economy = economy;
            _redDots = redDots;
        }

        public ReadOnlyReactiveProperty<int> FreeSpinsRemaining => _model.FreeSpins;

        public bool TrySpin(out long wonCoins)
        {
            wonCoins = 0;
            if (!_model.ConsumeSpinInternal()) return false;
            wonCoins = 150;
            _economy.Grant(ItemIds.Coin, wonCoins, "spin_wheel");
            _redDots.SetLeafCount(RedDotPath, _model.FreeSpins.CurrentValue);
            return true;
        }
    }
}
```

### 第 3 步：编写被动 `ViewBase` 与 `Presenter`（`Features/SpinWheel/Scripts/SpinWheelUI.cs`）
- 预制体根节点（`Features/SpinWheel/Prefabs/SpinWheelPopupView.prefab`）**必须挂载**：`RectTransform` + `Canvas` + `GraphicRaycaster` + `CanvasGroup`（可选挂 `FadeScaleTransition`），交互内容放在挂载了 `SafeAreaFitter` 的子节点下。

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
        private readonly IMonetizationService _monetization;
        private readonly IEconomyService _economy;
        private readonly IFlyingRewardService _flying;

        [UnityEngine.Scripting.Preserve]
        public SpinWheelPopupPresenter(
            ISpinWheelService spin,
            IMonetizationService monetization,
            IEconomyService economy,
            IFlyingRewardService flying)
        {
            _spin = spin;
            _monetization = monetization;
            _economy = economy;
            _flying = flying;
        }

        protected override void OnBind()
        {
            View.SpinButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_spin.TrySpin(out _))
                    _flying.PlayBurst(Vector2.zero, new Vector2(0, 420), Color.yellow, 8);
            }).AddTo(Bindings);

            View.AdSpinButton.OnClickAsObservable().Subscribe(_ =>
                _monetization.ShowRewardedAsync(
                    "spin_extra",
                    () => _economy.Grant(ItemIds.Coin, 200, "spin_ad"),
                    OpenToken).Forget()
            ).AddTo(Bindings);

            View.CloseButton.OnClickAsObservable().Subscribe(_ => CloseSelfAsync().Forget()).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _spin.FreeSpinsRemaining
                .Subscribe(left =>
                {
                    View.SpinsText.text = $"剩余免费次数: {left}";
                    View.SpinButton.interactable = left > 0;
                })
                .AddTo(OpenBindings);

            return UniTask.CompletedTask;
        }
    }
}
```

### 第 4 步：在 `GameLifetimeScope.ConfigureGame` 注册装配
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

---

## 配方 2：大厅返场弹窗链编排（`IPopupQueue` 防重叠）

当玩家结算回到大厅时，按优先级依次弹出“每日签到 -> 首充破冰礼包”，并在玩家已购买免广告时自动跳过过期礼包：

```csharp
// priority 越大越先弹；canShow 在真正准备弹出的那一刻才惰性求值！
_popupQueue.Enqueue(
    showAndWaitClose: async ct =>
    {
        await _ui.OpenAsync<CheckInPopupPresenter>(ct);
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

// 点击开始战斗离开大厅时，一键清空尚未弹出的队列：
_popupQueue.Clear();
```

---

## 配方 3：核心玩法高频对象池、逻辑定时器与悔步撤回

高频战斗实体（子弹、怪物、合成棋子、飘字）**严禁**走 VContainer 注入：

```csharp
// 1. 进入关卡时按 2.5 ms/帧自动分帧预热，防止小游戏首波刷怪掉帧：
await _pool.PrewarmAsync("Gameplay/EnemySlime", count: 24, cancellationToken);

// 2. 战斗热循环中零异步开销同步取出并显式初始化：
if (_pool.TrySpawn("Gameplay/EnemySlime", spawnPos, Quaternion.identity, arenaRoot, out var go))
{
    go.GetComponent<EnemySlime>().Init(hp: 50, onDead: _pool.Despawn);
}

// 3. 技能冷却与 Buff 计时使用 ITimerService（零 UniTask 状态机分配，自动跟随 Time.timeScale 暂停）：
var buffTimer = _timers.Schedule(durationSeconds: 5f, onComplete: EndFrenzyBuff, unscaled: false);

// 4. 退出战斗状态时一键回收闲置池实例，释放小游戏内存：
_pool.TrimInactive();
```

---

## 配方 4：策划配置表导表管线 + 云控（A/B 实验）动态覆盖

1. 策划在 `Sources/ConfigSource/` 维护 Excel / Luban / JSON 源表（严禁把 `.xlsx` 放进 `Assets/`）。
2. 运行导表脚本生成强类型 C# Schema 至 `Assets/Game/Core/Configs/Generated/`，导出数据至 `Assets/Game/Data/Configs/Tables/`。
3. 执行 **`Game -> Refresh Config Manifest`** 绑定引用，在 `GameConfigBootStep`（`Order = BootOrder.Config - 1`）注册解析器。
4. 关键调优参数叠加 `IRemoteConfigService`，无需发版即可线上做 A/B 测试：

```csharp
var baseHp = _configs.Get<LevelConfigTable>().GetLevel(level).bossHp;
var difficultyMul = _remoteConfig.GetFloat("ab.boss_hp_multiplier", defaultValue: 1.0f);
var finalHp = Mathf.RoundToInt(baseHp * difficultyMul);
```

---

## 配方 5：线上存档结构平滑升级（`SaveableModel.Migrate`）

已上线游戏**严禁修改已有 `SaveKey`**（会导致老玩家存档丢失）。新增或调整字段时，递增 DTO 的 `version` 并在 `Migrate` 中原地升级：

```csharp
[Serializable]
public sealed class HeroSaveDto
{
    public int version = 2;
    public int powerLevel = 1;      // v1 已有字段
    public int critRateLevel = 1;   // v2 新增暴击等级字段
}

protected override void Migrate(HeroSaveDto data)
{
    if (data.version < 2)
    {
        // 老玩家按旧攻击等级折算初始暴击等级：
        data.critRateLevel = Math.Max(1, data.powerLevel / 2);
        data.version = 2;
        MarkDirty();
    }
}
```
