# 在新游戏中实现计分界面

[English](FEATURE_COOKBOOK.md)

在**已初始化的游戏主工程**中制作计分界面。无论是否启用配表，都可以完成本练习。分数从 0 开始，每次点击增加 1 分。关闭窗口再打开时，分数保持不变。游戏作用域结束后，分数清零。本练习无需经济、商店或网络服务。

在 `Assets/Game/Features/Score/Scripts/` 下创建以下三个文件，沿用 `Game.Features` 程序集及其对 `HCGF.UI`、`UniTask`、`R3.Unity`、`UnityEngine.UI` 的引用。契约检查会把前三段代码一起编译。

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

加分规则归服务。用纯 C# 测试连续两次调用后分数为 2，另一实例初始为 0，无需创建 GameObject。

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

输入只绑定一次。若多个来源能改分数，让模型公开 R3 只读投影，在 `OnOpenAsync` 中订阅并调用 `AddTo(OpenBindings)`。异步操作前保存 `var token = OpenToken`，更新视图前再次检查，防止旧请求写入重新打开的窗口。

## 4. 让本地资源服务找到预制体

1. 创建 `Assets/Game/Features/Score/Prefabs/Score.prefab`。根节点铺满父级，挂 RectTransform、Canvas、GraphicRaycaster、CanvasGroup 和 ScoreView。把 Text 和 Button 放进挂有 SafeAreaFitter 的子节点，绑定字体、两个序列化字段及可接收射线的按钮图形。沿用现有 UI 根节点和 EventSystem。
2. 在 `GameLifetimeScope` 增加 `[SerializeField] private GameObject scorePrefab;`，在 Boot 场景中拖入预制体。保留原有启动界面工厂和配置解析器。
3. 给 `LocalAssets` 增加下方方法。在 `RegisterCustomAssetBackend` 中，给原来的 `new LocalAssets(...)` 表达式追加 `.WithScore(scorePrefab)`。预制体由 Boot 场景序列化引用，释放服务时仍只销毁动态创建的启动对象。

```csharp
public LocalAssets WithScore(GameObject prefab)
{
    if (!prefab) throw new InvalidOperationException("Assign Score on GameLifetimeScope");
    _prefabs.Add("UI/Score", prefab);
    return this;
}
```

4. 在 `LocalAssets.LoadAsync<T>` **检查取消之后、限定启动地址的判断之前**插入下面的分支。现有 `IsLocationValid` 已查询 `_prefabs`。仅注册窗口无法让加载器找到资源。

```csharp
if (IsInitialized && !_disposed && location == "UI/Score" &&
    typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var score))
    return UniTask.FromResult(new AssetLease<T>(score as T, Borrowed.Instance));
```

## 5. 注册、打开并测试计分界面

在作用域和入口文件中导入 `Game.Features.Score`。保留 `ConfigureGame` 中的 `InstallSelection(builder)` 和原有入口注册。在首次解析窗口前加入以下代码。

```csharp
builder.Register<SessionScore>(Lifetime.Singleton);
builder.RegisterWindow<ScorePresenter>(new UIWindowConfig("UI/Score", UILayer.Screen)
    { Fullscreen = true, CloseOnBack = false });
```

若计分页就是首屏，把 `GameEntry.OnBootCompletedAsync` 的启动窗口调用替换成 `await _ui.OpenAsync<ScorePresenter>(ct);`。停用原首屏时移除不再使用的 StartupMessage 依赖。只保留一个 `IGameEntry`。需要参数的窗口使用 `Presenter<TView,TArgs>` 和 `OpenAsync<TPresenter,TArgs>(args, ct)`。

在游戏副本修改 [StarterPlayTests](../Assets/Game/Tests/PlayMode/StarterPlayTests.cs)。保留两次 Boot 加载和等待关闭的逻辑。等待 `IsOpen<ScorePresenter>()`，查找 ScoreView，断言初始为 0，触发两次点击后为 2。通过 IUIService 关闭再打开，点击一次应为 3。第二次启动应为 0。分别测试漏绑预制体和错误 View 类型。在目标配置上执行资产检查。

## 6. 按业务需求扩展

- 保存最高分时，用 `RegisterSaveable` 注册 `SaveableModel<T>`，指定唯一 SaveKey，读档完成后通过 `Mutate` 修改 DTO。若涉及领奖，在同一批次准备领取标记、进度和奖励。见[持久化设计](ARCHITECTURE.zh-CN.md)。
- 完整游戏可参考[示例装配](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs)和[结算界面](../Samples/Assets/Game/Features/Result/Scripts/ResultPopupPresenter.cs)。导航接口放入 Game.Core，其他功能通过结构体事件观察已经提交的结果。
