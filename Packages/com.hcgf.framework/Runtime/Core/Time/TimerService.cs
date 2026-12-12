using System;
using System.Collections.Generic;
using UnityEngine;
using VContainer.Unity;

namespace HCGF.Core
{
    public readonly struct TimerHandle : IEquatable<TimerHandle>
    {
        internal readonly int Id;
        internal TimerHandle(int id) => Id = id;
        public bool IsValid => Id > 0;
        public bool Equals(TimerHandle other) => Id == other.Id;
        public override bool Equals(object obj) => obj is TimerHandle other && Equals(other);
        public override int GetHashCode() => Id;
    }

    /// <summary>
    /// Centralized, allocation-lean logical timer scheduler (alternative to spawning many UniTask.Delay state machines
    /// for combat cooldowns, buffs, or UI countdowns). Supports both TimeScale-aware and unscaled timers.
    /// </summary>
    public interface ITimerService
    {
        TimerHandle Schedule(float delaySeconds, Action onComplete, bool unscaled = false);
        TimerHandle ScheduleRepeating(float intervalSeconds, Action onTick, bool unscaled = false);
        void Cancel(TimerHandle handle);
        void CancelAll();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class TimerService : ITimerService, ITickable, IDisposable
    {
        private readonly List<TimerEntry> _entries = new List<TimerEntry>(32);
        private int _nextId = 1;
        private int _stepDepth;

        public TimerHandle Schedule(float delaySeconds, Action onComplete, bool unscaled = false)
        {
            if (onComplete == null) throw new ArgumentNullException(nameof(onComplete));
            var handle = new TimerHandle(_nextId++);
            _entries.Add(new TimerEntry
            {
                Id = handle.Id,
                Remaining = Mathf.Max(0f, delaySeconds),
                Interval = 0f,
                Repeating = false,
                Unscaled = unscaled,
                Callback = onComplete,
            });
            return handle;
        }

        public TimerHandle ScheduleRepeating(float intervalSeconds, Action onTick, bool unscaled = false)
        {
            if (onTick == null) throw new ArgumentNullException(nameof(onTick));
            var interval = Mathf.Max(0.001f, intervalSeconds);
            var handle = new TimerHandle(_nextId++);
            _entries.Add(new TimerEntry
            {
                Id = handle.Id,
                Remaining = interval,
                Interval = interval,
                Repeating = true,
                Unscaled = unscaled,
                Callback = onTick,
            });
            return handle;
        }

        public void Cancel(TimerHandle handle)
        {
            if (!handle.IsValid) return;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Id != handle.Id) continue;
                var entry = _entries[i];
                entry.Cancelled = true;
                entry.Callback = null;
                _entries[i] = entry;
                return;
            }
        }

        public void CancelAll()
        {
            if (_stepDepth > 0)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    entry.Cancelled = true;
                    entry.Callback = null;
                    _entries[i] = entry;
                }
                return;
            }

            _entries.Clear();
        }

        public void Tick() => Step(Time.deltaTime, Time.unscaledDeltaTime);

        /// <summary>Deterministic stepping entry point (also directly usable in EditMode unit tests).</summary>
        public void Step(float scaledDelta, float unscaledDelta)
        {
            // Snapshot count so timers scheduled inside callbacks start on the next Step; defer removal until _stepDepth == 0.
            var count = _entries.Count;
            var anyDead = false;

            _stepDepth++;
            try
            {
                for (var i = 0; i < count && i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    if (entry.Cancelled)
                    {
                        anyDead = true;
                        continue;
                    }

                    entry.Remaining -= entry.Unscaled ? unscaledDelta : scaledDelta;
                    if (entry.Remaining <= 0f)
                    {
                        var cb = entry.Callback;
                        if (entry.Repeating)
                        {
                            // Preserve fractional remainder for steady cadence, but clamp after large hitches to avoid burst ticks.
                            entry.Remaining += entry.Interval;
                            if (entry.Remaining < 0f) entry.Remaining = entry.Interval;
                        }
                        else
                        {
                            entry.Cancelled = true;
                            entry.Callback = null;
                            anyDead = true;
                        }

                        _entries[i] = entry;
                        try
                        {
                            cb?.Invoke();
                        }
                        catch (Exception e)
                        {
                            Log.Exception(e);
                        }
                    }
                    else
                    {
                        _entries[i] = entry;
                    }
                }
            }
            finally
            {
                _stepDepth--;
                if (_stepDepth == 0 && (anyDead || HasCancelledEntries()))
                {
                    // Stable compaction includes timers added by callbacks without stepping them.
                    var write = 0;
                    for (var read = 0; read < _entries.Count; read++)
                    {
                        if (_entries[read].Cancelled) continue;
                        if (write != read) _entries[write] = _entries[read];
                        write++;
                    }
                    _entries.RemoveRange(write, _entries.Count - write);
                }
            }
        }

        public void Dispose() => CancelAll();

        private bool HasCancelledEntries()
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Cancelled) return true;
            }
            return false;
        }

        private struct TimerEntry
        {
            public int Id;
            public float Remaining;
            public float Interval;
            public bool Repeating;
            public bool Unscaled;
            public bool Cancelled;
            public Action Callback;
        }
    }
}
