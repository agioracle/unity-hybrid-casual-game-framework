# HCGF.UtilityAI

[English](README.md)

在使用方的 asmdef 中引用 `HCGF.UtilityAI`。这个 C# 库无需依赖注入。每个智能体使用独立的动作与决策器。每次决策只采集一次感知数据。移动、动画和库存由游戏动作控制。

## 在待机与追逐之间选择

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

距离为 12 时，追逐得分为 0.6，示例返回 1。距离为 4 时，两者同分，先注册的待机动作胜出。游戏可以每 0.2 秒决策一次，每个模拟步都执行更新。错开各智能体首次决策的时间。

## 评分与选择动作

1. 固定分值须在 [0, 1] 内。使用有限的正区间归一化。曲线求值前将归一化输入限制在 [0, 1]。在游戏代码中缓存 `AnimationCurve.Evaluate` 等委托。
2. `UtilityActionBase` 至少需要一个因子。每项得分上限为 1，逐项相乘，乘积为零时停止。非正数或非有限数会使动作失去资格。评分不得产生副作用，因为选择过程可能在首个满分时结束。
3. `TrySelect` 只查询动作。没有候选动作胜出时，返回 false、null 和 0。`Decide` 比较对象身份。胜出动作变化时，先调用 `Exit` 再调用 `Enter`。同一动作连续胜出时保持运行。全部为零时停止当前动作。

## 处理中断

- 在 `Enter` 中再次检查条件，资源只消耗一次。避免抛出异常或递归调用生命周期方法。进入成功后，`Current` 才指向新动作。失败时向调用方传递异常，`Current` 保持为 null。`Decide` 可以稍后重试。`Enter` 必须释放失败前已获取的资源。
- 回退预览期间暂停 `Decide` 和 `Tick`。恢复时重新采集感知数据。将智能体归还对象池前调用 `Stop`，退出当前动作，使下次选中时可以重新进入。

参阅[实现](UtilityReasoner.cs)和[测试](../../Tests/UtilityAI/UtilityAITests.cs)。在框架根目录运行 `python3 Tools/verification/verify_combinations.py --case utility-ai`。示例位于 `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs`。
