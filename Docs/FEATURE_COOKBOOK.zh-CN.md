# 功能实战：实现计分界面

[English](FEATURE_COOKBOOK.md)

本教程在**已初始化的游戏主工程**中从零实现一个完整的计分界面（无论是否启用配表均可完成）。分数从 `0` 开始，每次点击加 `1`，关闭再打开窗口后保留分数，游戏作用域结束时清零。无需启用经济、商店或网络模块。

在 `Assets/Game/Features/Score/Scripts/` 下创建前三个脚本，归属 `Game.Features` 程序集（保持其对 `HCGF.UI`、`UniTask`、`R3.Unity` 和 `UnityEngine.UI` 的引用）。`Tools/verification/verify_contracts.py` 会将下方前三段 C# 代码组合起来对照 `Game.Features` 编译校验。

## 1. 领域服务（`SessionScore.cs`）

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

将业务规则放在纯 C# 服务中，无需创建 GameObject 即可编写单元测试（例如验证连续调用两次 `AddPoint()` 后为 `2`，新实例初始为 `0`）。

## 2. 被动视图（`ScoreView.cs`）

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

`ScoreView` 仅持有序列化 UI 引用与渲染方法，不进行 DI 注入，也不含游戏逻辑。

## 3. 展示器（`ScorePresenter.cs`）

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

Presenter 关键规则：

- 在 `OnBind()` 中使用 `AddTo(Bindings)` 一次性绑定界面输入（随 Presenter 销毁释放）。
- 若存在外部来源修改分数，请在模型/服务上暴露只读的 R3 `ReadOnlyReactiveProperty<int>`，并在 `OnOpenAsync` 中订阅且调用 `AddTo(OpenBindings)`（窗口关闭时自动清空）。
- 在回调中执行异步等待前，先捕获 `var token = OpenToken`，操作 `View` 前再次检查 `token.IsCancellationRequested`，防止旧请求写入重新打开的窗口。

## 4. 制作预制体并接入 `LocalAssets`

1. 创建 `Assets/Game/Features/Score/Prefabs/Score.prefab`：
   - 根节点：全屏拉伸 `RectTransform`、`Canvas`、`GraphicRaycaster`、`CanvasGroup` 和 `ScoreView`。
   - 子节点：挂载 `SafeAreaFitter`，其下放置 `Text` 与带可接收射线图形的 `Button`。
   - 指定字体并绑定 `ScoreView` 的 `valueLabel` 与 `addButton`。沿用框架提供的 `UIRoot` 与 `EventSystem`。
2. 在 `Assets/Game/Bootstrap/GameLifetimeScope.cs` 中添加 `[SerializeField] private GameObject scorePrefab;`，并在 `Assets/Game/Scenes/Boot.unity` 场景中拖入 `Score.prefab`。保留原有的启动界面工厂与配表解析器。
3. 在 `Assets/Game/Bootstrap/LocalAssets.cs` 中新增 `WithScore` 方法：

```csharp
public LocalAssets WithScore(GameObject prefab)
{
    if (!prefab) throw new InvalidOperationException("Assign Score on GameLifetimeScope");
    _prefabs.Add("UI/Score", prefab);
    return this;
}
```

4. 在 `GameLifetimeScope.RegisterCustomAssetBackend` 中，为现有的 `new LocalAssets(...)` 表达式追加 `.WithScore(scorePrefab)`。序列化预制体由 Boot 场景持有，因此 `LocalAssets.Dispose()` 仍只销毁动态生成的 `_generated`。
5. 在 `LocalAssets.LoadAsync<T>` 中，于 **`ct.ThrowIfCancellationRequested()` 之后、仅允许 `_screen` 的保护判断之前**插入以下分支（`IsLocationValid` 已自动查询 `_prefabs`）：

```csharp
if (IsInitialized && !_disposed && location == "UI/Score" &&
    typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var score))
    return UniTask.FromResult(new AssetLease<T>(score as T, Borrowed.Instance));
```

## 5. 注册、打开并验证

1. 在 `Assets/Game/Bootstrap/GameLifetimeScope.cs` 与 `Assets/Game/Bootstrap/GameEntry.cs` 中引入 `Game.Features.Score`。
2. 在 `GameLifetimeScope.ConfigureGame` 中保留 `InstallSelection(builder)` 与 `IGameEntry` 注册，并添加：

```csharp
builder.Register<SessionScore>(Lifetime.Singleton);
builder.RegisterWindow<ScorePresenter>(new UIWindowConfig("UI/Score", UILayer.Screen)
    { Fullscreen = true, CloseOnBack = false });
```

3. 在 `GameEntry.OnBootCompletedAsync` 的现有 `await _ui.OpenAsync<StartupPresenter, string>(...)` **之后**加一行 `await _ui.OpenAsync<ScorePresenter>(ct);`。保留 `StartupMessage` 和唯一的 `IGameEntry`。计分界面全屏覆盖启动界面，关闭后可返回启动界面。
4. 在 `Assets/Game/Tests/PlayMode/` 新建继承 `IsolatedGameTest` 的 `ScorePlayTests.cs`，参考 `StarterPlayTests.cs` 的两次 Boot 加载和等待 `ShutdownAsync()` 的写法。保留原测试文件不动，增装模块时工具会更新其中的服务断言。
   - 等待 `ui.IsOpen<ScorePresenter>()`，定位 `ScoreView`，断言初始为 `0`，触发两次 `AddButton.onClick` 后断言为 `2`。
   - 通过 `IUIService` 关闭并重新打开 `ScorePresenter`，点击一次后断言为 `3`。
   - 第二次 Boot 加载后断言分数重置为 `0`。
   - 补充未绑定 `scorePrefab` 与错误 `ViewBase` 类型的负向用例。
5. 运行 **HCGF → Validate Mini-Game Assets** 并修复全部错误。

## 6. 进一步扩展

- **持久化最高分：** 通过 `builder.RegisterSaveable<TModel>()` 注册带唯一 `SaveKey` 的 `SaveableModel<TData>`，读档后使用 `Mutate` 更新。涉及领取标记与奖励的关联变更时，在同一 `ISaveService.BeginBatch()` / `Commit(batch)` 批次内修改全部相关模型。详见[架构设计](ARCHITECTURE.zh-CN.md)。
- **扩展为多界面完整游戏：** 参考示例组合根 (`Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs`)与结算弹窗 Presenter (`Samples/Assets/Game/Features/Result/Scripts/ResultPopupPresenter.cs`)。将共享导航接口放入 `Game.Core`，跨功能模块通过 `IEventBus` 结构体事件观察已提交的结果。

## 结算奖励用例

Samples 窗口优先调用 `IResultAdConfirmation.ConfirmAdAsync` 校验玩家看到的倍率。旧实现仍可使用 `IResultRewardService.ClaimAdAsync(outcomeId, token)`。捕获 `OpenToken`，等待完成后检查窗口是否仍打开且结果未被替换。只有 `Completed` 刷新成功状态。`PendingRecovery` 保留原操作，禁止重新派发。`Rejected` 和 `Unavailable` 提示失败，`Cancelled` 不显示成功。

在所属功能内准备领取标志、金币和任务。由 `ShowRewardedAsync` 将它们和操作历史一起提交。回调只能编辑草稿，不能另开提交。放置采矿使用相同入口，传入采收 ID 和矿石增量。跨功能共享接口放在 `Game.Core`，由 Bootstrap 绑定。直接引用其他功能的具体实现会触发 `HCGF008`，同一程序集和不同的受检游戏程序集都适用。

### L1 · Samples 的调用方

本节只在 Samples 使用。新建游戏可直接进入 L2。调用 `var response = await ResultClick.Claim(service, outcomeId, token);` 后保留 `response.Result` 的原始回执和原因。只有窗口仍打开且结果 ID 未变时，才按 `response.Action` 更新界面。

下面的独立消费者将五种结果映射到界面动作。`recover` 表示保留原结果 ID 并等待领域服务恢复，禁止再次投放。`retry_later` 只允许在重新确认资格后由玩家重试。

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

### L2 · 给计分界面加一次性领取按钮

从源码 ZIP 创建 JSON 或无配置游戏，完成第 1–5 步。不需要 Samples。给 `Game.Features.asmdef` 增加 `HCGF.Save` 引用，在计分脚本目录创建 `ScoreReward.cs`。每份本地存档只领一次 10 枚金币，重置存档后可重新领取。固定 ID 代表这份礼物。领取标记与余额同批提交，不能在点击时生成新 ID。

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

在 `ScoreView` 类中添加以下成员。在安全区内新增 Button 和 Text，设置字体，把它们拖到 `claimButton` 和 `rewardLabel`。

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

替换 `ScorePresenter.cs`。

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

先故意不注册模型，运行 Boot。若控制台出现 `No such registration of type: Game.Features.Score.ScoreReward`，在 `GameLifetimeScope.ConfigureGame` 的 `InstallSelection(builder);` 后补上 `builder.RegisterSaveable<ScoreReward>();`。仅注册普通单例无法加载和提交模型。若提示 `Assign Score`，先检查场景的 prefab 引用。

重新运行后点两次领取，余额只从 0 到 10。关闭再打开窗口，退出再启动同一游戏和存档，仍为 10，按钮禁用。明确未写入时余额保持 0，可手动重试。写入不确定时按钮禁用，存档服务会自动重试原提交。确认后已打开的窗口立即刷新，关闭后不再订阅，重开从已确认模型刷新。这里的领取不涉及付费或服务端权益。

### L3 · 测试存储故障

在 `Assets/Game/Tests/PlayMode/` 新建 `ScoreRecoveryTests.cs`，复制以下完整代码。在 Test Runner 的 PlayMode 中运行 `LostAck`。本用例通过 `IsolatedGameTest` 安装测试存储，模拟已写入但未收到确认。恢复必须使用同一提交 ID。玩家存档保持不变。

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
