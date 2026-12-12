using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Save;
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
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DailyCheckInModel : SaveableModel<CheckInSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly CheckInSettings _settings;
        private readonly IDisposable _resumeSub;

        private readonly ReactiveProperty<int> _currentDayIndex = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<bool> _isCompleted = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> _canClaim = new ReactiveProperty<bool>(false);
        private bool _loaded;

        [UnityEngine.Scripting.Preserve]
        public DailyCheckInModel(ITimeService time, CheckInSettings settings, IEventBus bus = null)
        {
            _time = time;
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
        public override string ModuleId => "hcgf.template.liveops";

        public int CycleDays => Mathf.Max(1, _settings.cycleDays);
        public ReadOnlyReactiveProperty<int> CurrentDayIndex => _currentDayIndex;
        public ReadOnlyReactiveProperty<bool> IsCompleted => _isCompleted;
        public ReadOnlyReactiveProperty<bool> CanClaim => _canClaim;

        public bool EvaluateCanClaim()
        {
            if (!_settings.loopAfterComplete && Data.completed) return false;
            var today = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            return Data.lastClaimDayKey < today;
        }

        public void RefreshStatus()
        {
            var can = EvaluateCanClaim();
            _canClaim.Value = can;
        }

        internal bool PrepareClaim(SaveBatch batch, out int claimedDayNumber)
        {
            var data = batch.Edit(this);
            claimedDayNumber = 0;
            var today = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            if ((!_settings.loopAfterComplete && data.completed) || data.lastClaimDayKey >= today) return false;
            claimedDayNumber = data.dayIndex + 1;
            if (claimedDayNumber >= CycleDays)
            {
                data.dayIndex = _settings.loopAfterComplete ? 0 : CycleDays - 1;
                data.completed = !_settings.loopAfterComplete;
            }
            else data.dayIndex = claimedDayNumber;
            data.lastClaimDayKey = today;
            return true;
        }
        protected override void Validate(CheckInSaveDto data)
        {
            if (data.version > SchemaVersion) throw new NotSupportedException("Future check-in schema.");
            if (data.dayIndex < 0 || data.dayIndex >= CycleDays) throw new InvalidOperationException("Invalid check-in day.");
        }
        protected override void OnLoaded()
        {
            _loaded = true;
            _currentDayIndex.Value = Data.dayIndex;
            _isCompleted.Value = !_settings.loopAfterComplete && Data.completed;
            RefreshStatus();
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
        bool PrepareClaim(SaveBatch batch, out int claimedDayNumber);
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

        public bool PrepareClaim(SaveBatch batch, out int claimedDayNumber)
        {
            if (!_model.PrepareClaim(batch, out claimedDayNumber)) return false;
            var day = claimedDayNumber;
            batch.NotifyAfterCommit(() => _bus.Publish(new DailyCheckInClaimedEvent(day)));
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
        public QuestDefinition[] dailyQuests = Array.Empty<QuestDefinition>();
    }

    /// <summary>
    /// Policy-free daily quest tracker.
    /// Games bridge domain events via <see cref="IQuestService.Advance"/> and grant concrete rewards after <see cref="IQuestService.PrepareClaim"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class QuestTrackerModel : SaveableModel<QuestSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly QuestSettings _settings;
        private readonly IDisposable _resumeSub;
        private readonly IDisposable _recoveredSub;
        private readonly ReactiveProperty<int> _claimableCount = new ReactiveProperty<int>(0);
        private bool _loaded;

        [UnityEngine.Scripting.Preserve]
        public QuestTrackerModel(ITimeService time, QuestSettings settings, IEventBus bus = null)
        {
            _time = time;
            _settings = settings ?? new QuestSettings();
            if (bus != null)
            {
                // Re-evaluate on foreground resume to catch daily reset rollovers while backgrounded.
                _resumeSub = bus.Subscribe<AppPauseEvent>(e =>
                {
                    if (!e.IsPaused && _loaded) EnsureDailyReset();
                });
                _recoveredSub = bus.Subscribe<LocalSaveRecoveredEvent>(_ => EnsureDailyReset());
            }
        }

        public override string SaveKey => "tpl.liveops.quests";
        public override string ModuleId => "hcgf.template.liveops";
        public override int SchemaVersion => 2;
        public IReadOnlyList<QuestProgressDto> Quests
        {
            get
            {
                EnsureDailyReset();
                return Data.quests.ConvertAll(q => new QuestProgressDto { id = q.id, progress = q.progress, target = q.target, claimed = q.claimed });
            }
        }
        public ReadOnlyReactiveProperty<int> ClaimableCount => _claimableCount;

        private long Today => DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
        protected override QuestSaveDto CreateDefaultData()
        {
            var data = new QuestSaveDto(); ResetDay(data); return data;
        }
        private void ResetDay(QuestSaveDto data)
        {
            data.dayKey = Today; data.quests.Clear();
            foreach (var def in _settings.dailyQuests ?? Array.Empty<QuestDefinition>())
            {
                if (string.IsNullOrWhiteSpace(def.id) || def.target <= 0) throw new InvalidOperationException("Invalid quest definition.");
                data.quests.Add(new QuestProgressDto { id = def.id, target = def.target });
            }
        }
        public void EnsureDailyReset()
        {
            if (!CanMutate || Data.dayKey == Today) return;
            Mutate(ResetDay);
        }
        internal void AdvanceInternal(string questId, int delta)
        {
            if (string.IsNullOrWhiteSpace(questId) || delta < 0) throw new ArgumentException("Quest ID and nonnegative delta are required.");
            EnsureDailyReset();
            var quest = Data.quests.Find(q => q.id == questId);
            if (delta == 0 || quest == null || quest.claimed || quest.progress >= quest.target) return;
            Mutate(data =>
            {
                var q = data.quests.Find(x => x.id == questId);
                q.progress = (int)Math.Min(q.target, (long)q.progress + delta);
            });
        }
        internal void PrepareAdvance(SaveBatch batch, string questId, int delta)
        {
            if (string.IsNullOrWhiteSpace(questId) || delta < 0) throw new ArgumentException("Invalid quest increment.");
            var data = batch.Edit(this);
            if (data.dayKey != Today) ResetDay(data);
            var q = data.quests.Find(x => x.id == questId);
            if (q != null && !q.claimed) q.progress = (int)Math.Min(q.target, (long)q.progress + delta);
        }
        internal bool PrepareClaim(SaveBatch batch, string questId)
        {
            if (string.IsNullOrWhiteSpace(questId)) throw new ArgumentException("Quest ID is required.");
            var data = batch.Edit(this);
            if (data.dayKey != Today) ResetDay(data);
            var quest = data.quests.Find(q => q.id == questId);
            if (quest == null || quest.claimed || quest.progress < quest.target) return false;
            quest.claimed = true; return true;
        }
        protected override void Validate(QuestSaveDto data)
        {
            if (data.version > SchemaVersion) throw new NotSupportedException("Future quest schema.");
            if (data.quests == null) throw new InvalidOperationException("Quest list is required.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var quest in data.quests)
                if (quest == null || string.IsNullOrWhiteSpace(quest.id) || !ids.Add(quest.id) || quest.target <= 0 ||
                    quest.progress < 0 || quest.progress > quest.target) throw new InvalidOperationException("Invalid quest progress.");
        }
        protected override void OnLoaded()
        {
            _loaded = true;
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
        }

        public void Dispose()
        {
            _resumeSub?.Dispose();
            _recoveredSub?.Dispose();
            _claimableCount.Dispose();
        }
    }

    public interface IQuestService
    {
        void Advance(string questId, int delta = 1);
        void PrepareAdvance(SaveBatch batch, string questId, int delta = 1);
        bool PrepareClaim(SaveBatch batch, string questId);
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
        public void PrepareAdvance(SaveBatch batch, string questId, int delta = 1) => _model.PrepareAdvance(batch, questId, delta);

        public bool PrepareClaim(SaveBatch batch, string questId)
        {
            if (!_model.PrepareClaim(batch, questId)) return false;
            batch.NotifyAfterCommit(() => _bus.Publish(new QuestClaimedEvent(questId)));
            return true;
        }

    }
}
