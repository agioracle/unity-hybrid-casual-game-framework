using System;
using System.Collections.Generic;
using HCGF.Core;
using VContainer;
using VContainer.Unity;
using HCGF.Core.Events;
using HCGF.Save;
using R3;
using UnityEngine;

namespace HCGF.Template.LiveOps
{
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

    /// <summary>Installs only the policy-free Daily Quest tracker kernel.</summary>
    public sealed class QuestInstaller : IInstaller
    {
        private readonly QuestSettings _settings;

        public QuestInstaller(QuestSettings settings = null) => _settings = settings ?? new QuestSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            LiveOpsInstaller.Register<QuestTrackerModel, IQuestService>(builder, "hcgf.template.quests");
            builder.Register<QuestService>(Lifetime.Singleton).As<IQuestService>().AsSelf();
        }
    }
}
