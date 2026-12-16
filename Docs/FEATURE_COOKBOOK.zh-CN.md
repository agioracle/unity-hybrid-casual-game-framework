# HCGF 业务研发实战手册（Cookbook）

[English](FEATURE_COOKBOOK.md) | 简体中文

本手册汇总混合休闲游戏研发最高频的 **5 个端到端标准代码配方（Copy-Pasteable Recipes）**。所有配方均严格遵循 [AGENTS.md](../AGENTS.md) 规范（IL2CPP 构造函数防裁剪、同级 Feature 零互引、热路径零 GC 与反过度工程）。

---

## 配方 1：从零新增一个独立可插拔的业务特性（以幸运转盘 `SpinWheel` 为例）

目标：在 `Assets/Game/Features/SpinWheel/` 下新增转盘系统，并从大厅 `HomePresenter` 打开它，同时保证删除 `SpinWheel/` 目录时大厅无需大改且同级零直接引用。

在仓库运行 `python3 Tools/create_sample.py levels com.example.wheel ../Wheel --module wheel`. 生成器会在新工程中加入下方脚本、独立的大厅按钮和测试，原商店保留。打开新工程的 Boot，选择 **HCGF → Starter → Create Spin Wheel Prefab** 并保存场景。再次执行只会选中已有资源。点击 Play 后在大厅点击 SPIN WHEEL。需要手动接入现有完整游戏时，再按以下步骤操作。

### 第 1 步：在 `Assets/Game/Core/` 下沉跨特性契约（`Game.Core`）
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
*（同时在 `IGameFlowNavigator` 中增加 `UniTask OpenSpinWheelAsync(CancellationToken ct = default);`，并在唯一装配入口 `Game.Bootstrap.GameFlowNavigator` 中调用 `_ui.OpenAsync<SpinWheelPopupPresenter>(ct).AsUniTask()`。）*

### 第 2 步：编写持久化 Model 与直观 Domain Service（`Features/SpinWheel/Scripts/SpinWheelFeature.cs`）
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

        public override string SaveKey => "game.spin_wheel"; // 必须全局唯一！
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

        // 必加：防止小游戏 WebGL High Stripping 裁掉有参构造函数！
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

### 第 3 步：编写被动 `ViewBase` 与 `Presenter`（`Features/SpinWheel/Scripts/SpinWheelPopupView.cs`）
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
在文件顶部添加 `using Game.Features.SpinWheel;`。在 `ConfigureGame` 的完整游戏路径中加入以下代码。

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

### 第 5 步　保存并重开窗口

给根节点挂上同名的 `SpinWheelPopupView` 脚本。在安全区内创建一个 Text 和三个 Button，拖入对应字段。保存为 `SpinWheelPopupView.prefab`。打开 Boot 场景，选中 Project 中的 Prefab，执行 **HCGF → Starter → Bind Selected Prefab**，再执行 **Check Prefabs**，保存场景。若有漏绑，双击 Console 中的提示，修正字段再检查。正式切换 YooAsset 时沿用 `UI/SpinWheelPopupView`。

首次练习可暂时把 `HomePresenter` 商店按钮回调中的 `_navigator.OpenShopAsync(OpenToken)` 换成 `_navigator.OpenSpinWheelAsync(OpenToken)`，保留 `.Forget()`。首次打开有 3 次机会，点击一次后关闭再打开，应剩 2 次且只增加 150 金币。本地提交未决时等待原回执。关窗只取消观察，重开从已提交的模型读取次数。用 `python3 Tools/verify_starters.py --case cookbook` 在新工程中验证整条路径。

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
if (_pool.TryRent("Gameplay/EnemySlime", spawnPos, Quaternion.identity, arenaRoot, out var rental))
{
    rental.Instance.GetComponent<EnemySlime>().Init(hp: 50, rental: rental);
    // EnemySlime 为每次操作捕获固定 rental，结束时调用 rental.TryReturn()。
}

// 3. 技能冷却与 Buff 计时使用 ITimerService（零 UniTask 状态机分配，自动跟随 Time.timeScale 暂停）：
var buffTimer = _timers.Schedule(durationSeconds: 5f, onComplete: EndFrenzyBuff, unscaled: false);

// 4. 退出战斗状态时一键回收闲置池实例，释放小游戏内存：
_pool.TrimInactive();
```

---

## 配方 4：策划配置表导表管线 + 云控（A/B 实验）动态覆盖

[配置表与本地化使用指南](CONFIG_PIPELINE.zh-CN.md)

1. 策划在 `Sources/ConfigSource/` 维护 全游戏统一的 JSON 或 Excel 源表（严禁把 `.xlsx` 放进 `Assets/`）。
2. 在 `Sources/ConfigSource/JSON/schema.json` 或 Excel 工作簿中定义字段和绑定。导出时自动生成 DTO、表数据及 `ConfigManifest.asset`，保留既有 Unity GUID。禁止手改生成结果；查询/玩法策略放在 `Core/Configs/GameConfigQueries.cs` 的 partial 类中。
3. 用 **HCGF → Config → Export Configs** 导出并核对 Unity 引用，命令行可运行 `python3 Sources/ConfigSource/export_configs.py`。只读检查用 **Validate Configs**，CI 使用 `python3 Sources/ConfigSource/export_configs.py --check`。新建模块化工程自动生成表注册代码，Classic Levels 示例仍需在 `GameConfigBootStep` 显式注册新表。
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
    }
}
```

## 快照存档迁移

存档服务现需已就绪玩家会话与确认持久化的快照存储。关联领取/奖励须使用脱离实时模型的 SaveBatch 并检查提交三态；旧的原始 KV 云适配器会被拒绝。进度重置保留商业及恢复记录。恢复、导入水位和测试存储隔离见 [Save 模块](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。关联业务必须通过当前领域入口提交，不使用分离的领奖/发奖回调。
