# HCGF.UtilityAI

[English](README.md) | 简体中文

在使用方 asmdef 中添加 `HCGF.UtilityAI`。该程序集使用纯 C#，无需 DI 注册。每个代理持有自己的动作和决策器，感知数据由游戏读取一次后传入。移动、动画、库存均由动作自行适配。

## 示例：选择待机或追逐

```csharp
using HCGF.UtilityAI;

public sealed class MoveChoice : UtilityActionBase<float>
{
    public int Steps { get; private set; }
    public MoveChoice(IConsideration<float> weight) : base(weight) { }
    public override void Tick(float dt) => Steps++;

    public static int Example()
    {
        var idle = new MoveChoice(new FixedConsideration<float>(0.2f));
        var chase = new MoveChoice(new CurveConsideration<float>(d => d, 0, 20, t => t));
        var brain = new UtilityReasoner<float>(idle, chase);
        brain.Decide(12f);
        brain.Tick(0.02f);
        brain.Stop();
        return chase.Steps;
    }
}
```

距离为 12 时，追逐得分 0.6，示例返回 1。距离为 4 时同分，先注册的待机胜出。实际游戏可每 0.2 秒决策一次，每个模拟步调用 Tick。多个代理可错开首次决策。

## 评分与生命周期

- 固定分必须在 [0,1] 内。曲线将原始值按有限正跨度归一化并限制到 [0,1]，再交给曲线函数。可在游戏层传入缓存的 AnimationCurve.Evaluate 委托。
- UtilityActionBase 至少需要一个因子。每项上限为 1，乘积遇零即停。非正值、NaN 或无穷值使本动作失效。评分应无副作用，首个满分可提前结束选择。
- TrySelect 只查询，未命中时返回 false、null 和 0。Decide 按对象引用切换，先 Exit 后 Enter，同一动作连续胜出时仅继续 Tick。全零会停止当前动作。一次性消费放在 Enter，执行前重新校验条件。
- 回溯预览时暂停 Decide 和 Tick，恢复时刷新感知。Stop 会退出动作，下一次选中会再次 Enter。回池前调用 Stop。生命周期回调应避免重入和抛异常。Enter 成功后才设置 Current。失败时异常向上传递，Current 保持为空，后续 Decide 可重试。Enter 负责清理初始化期间已取得的资源。

## 验证

参见 [实现](UtilityReasoner.cs) 和 [测试](../../Tests/UtilityAI/UtilityAITests.cs)。在 HCGF 仓库根目录运行 `python3 Tools/verification/verify_combinations.py --case utility-ai` 验证单独裁剪。游戏示例位于 `Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs`。
