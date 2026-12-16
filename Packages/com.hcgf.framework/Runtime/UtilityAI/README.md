# HCGF.UtilityAI

English | [简体中文](README.zh-CN.md)

Reference `HCGF.UtilityAI` in the consumer asmdef. This pure C# assembly needs no DI registration. Give each agent its own actions and reasoner. Capture perception once per decision. Game actions own movement, animation and inventory.

## Choosing idle or chase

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

At distance 12, chase scores 0.6 and the example returns 1. At distance 4, idle wins the tie by registration order. A game can decide every 0.2 seconds and tick every simulation step. Stagger initial decisions across agents.

## Scoring and lifecycle

- Fixed scores must be in [0,1]. Curves normalize over a finite positive range, clamp input to [0,1] and invoke the curve function. Cache delegates such as AnimationCurve.Evaluate in game code.
- UtilityActionBase requires at least one factor. It caps each score at 1 and multiplies until zero. Nonpositive or nonfinite factors disqualify an action. Keep scoring pure. Selection can stop at the first perfect score.
- TrySelect only queries. No winner returns false, null and 0. Decide compares object identity and calls Exit before Enter on transitions. Repeated wins keep the same action active. All zero stops the current action. Recheck conditions in Enter before consuming resources once.
- Suspend Decide and Tick during rewind preview and refresh perception on resume. Stop exits the action, so the next selection can enter again. Stop before pooling. Avoid throwing or re-entering lifecycle callbacks. Current is assigned only after Enter succeeds. On failure the exception propagates, Current stays null and a later Decide can retry. Enter owns cleanup of partially acquired resources.

## Verification

See [implementation](UtilityReasoner.cs) and [tests](../../Tests/UtilityAI/UtilityAITests.cs). Run `python3 Tools/verification/verify_combinations.py --case utility-ai` in the HCGF repository for the standalone composition. The game example lives in `Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs`.
