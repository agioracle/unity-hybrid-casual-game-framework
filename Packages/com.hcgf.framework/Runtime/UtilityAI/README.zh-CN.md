# HCGF.UtilityAI

[English](README.md)

零 GC 分配的效用 AI（Utility AI）决策器，用于根据多维评分因子为每个角色选择并驱动当前行为。纯 C# 实现，不依赖 Unity 引擎和依赖注入容器。

| | |
|---|---|
| 程序集 | `HCGF.UtilityAI`（命名空间 `HCGF.UtilityAI`） |
| 依赖 | 无（`noEngineReferences: true`） |
| 接入方式 | 在业务程序集的 `.asmdef` 中引用 `HCGF.UtilityAI` |

## 适用场景

当 AI 角色需要根据连续的世界状态（距离、血量、冷却时间等）在多个竞争动作（待机、巡逻、追击、逃跑、攻击）之间择优时使用 `HCGF.UtilityAI`。如果状态切换由明确事件驱动，优先使用状态机（`HCGF.Core.FSM`）。

## 配置

在玩法程序集的 `.asmdef` 的 `references` 中添加 `"HCGF.UtilityAI"`。无需 VContainer 注册或 `FrameworkLifetimeScope` 配置。为每个 AI 角色独立创建一套动作实例和 `UtilityReasoner<T>`。

## 用法

| 类型 | 用途 |
|---|---|
| `IConsideration<T>` | 对感知快照（`in T`）打分，范围 `[0, 1]`。 |
| `FixedConsideration<T>` | 返回固定分数，构造时校验分数在 `[0, 1]` 内。 |
| `CurveConsideration<T>` | 从 `T` 读取 `float`，按 `[min, max]` 归一化并钳制到 `[0, 1]` 后通过响应曲线求值。 |
| `IUtilityAction<T>` | 行为契约，包含 `Evaluate`、`Enter`、`Tick` 和 `Exit`。 |
| `UtilityActionBase<T>` | 将一个或多个 `IConsideration<T>` 的分数（各自上限为 `1`）相乘；遇到 `<= 0`、`NaN` 或 `Infinity` 时短路返回 `0`。 |
| `UtilityReasoner<T>` | 评估动作、维护 `Current`，并通过 `Decide`、`Tick`、`TrySelect` 和 `Stop` 驱动切换。 |

```csharp
using HCGF.UtilityAI;

public sealed class MoveChoice : UtilityActionBase<float>
{
    public int Steps { get; private set; }
    public MoveChoice(IConsideration<float> weight) : base(weight) { }
    public override void Tick(float deltaTime) => Steps++;

    public static int Example()
    {
        var idle = new MoveChoice(new FixedConsideration<float>(0.2f));
        var chase = new MoveChoice(new CurveConsideration<float>(d => d, 0f, 20f, t => t));
        var brain = new UtilityReasoner<float>(idle, chase);
        brain.Decide(12f);    // chase 得分 0.6 胜出
        brain.Tick(0.02f);
        brain.Stop();
        return chase.Steps;   // 返回 1
    }
}
```

- `TrySelect(in perception, out best, out score)` 仅查询最优动作而不修改 `Current`。同分时按注册顺序优先；遇到满分 `1` 时立即短路结束选择。
- `Decide(in perception)` 按引用同一性比较新旧胜者。胜者变化时先调用 `Stop()`（`Exit`）再调用 `next.Enter()`；若所有动作得分均不大于 `0`，则停止 `Current`。
- 建议在较低频的决策节拍（如每 `0.2s`，并错开不同角色的首帧决策）调用 `Decide`，在模拟步进中调用 `Tick(deltaTime)`。

## 规则

- 每个角色必须拥有独立的动作实例和 `UtilityReasoner<T>`，因为动作持有 `Enter`/`Tick`/`Exit` 状态。
- 保持 `Evaluate` 和 `IConsideration<T>.Score` 无副作用，因为因子计算遇 `0` 短路、动作选择遇 `1` 短路。
- `UtilityActionBase<T>` 至少需要一个非空因子；`FixedConsideration<T>` 分数必须在 `[0, 1]` 内；`CurveConsideration<T>` 的 `max - min` 必须为有限正数。
- 为每个角色缓存曲线委托（如 `AnimationCurve.Evaluate`），以保证 `Decide` 和 `Tick` 零堆分配。
- 在 `Enter` 中消耗资源前再次校验前置条件，异常抛出前释放已获取的资源；`Enter` 抛出异常时 `Current` 保持 `null`，后续 `Decide` 可重试。
- 回溯预览期间暂停 `Decide` 和 `Tick`，恢复时刷新感知；角色回收到对象池前先调用 `Stop()`。

## 测试

- 实现代码：[UtilityReasoner.cs](UtilityReasoner.cs)
- 单元测试：[UtilityAITests.cs](../../Tests/UtilityAI/UtilityAITests.cs)（覆盖 `Enter` 失败重试、同分优先级、零分/NaN 淘汰及零 GC 分配）。
- 在仓库根目录执行 `python3 Tools/verification/verify_combinations.py --case utility-ai` 可验证独立编译。
- 可运行示例见 `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs`。
