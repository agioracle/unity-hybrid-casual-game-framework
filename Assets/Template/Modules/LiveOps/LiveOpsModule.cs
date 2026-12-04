using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Save;
using HCGF.UI;
using R3;
using UnityEngine;

namespace HCGF.Template.LiveOps
{
    /// <summary>Timezone-aware daily boundary calculator (e.g. UTC+8 at 00:00 or 05:00 local time).</summary>
    public static class DayKeyUtility
    {
        public static long GetDayIndex(long utcNowSeconds, int utcOffsetHours = 0, int resetHourOfDay = 0)
        {
            var shifted = utcNowSeconds + (utcOffsetHours - resetHourOfDay) * 3600L;
            // Floor-divide so negative shifted timestamps (e.g. unit tests near epoch) still step cleanly per day.
            return shifted >= 0 ? shifted / 86400L : ((shifted + 1) / 86400L) - 1;
        }
    }

    // ============================================================================================
    // 1. Policy-Free Daily Check-In State Machine
    // ============================================================================================

    public readonly struct DailyCheckInClaimedEvent
    {
        /// <summary>1-based claimed day number (1..cycleDays).</summary>
        public readonly int DayNumber;
        public DailyCheckInClaimedEvent(int dayNumber) => DayNumber = dayNumber;
    }

    [Serializable]
    public sealed class CheckInSaveDto
    {
        public int version = 1;
        public int dayIndex;
        public long lastClaimDayKey = long.MinValue;
        public bool completed;
    }

    [Serializable]
    public sealed class CheckInSettings
    {
        public int cycleDays = 7;
        public bool loopAfterComplete = true;
        public int utcOffsetHours = 0;
        public int resetHourOfDay = 0;
        public string redDotPath = "Lobby/DailyCheckIn";
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DailyCheckInModel : SaveableModel<CheckInSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly IRedDotService _redDots;
        private readonly CheckInSettings _settings;
        private readonly IDisposable _resumeSub;

        private readonly ReactiveProperty<int> _currentDayIndex = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<bool> _isCompleted = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> _canClaim = new ReactiveProperty<bool>(false);
        private bool _loaded;

        [UnityEngine.Scripting.Preserve]
        public DailyCheckInModel(ITimeService time, IRedDotService redDots, CheckInSettings settings, IEventBus bus = null)
        {
            _time = time;
            _redDots = redDots;
            _settings = settings ?? new CheckInSettings();
            if (bus != null)
            {
                // Re-evaluate on foreground resume to catch daily reset rollovers while backgrounded.
                _resumeSub = bus.Subscribe<AppPauseEvent>(e =>
                {
                    if (!e.IsPaused && _loaded) RefreshStatus();
                });
            }
        }

        public override string SaveKey => "tpl.liveops.checkin";

        public int CycleDays => Mathf.Max(1, _settings.cycleDays);
        public ReadOnlyReactiveProperty<int> CurrentDayIndex => _currentDayIndex;
        public ReadOnlyReactiveProperty<bool> IsCompleted => _isCompleted;
        public ReadOnlyReactiveProperty<bool> CanClaim => _canClaim;

        public bool EvaluateCanClaim()
        {
            if (_isCompleted.CurrentValue) return false;
            var today = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            return Data.lastClaimDayKey < today;
        }

        public void RefreshStatus()
        {
            var can = EvaluateCanClaim();
            _canClaim.Value = can;
            if (_redDots != null && !string.IsNullOrEmpty(_settings.redDotPath))
            {
                _redDots.SetLeafCount(_settings.redDotPath, can ? 1 : 0);
            }
        }

        internal bool TryClaimInternal(out int claimedDayNumber)
        {
            claimedDayNumber = 0;
            if (!EvaluateCanClaim()) return false;

            var cycle = CycleDays;
            claimedDayNumber = _currentDayIndex.CurrentValue + 1;
            var nextIndex = _currentDayIndex.CurrentValue + 1;
            if (nextIndex >= cycle)
            {
                if (_settings.loopAfterComplete)
                {
                    _currentDayIndex.Value = 0;
                }
                else
                {
                    _currentDayIndex.Value = cycle - 1;
                    _isCompleted.Value = true;
                }
            }
            else
            {
                _currentDayIndex.Value = nextIndex;
            }

            Data.lastClaimDayKey = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            MarkDirty();
            RefreshStatus();
            return true;
        }

        protected override void OnLoaded()
        {
            _loaded = true;
            var cycle = CycleDays;
            _currentDayIndex.Value = Mathf.Clamp(Data.dayIndex, 0, cycle - 1);
            _isCompleted.Value = !_settings.loopAfterComplete && Data.completed;
            RefreshStatus();
        }

        protected override void OnBeforeSave()
        {
            Data.dayIndex = _currentDayIndex.CurrentValue;
            Data.completed = _isCompleted.CurrentValue;
        }

        public void Dispose()
        {
            _resumeSub?.Dispose();
            _currentDayIndex.Dispose();
            _isCompleted.Dispose();
            _canClaim.Dispose();
        }
    }

    public interface ICheckInService
    {
        bool CanClaim { get; }
        void Refresh();
        bool TryClaim(out int claimedDayNumber);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class CheckInService : ICheckInService
    {
        private readonly DailyCheckInModel _model;
        private readonly IEventBus _bus;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public CheckInService(DailyCheckInModel model, IEventBus bus, ISaveService save)
        {
            _model = model;
            _bus = bus;
            _save = save;
        }

        public bool CanClaim => _model.EvaluateCanClaim();

        public void Refresh() => _model.RefreshStatus();

        public bool TryClaim(out int claimedDayNumber)
        {
            if (!_model.TryClaimInternal(out claimedDayNumber)) return false;
            _save.SaveDirty();
            _bus.Publish(new DailyCheckInClaimedEvent(claimedDayNumber));
            return true;
        }
    }

    // ============================================================================================
    // 2. Policy-Free Daily Quest Tracker Kernel
    // ============================================================================================

    public readonly struct QuestClaimedEvent
    {
        public readonly string QuestId;
        public QuestClaimedEvent(string questId) => QuestId = questId;
    }

    [Serializable]
    public struct QuestDefinition
    {
        public string id;
        public int target;
    }

    [Serializable]
    public sealed class QuestProgressDto
    {
        public string id;
        public int progress;
        public int target;
        public bool claimed;
    }

    [Serializable]
    public sealed class QuestSaveDto
    {
        public int version = 2;
        public long dayKey = long.MinValue;
        public List<QuestProgressDto> quests = new List<QuestProgressDto>();
    }

    [Serializable]
    public sealed class QuestSettings
    {
        public int utcOffsetHours = 0;
        public int resetHourOfDay = 0;
        public string redDotPath = "Lobby/Quests";
        public QuestDefinition[] dailyQuests = Array.Empty<QuestDefinition>();
    }

    /// <summary>
    /// Policy-free daily quest tracker.
    /// Games bridge domain events via <see cref="IQuestService.Advance"/> and grant concrete rewards after <see cref="IQuestService.TryClaim"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class QuestTrackerModel : SaveableModel<QuestSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly IRedDotService _redDots;
        private readonly QuestSettings _settings;
        private readonly IDisposable _resumeSub;
        private readonly ReactiveProperty<int> _claimableCount = new ReactiveProperty<int>(0);
        private bool _loaded;

        [UnityEngine.Scripting.Preserve]
        public QuestTrackerModel(ITimeService time, IRedDotService redDots, QuestSettings settings, IEventBus bus = null)
        {
            _time = time;
            _redDots = redDots;
            _settings = settings ?? new QuestSettings();
            if (bus != null)
            {
                // Re-evaluate on foreground resume to catch daily reset rollovers while backgrounded.
                _resumeSub = bus.Subscribe<AppPauseEvent>(e =>
                {
                    if (!e.IsPaused && _loaded) EnsureDailyReset();
                });
            }
        }

        public override string SaveKey => "tpl.liveops.quests";
        public IReadOnlyList<QuestProgressDto> Quests => Data.quests;
        public ReadOnlyReactiveProperty<int> ClaimableCount => _claimableCount;

        public void EnsureDailyReset()
        {
            var today = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            var defs = _settings.dailyQuests;
            var hasConfiguredQuests = defs != null && defs.Length > 0;
            if (Data.dayKey == today && (!hasConfiguredQuests || Data.quests.Count > 0)) return;

            Data.dayKey = today;
            Data.quests.Clear();
            if (hasConfiguredQuests)
            {
                for (var i = 0; i < defs.Length; i++)
                {
                    var def = defs[i];
                    if (string.IsNullOrEmpty(def.id) || def.target <= 0) continue;
                    Data.quests.Add(new QuestProgressDto
                    {
                        id = def.id,
                        target = def.target,
                    });
                }
            }
            MarkDirty();
            RefreshClaimable();
        }

        internal void AdvanceInternal(string questId, int delta)
        {
            if (string.IsNullOrEmpty(questId) || delta <= 0) return;
            EnsureDailyReset();
            for (var i = 0; i < Data.quests.Count; i++)
            {
                var q = Data.quests[i];
                if (q.id != questId || q.claimed || q.progress >= q.target) continue;
                q.progress = Mathf.Min(q.target, q.progress + delta);
                MarkDirty();
                RefreshClaimable();
                return;
            }
        }

        internal bool TryClaimInternal(string questId)
        {
            if (string.IsNullOrEmpty(questId)) return false;
            EnsureDailyReset();
            for (var i = 0; i < Data.quests.Count; i++)
            {
                var q = Data.quests[i];
                if (q.id != questId || q.claimed || q.progress < q.target) continue;
                q.claimed = true;
                MarkDirty();
                RefreshClaimable();
                return true;
            }
            return false;
        }

        protected override void OnLoaded()
        {
            _loaded = true;
            EnsureDailyReset();
            RefreshClaimable();
        }

        private void RefreshClaimable()
        {
            var count = 0;
            for (var i = 0; i < Data.quests.Count; i++)
            {
                var q = Data.quests[i];
                if (!q.claimed && q.progress >= q.target) count++;
            }
            _claimableCount.Value = count;
            if (_redDots != null && !string.IsNullOrEmpty(_settings.redDotPath))
            {
                _redDots.SetLeafCount(_settings.redDotPath, count);
            }
        }

        public void Dispose()
        {
            _resumeSub?.Dispose();
            _claimableCount.Dispose();
        }
    }

    public interface IQuestService
    {
        void Advance(string questId, int delta = 1);
        bool TryClaim(string questId);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class QuestService : IQuestService
    {
        private readonly QuestTrackerModel _model;
        private readonly IEventBus _bus;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public QuestService(QuestTrackerModel model, IEventBus bus, ISaveService save)
        {
            _model = model;
            _bus = bus;
            _save = save;
        }

        public void Advance(string questId, int delta = 1) => _model.AdvanceInternal(questId, delta);

        public bool TryClaim(string questId)
        {
            if (!_model.TryClaimInternal(questId)) return false;
            _save.SaveDirty();
            _bus.Publish(new QuestClaimedEvent(questId));
            return true;
        }
    }
}
