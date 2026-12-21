# HCGF.UtilityAI

[简体中文](README.zh-CN.md)

Zero-allocation utility AI reasoner for choosing and ticking one active behavior per agent from scored considerations. Built as pure C# with no Unity engine or DI dependency.

| | |
|---|---|
| Assembly | `HCGF.UtilityAI` (namespace `HCGF.UtilityAI`) |
| Depends on | None (`noEngineReferences: true`) |
| Installed by | Reference `HCGF.UtilityAI` in the consumer `.asmdef` |

## When to use

Use `HCGF.UtilityAI` when an AI agent picks among competing actions (idle, patrol, chase, flee, attack) based on continuous world state such as distance, health, or cooldowns. Use a state machine (`HCGF.Core.FSM`) instead when transitions are explicit and event-driven.

## Setup

Add `"HCGF.UtilityAI"` to the `references` array in your gameplay `.asmdef`. No VContainer registration or `FrameworkLifetimeScope` setup is required. Create one `UtilityReasoner<T>` and one set of action instances per agent.

## Usage

| Type | Purpose |
|---|---|
| `IConsideration<T>` | Scores a perception snapshot (`in T`) in `[0, 1]`. |
| `FixedConsideration<T>` | Returns a constant score validated to `[0, 1]`. |
| `CurveConsideration<T>` | Reads a `float` from `T`, normalizes `[min, max]` to `[0, 1]`, and evaluates a response curve. |
| `IUtilityAction<T>` | Action contract with `Evaluate`, `Enter`, `Tick`, and `Exit`. |
| `UtilityActionBase<T>` | Multiplies one or more `IConsideration<T>` factors (each capped at `1`), short-circuiting on `<= 0`, `NaN`, or `Infinity`. |
| `UtilityReasoner<T>` | Evaluates actions, tracks `Current`, and transitions via `Decide`, `Tick`, `TrySelect`, and `Stop`. |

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
        brain.Decide(12f);    // chase scores 0.6 and wins
        brain.Tick(0.02f);
        brain.Stop();
        return chase.Steps;   // returns 1
    }
}
```

- `TrySelect(in perception, out best, out score)` queries actions without changing `Current`. Ties keep the earlier registered action; selection stops early on a score of `1`.
- `Decide(in perception)` compares winners by reference identity. If the winner changes, it calls `Stop()` (`Exit`) before `next.Enter()`. If no action scores `> 0`, it stops `Current`.
- Evaluate on a slower decision clock (for example every `0.2s`, staggered across agents) and call `Tick(deltaTime)` on the simulation clock.

## Rules

- Give each agent its own actions and `UtilityReasoner<T>` instance; actions are stateful (`Enter`/`Tick`/`Exit`).
- Keep `Evaluate` and `IConsideration<T>.Score` side-effect-free because evaluation short-circuits on `0` and selection short-circuits on `1`.
- Supply at least one non-null factor to `UtilityActionBase<T>`, a score in `[0, 1]` to `FixedConsideration<T>`, and a finite positive `max - min` range to `CurveConsideration<T>`.
- Cache curve delegates (such as `AnimationCurve.Evaluate`) once per agent to keep `Decide` and `Tick` allocation-free.
- Re-check preconditions in `Enter` before consuming resources and clean up before throwing. If `Enter` throws, `Current` stays `null` and `Decide` can retry later.
- Pause `Decide` and `Tick` during rewind previews, refresh perception on resume, and call `Stop()` before returning an agent to an object pool.

## Tests

- Implementation: [UtilityReasoner.cs](UtilityReasoner.cs)
- Unit tests: [UtilityAITests.cs](../../Tests/UtilityAI/UtilityAITests.cs) (covers failed `Enter` retry, tie-breaking, zero/NaN disqualification, and zero GC allocation).
- From the repository root, verify standalone compilation with `python3 Tools/verification/verify_combinations.py --case utility-ai`.
- See `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs` for a playable example.
