# HCGF.Rewind

English | [简体中文](README.zh-CN.md)

Reference `HCGF.Rewind` in the consumer asmdef. A fixed array stores local snapshots of an unmanaged frame type. The timeline returns data. The game owns sampling, control and restoration.

## Returning from step 2 to step 1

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

The example returns 10. Commit retains 0 and 10 and recording continues there. Cancel keeps 20. If preview changed the scene, restore its live starting state separately on cancellation.

## Timeline rules

| Operation | Behavior |
| --- | --- |
| Construction and Reset | Minimum capacity is two. Reset exits preview, retains only the supplied initial frame and increments Branch. |
| Record | Capture at the same phase of every fixed step, including idle steps. Full buffers overwrite the oldest frame. Recording during preview throws. |
| Begin and Seek | Begin requires two frames and no active preview. Seek takes an absolute offset from the newest frame at zero and clamps to the oldest frame. Negative offsets and seeking outside preview throw. |
| Cancel and Commit | Cancel only closes preview. At a positive offset Commit returns the selected frame, drops the future and increments Branch. Otherwise it exits preview and returns false with a default frame. |

Use `ceil(seconds / fixedStep) + 1` slots. Five seconds at 50 Hz require 251 frames, or 16,064 bytes of payload per track at 64 bytes per frame. Rebuild on step changes. Branch identifies branches within one instance only. Check object generations separately across levels or pool reuse.

## Commands and physics

- Block command writes and pause related AI and timers during preview. Preserve Undo and Redo for position rewind only when commands and their validity are independent of position. If range affects hit validity, rewind together or prevent crossing the hit.
- Clear both affected CommandHistory stacks after a successful joint restore. Reset the joint timeline after ordinary Undo or Redo succeeds. During restoration, LocalHistory.Seek returns the selected frame without moving the cursor. Seal before settlement. Exclude saves, purchases, ad rewards and quest grants.
- Capture pose, linear and angular velocity, interpolation, collision and kinematic flags before taking control. Validate the landing and cancel on focus loss, pause or disable. If a start notification throws, RewindExample cancels the preview, restores physics and propagates the exception. If cancellation also throws, both errors are reported in an AggregateException.

## Verification

See [implementation](RewindTimeline.cs) and [tests](../../Tests/Rewind/RewindTests.cs). Run `python3 Tools/verification/verify_combinations.py --case rewind` from the HCGF repository. LocalHistory and RewindExample live under `Assets/Game/Features/Gameplay/Scripts/Simulation/`.
