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

3. 若希望将计分界面作为首屏，将 `GameEntry.OnBootCompletedAsync` 中的 `OpenAsync` 调用替换为 `await _ui.OpenAsync<ScorePresenter>(ct);`，并移除不再使用的 `StartupMessage` 构造参数。全工程仅保留一个 `IGameEntry`。（需要传参的界面继承 `Presenter<TView, TArgs>`，并通过 `OpenAsync<TPresenter, TArgs>(args, ct)` 打开。）
4. 在游戏副本中更新 `Assets/Game/Tests/PlayMode/StarterPlayTests.cs`（保留两次 Boot 加载与 `await ShutdownAsync()`）：
   - 等待 `ui.IsOpen<ScorePresenter>()`，定位 `ScoreView`，断言初始为 `0`，触发两次 `AddButton.onClick` 后断言为 `2`。
   - 通过 `IUIService` 关闭并重新打开 `ScorePresenter`，点击一次后断言为 `3`。
   - 第二次 Boot 加载后断言分数重置为 `0`。
   - 补充未绑定 `scorePrefab` 与错误 `ViewBase` 类型的负向用例。
5. 运行 **HCGF → Validate Mini-Game Assets** 并修复全部错误。

## 6. 进一步扩展

- **持久化最高分：** 通过 `builder.RegisterSaveable<TModel>()` 注册带唯一 `SaveKey` 的 `SaveableModel<TData>`，读档后使用 `Mutate` 更新。涉及领取标记与奖励的关联变更时，在同一 `ISaveService.BeginBatch()` / `Commit(batch)` 批次内修改全部相关模型。详见[架构设计](ARCHITECTURE.zh-CN.md)。
- **扩展为多界面完整游戏：** 参考[示例组合根](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs)与[结算弹窗 Presenter](../Samples/Assets/Game/Features/Result/Scripts/ResultPopupPresenter.cs)。将共享导航接口放入 `Game.Core`，跨功能模块通过 `IEventBus` 结构体事件观察已提交的结果。
