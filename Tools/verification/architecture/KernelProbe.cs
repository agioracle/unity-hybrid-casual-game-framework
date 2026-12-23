using System;
using System.Text.Json;
using Game.Gameplay.Simulation;
using HCGF.Core;
using HCGF.Rewind;
using HCGF.UtilityAI;

internal static class KernelProbe
{
    private sealed class Move : UtilityActionBase<int>
    {
        public Move(float score) : base(new FixedConsideration<int>(score)) { }
    }

    private static void CheckClock(long amount, long anchor, long now, long next, long start, int seconds, bool changed)
    {
        var result = OfflineRegenClock.Evaluate(amount, 5, 10, anchor, now);
        if (result.NewAmount != next || result.NewAnchorUtc != start ||
            result.SecondsToNext != seconds || result.Changed != changed)
            throw new Exception($"Clock failed at {amount}/{anchor}/{now}");
    }

    private static void Replay()
    {
        var slow = new ForagerNeeds(2, 2f);
        if (slow.Hunger != 1f || !slow.TryEat(1f) || slow.Cooldown != 2f)
            throw new Exception("Long decision interval");
        slow.Tick(1f);
        if (slow.TryEat(1f)) throw new Exception("Early repeat");
        slow.Tick(1f);
        if (!slow.TryEat(1f) || slow.Food != 0) throw new Exception("Missing second meal");

        const float dt = 0.25f;
        var options = new JsonSerializerOptions { IncludeFields = true };
        var continuous = new ForagerNeeds(2, 1f);
        var resumed = continuous;
        const int checkpointTick = 3;
        var checkpoint = default(ForagerNeeds);
        var frames = new ForagerNeeds[12];
        for (var tick = 0; tick < frames.Length; tick++)
        {
            if (tick == checkpointTick)
            {
                var json = JsonSerializer.Serialize(resumed, options);
                checkpoint = resumed = JsonSerializer.Deserialize<ForagerNeeds>(json, options);
                if (checkpoint.Cooldown <= 0 || !checkpoint.Equals(continuous))
                    throw new Exception("Invalid cooldown checkpoint");
            }
            continuous.Tick(dt);
            resumed.Tick(dt);
            var before = continuous;
            var ate = continuous.TryEat(dt);
            if (ate != (tick == 0 || tick == 4) || resumed.TryEat(dt) != ate ||
                continuous.Food != (tick < 4 ? 1 : 0) ||
                (!ate && !continuous.Equals(before)) || !continuous.Equals(resumed))
                throw new Exception("Forager divergence at tick " + tick);
            frames[tick] = continuous;
        }
        if (Math.Abs(continuous.Hunger - 0.4275f) > 0.00001f) throw new Exception("Hunger");
        Console.WriteLine(JsonSerializer.Serialize(new { dt, checkpointTick, checkpoint, frames }, options));
    }

    public static void Main()
    {
        CheckClock(5, 123, 135, 5, 0, 0, true);
        CheckClock(5, 0, 135, 5, 0, 0, false);
        CheckClock(1, 0, 100, 1, 100, 10, true);
        CheckClock(1, 120, 100, 1, 100, 10, true);
        CheckClock(1, 100, 109, 1, 100, 1, false);
        CheckClock(1, 100, 110, 2, 110, 10, true);
        CheckClock(1, 100, 132, 4, 130, 8, true);
        CheckClock(1, 100, 150, 5, 0, 0, true);
        Replay();
        foreach (OperationStatus status in Enum.GetValues(typeof(OperationStatus)))
            if (new OperationResult(status).Succeeded != (status == OperationStatus.Completed))
                throw new Exception("Operation status " + status);

        var preferred = new Move(0.8f);
        var ai = new UtilityReasoner<int>(new Move(0.2f), preferred);
        ai.Decide(2);
        if (ai.Current != preferred) throw new Exception("Decision");

        var history = new RewindTimeline<int>(3);
        history.Reset(10);
        if (history.Begin()) throw new Exception("Empty rewind");
        history.Record(20);
        history.Record(30);
        if (!history.Begin() || history.Seek(20) != 10 || !history.Commit(out var frame)
            || frame != 10 || history.Count != 1)
            throw new Exception("Rewind boundary");
    }
}
