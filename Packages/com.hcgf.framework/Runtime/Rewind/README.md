# HCGF.Rewind

[简体中文](README.zh-CN.md)

Reference `HCGF.Rewind` in the consumer asmdef. The timeline stores snapshots of an unmanaged frame type in a fixed array. The game controls sampling, preview and restoration.

## Return from step 2 to step 1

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
        return track.Commit(out int position) ? position : 20;
    }
}
```

The example returns 10. Commit keeps 0 and 10. Recording resumes at 10. Cancel keeps 20. If preview changed the scene, restore the original live state separately on cancellation.

## Timeline rules

1. Reserve at least two slots. `Reset` ends preview, keeps only the initial frame and increments `Branch`.
2. Call `Record` at the same phase of each fixed step, including idle steps. A full buffer overwrites its oldest frame. Recording during preview throws.
3. `Begin` requires two frames and no active preview. `Seek` uses an absolute offset from the newest frame at zero. It stops at the oldest frame. Negative offsets and calls outside preview throw.
4. `Cancel` only ends preview. At a positive offset, `Commit` returns the selected frame, discards later frames and increments `Branch`. Otherwise it ends preview and returns false with a default frame.

Allocate `ceil(seconds / fixedStep) + 1` slots. Five seconds at 50 Hz require 251 frames. At 64 bytes per frame, each track needs 16,064 bytes of payload. Rebuild the timeline if the step changes. Branch identifies a branch within one instance only. Check object generations across levels and pool reuse.

## Commands and physics

- During preview, block command writes. Pause related AI and timers. Keep Undo and Redo for position-only rewind only if position cannot affect command validity. If distance affects a hit, rewind both together or stop before crossing that hit.
- After a joint restore, clear both affected `CommandHistory` stacks. After a successful ordinary Undo or Redo, reset the joint timeline. During restoration, `LocalHistory.Seek` returns the selected frame without moving the cursor. Seal the timeline before settlement. Exclude saves, purchases, ad rewards and quest grants.
- Before taking control, capture pose, linear and angular velocity, interpolation, collision and kinematic flags. Check the landing position. Cancel on focus loss, pause or disable. If a start notification throws, `RewindExample` cancels preview, restores physics and propagates the exception. If cancellation also fails, `AggregateException` contains both errors.

See the [implementation](RewindTimeline.cs) and [tests](../../Tests/Rewind/RewindTests.cs). Run `python3 Tools/verification/verify_combinations.py --case rewind` from the framework root. Find `LocalHistory` and `RewindExample` in `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/`.
