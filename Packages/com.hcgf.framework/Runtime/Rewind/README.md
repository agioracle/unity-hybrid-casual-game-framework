# HCGF.Rewind

[简体中文](README.zh-CN.md)

Fixed-capacity ring-buffer timeline for recording and non-destructively rewinding `unmanaged` gameplay snapshots. Built as pure C# with zero per-frame allocations and no Unity engine dependency.

| | |
|---|---|
| Assembly | `HCGF.Rewind` (namespace `HCGF.Rewind`) |
| Depends on | None (`noEngineReferences: true`) |
| Installed by | Reference `HCGF.Rewind` in the consumer `.asmdef` |

## When to use

Use `HCGF.Rewind` for local time-rewind mechanics (undoing movement, physics poses, or fixed-step gameplay state) where the player scrubs backward to preview past frames before committing or cancelling. Never use it to roll back persistent saves, purchases, ad rewards, or quest grants.

## Setup

Add `"HCGF.Rewind"` to the `references` array in your gameplay `.asmdef`. Size the buffer with `ceil(seconds / fixedStep) + 1` (for example, 5 seconds at 50 Hz needs `251` slots). Rebuild the timeline if the fixed step changes.

## Usage

| Member on `RewindTimeline<TFrame>` | Purpose |
|---|---|
| `RewindTimeline(int capacity)` | Allocates a ring buffer (`capacity >= 2`) for `where TFrame : unmanaged`. |
| `Capacity`, `Count`, `IsPreviewing`, `Offset`, `Branch` | Buffer size, recorded frame count, preview state, steps back from latest (`0`), and monotonic branch counter. |
| `Reset(in TFrame initial)` | Ends preview, keeps only `initial` (`Count = 1`, `Offset = 0`), and increments `Branch`. |
| `Record(in TFrame frame)` | Appends a snapshot, overwriting the oldest frame when full. Throws during preview. |
| `Begin()` | Enters preview mode when not already previewing and `Count >= 2`. |
| `Seek(int stepsBack)` | Moves `Offset` to `min(stepsBack, Count - 1)` from the latest frame and returns that frame. Throws outside preview or when `stepsBack < 0`. |
| `Cancel()` | Ends preview (`IsPreviewing = false`, `Offset = 0`) without altering recorded history. |
| `Commit(out TFrame frame)` | If previewing at `Offset > 0`, discards future frames, increments `Branch`, exits preview, and outputs the committed frame; otherwise cancels and returns `false`. |

```csharp
using HCGF.Rewind;

public static class PositionHistory
{
    public static int Example()
    {
        var track = new RewindTimeline<int>(251);
        track.Reset(0);
        track.Record(10);
        track.Record(20);
        if (!track.Begin()) return 20;
        int preview = track.Seek(1);
        if (preview < 0)
        {
            track.Cancel();
            return 20;
        }
        return track.Commit(out int position) ? position : 20; // returns 10
    }
}
```

## Rules

- Call `Record` at the same phase of every fixed step, including idle steps, so `stepsBack` maps linearly to elapsed time.
- Restore the original live state yourself on `Cancel()` if previewing mutated scene transforms or physics bodies.
- Block command writes and pause related AI and timers while `IsPreviewing` is `true`.
- When combining rewind with `CommandHistory` for coupled gameplay rules, clear both undo/redo stacks after a joint `Commit`, and call `Reset` on the timeline after an ordinary Undo or Redo.
- Seal the timeline before level settlement. Cancel any active preview on focus loss, pause, or component disable.
- Treat `Branch` as an instance-local counter; check object/pool generations separately across levels or pool reuse.

## Tests

- Implementation: [RewindTimeline.cs](RewindTimeline.cs)
- Unit tests: [RewindTests.cs](../../Tests/Rewind/RewindTests.cs) (covers non-destructive preview, `Cancel`/`Commit`, buffer wrap-around, clamping, and zero GC allocation).
- From the repository root, verify standalone compilation with `python3 Tools/verification/verify_combinations.py --case rewind`.
- See `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/LocalHistory.cs` and `RewindExample.cs` for physics and `CommandHistory` integration.
