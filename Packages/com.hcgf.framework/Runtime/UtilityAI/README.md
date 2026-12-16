# HCGF.UtilityAI

[简体中文](README.zh-CN.md)

Reference `HCGF.UtilityAI` in the consumer asmdef. This C# library needs no dependency injection. Give each agent its own actions and reasoner. Capture perception once per decision. Game actions control movement, animation and inventory.

## Choose between idle and chase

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

At distance 12, chase scores 0.6 and the example returns 1. At distance 4, both scores match. Registration order gives idle priority. The game can decide every 0.2 seconds and tick every simulation step. Stagger the first decision across agents.

## Score and select actions

1. Keep fixed scores within [0, 1]. Use a finite positive range for normalization. The curve clamps the normalized input to [0, 1] before evaluation. Cache delegates such as `AnimationCurve.Evaluate` in game code.
2. `UtilityActionBase` needs at least one factor. It caps each score at 1 and multiplies the scores until the product reaches zero. A nonpositive or nonfinite factor disqualifies the action. Avoid side effects because selection can stop at the first perfect score.
3. `TrySelect` only queries the actions. If no action wins, it returns false, null and 0. `Decide` compares object identity. It calls `Exit` before `Enter` when the winner changes. Repeated wins keep the same action active. All-zero scores stop the current action.

## Handle interruptions

- Check conditions again in `Enter` before consuming resources once. Avoid exceptions and recursive lifecycle calls. `Current` changes to the new action only after entry succeeds. If entry fails, the exception propagates and `Current` remains null. `Decide` can retry later. `Enter` must release any resources it acquired before failure.
- Suspend `Decide` and `Tick` during rewind preview. Refresh perception on resume. Call `Stop` before returning the agent to a pool. It exits the current action so the next selection can enter again.

See the [implementation](UtilityReasoner.cs) and [tests](../../Tests/UtilityAI/UtilityAITests.cs). Run `python3 Tools/verification/verify_combinations.py --case utility-ai` from the framework root. The example is in `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs`.
