using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.UI;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.LiveOps
{
    public static class LiveOpsRedDots
    {
        public const string LobbyRoot = "Lobby";
        public const string DailyCheckIn = "Lobby/DailyCheckIn";
        public const string Quests = "Lobby/Quests";
        public const string OfflineEarnings = "Lobby/OfflineEarnings";
    }

    public readonly struct LevelFinishedEvent
    {
        public readonly int Level;
        public readonly bool Won;
        public readonly long BaseRewardCoins;

        public LevelFinishedEvent(int level, bool won, long baseRewardCoins)
        {
            Level = level;
            Won = won;
            BaseRewardCoins = baseRewardCoins;
        }
    }

    // ============================================================================================
    // 1. Level Progression + 7-Day Check-In + Offline Earnings Model
    // ============================================================================================

    [Serializable]
    public sealed class LiveOpsSaveDto
    {
        public int version = 1;
        public int currentLevel = 1;
        public int highestUnlockedLevel = 1;
        public int winStreak;
        public int checkInDayIndex; // 0..6
        public long lastCheckInUtcDay;
        public long lastOfflineCollectUtc;
    }

    [Serializable]
    public struct QuestDefinition
    {
        public string id;
        public int target;
        public long rewardCoins;
    }

    [Serializable]
    public sealed class LiveOpsSettings
    {
        public long offlineCoinsPerMinute = 5;
        public int offlineMaxMinutes = 480; // 8 hours cap
        public int offlineMinClaimMinutes = 5;

        public QuestDefinition[] dailyQuests =
        {
            new QuestDefinition { id = "win_levels", target = 2, rewardCoins = 120 },
            new QuestDefinition { id = "spend_coins", target = 40, rewardCoins = 80 },
        };
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ProgressionModel : SaveableModel<LiveOpsSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly IRedDotService _redDots;
        private readonly LiveOpsSettings _settings;

        private readonly ReactiveProperty<int> _currentLevel = new ReactiveProperty<int>(1);
        private readonly ReactiveProperty<int> _winStreak = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<int> _checkInDay = new ReactiveProperty<int>(0);

        [Inject]
        public ProgressionModel(ITimeService time, IRedDotService redDots, LiveOpsSettings settings)
        {
            _time = time;
            _redDots = redDots;
            _settings = settings;
        }

        public override string SaveKey => "tpl.liveops.progression";

        public ReadOnlyReactiveProperty<int> CurrentLevel => _currentLevel;
        public ReadOnlyReactiveProperty<int> WinStreak => _winStreak;
        public ReadOnlyReactiveProperty<int> CheckInDay => _checkInDay;
        public int HighestUnlockedLevel => Data.highestUnlockedLevel;

        public bool CanClaimDailyCheckIn => Data.lastCheckInUtcDay < _time.UtcDayIndex;

        public long GetPendingOfflineCoins()
        {
            if (Data.lastOfflineCollectUtc <= 0 || _time.UtcNowSeconds <= Data.lastOfflineCollectUtc) return 0;
            var elapsedMinutes = Math.Min(_settings.offlineMaxMinutes, (int)((_time.UtcNowSeconds - Data.lastOfflineCollectUtc) / 60));
            return elapsedMinutes >= _settings.offlineMinClaimMinutes ? elapsedMinutes * _settings.offlineCoinsPerMinute : 0;
        }

        public void RefreshRedDots()
        {
            _redDots.SetLeafCount(LiveOpsRedDots.DailyCheckIn, CanClaimDailyCheckIn ? 1 : 0);
            _redDots.SetLeafCount(LiveOpsRedDots.OfflineEarnings, GetPendingOfflineCoins() > 0 ? 1 : 0);
        }

        internal void RecordLevelResult(bool won)
        {
            if (won)
            {
                _currentLevel.Value++;
                if (_currentLevel.Value > Data.highestUnlockedLevel) Data.highestUnlockedLevel = _currentLevel.Value;
                _winStreak.Value++;
            }
            else
            {
                _winStreak.Value = 0;
            }
            MarkDirty();
        }

        internal bool TryClaimDailyCheckIn(out int claimedDayNumber)
        {
            claimedDayNumber = 0;
            if (!CanClaimDailyCheckIn) return false;
            claimedDayNumber = _checkInDay.CurrentValue + 1;
            _checkInDay.Value = (_checkInDay.CurrentValue + 1) % 7;
            Data.lastCheckInUtcDay = _time.UtcDayIndex;
            MarkDirty();
            RefreshRedDots();
            return true;
        }

        internal long ConsumeOfflineCoins()
        {
            var coins = GetPendingOfflineCoins();
            if (coins <= 0) return 0;
            Data.lastOfflineCollectUtc = _time.UtcNowSeconds;
            MarkDirty();
            RefreshRedDots();
            return coins;
        }

        protected override void OnLoaded()
        {
            _currentLevel.Value = Mathf.Max(1, Data.currentLevel);
            Data.highestUnlockedLevel = Mathf.Max(_currentLevel.Value, Data.highestUnlockedLevel);
            _winStreak.Value = Mathf.Max(0, Data.winStreak);
            _checkInDay.Value = Mathf.Clamp(Data.checkInDayIndex, 0, 6);
            if (Data.lastOfflineCollectUtc <= 0)
            {
                Data.lastOfflineCollectUtc = _time.UtcNowSeconds;
                MarkDirty();
            }
            RefreshRedDots();
        }

        protected override void OnBeforeSave()
        {
            Data.currentLevel = _currentLevel.CurrentValue;
            Data.winStreak = _winStreak.CurrentValue;
            Data.checkInDayIndex = _checkInDay.CurrentValue;
        }

        public void Dispose()
        {
            _currentLevel.Dispose();
            _winStreak.Dispose();
            _checkInDay.Dispose();
        }
    }

    // ============================================================================================
    // 2. Event-Driven Daily Quest Model
    // ============================================================================================

    [Serializable]
    public sealed class QuestProgressDto
    {
        public string id;
        public int progress;
        public int target;
        public long rewardCoins;
        public bool claimed;
    }

    [Serializable]
    public sealed class QuestSaveDto
    {
        public int version = 1;
        public long utcDayIndex;
        public List<QuestProgressDto> quests = new List<QuestProgressDto>();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class QuestModel : SaveableModel<QuestSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly IRedDotService _redDots;
        private readonly LiveOpsSettings _settings;
        private readonly List<IDisposable> _subs = new List<IDisposable>(2);
        private readonly ReactiveProperty<int> _claimableCount = new ReactiveProperty<int>(0);

        [Inject]
        public QuestModel(ITimeService time, IEventBus bus, IRedDotService redDots, LiveOpsSettings settings)
        {
            _time = time;
            _redDots = redDots;
            _settings = settings;
            _subs.Add(bus.Subscribe<LevelFinishedEvent>(e => { if (e.Won) AdvanceQuest("win_levels", 1); }));
            _subs.Add(bus.Subscribe<ItemChangedEvent>(e =>
            {
                if (e.ItemId == ItemIds.Coin && e.Delta < 0) AdvanceQuest("spend_coins", (int)Math.Min(int.MaxValue, -e.Delta));
            }));
        }

        public override string SaveKey => "tpl.liveops.quests";
        public IReadOnlyList<QuestProgressDto> Quests => Data.quests;
        public ReadOnlyReactiveProperty<int> ClaimableCount => _claimableCount;

        public void AdvanceQuest(string questId, int delta)
        {
            if (delta <= 0) return;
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

        internal bool TryClaim(string questId, out long rewardCoins)
        {
            rewardCoins = 0;
            EnsureDailyReset();
            for (var i = 0; i < Data.quests.Count; i++)
            {
                var q = Data.quests[i];
                if (q.id != questId || q.claimed || q.progress < q.target) continue;
                q.claimed = true;
                rewardCoins = q.rewardCoins;
                MarkDirty();
                RefreshClaimable();
                return true;
            }
            return false;
        }

        protected override void OnLoaded()
        {
            EnsureDailyReset();
            RefreshClaimable();
        }

        private void EnsureDailyReset()
        {
            var today = _time.UtcDayIndex;
            if (Data.utcDayIndex == today && Data.quests.Count > 0) return;

            Data.utcDayIndex = today;
            Data.quests.Clear();
            var defs = _settings?.dailyQuests;
            if (defs != null)
            {
                for (var i = 0; i < defs.Length; i++)
                {
                    var def = defs[i];
                    if (string.IsNullOrEmpty(def.id) || def.target <= 0) continue;
                    Data.quests.Add(new QuestProgressDto
                    {
                        id = def.id,
                        target = def.target,
                        rewardCoins = def.rewardCoins,
                    });
                }
            }
            MarkDirty();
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
            _redDots.SetLeafCount(LiveOpsRedDots.Quests, count);
        }

        public void Dispose()
        {
            foreach (var sub in _subs) sub.Dispose();
            _subs.Clear();
            _claimableCount.Dispose();
        }
    }

    // ============================================================================================
    // 3. Direct LiveOps Domain Service & Installer (No CommandBus Boilerplate)
    // ============================================================================================

    public interface ILiveOpsService
    {
        void CompleteLevel(bool won, long rewardCoins);
        bool TryClaimDailyCheckIn();
        bool TryClaimQuest(string questId);
        long ClaimOfflineEarnings(int multiplier = 1);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class LiveOpsService : ILiveOpsService
    {
        private readonly ProgressionModel _progression;
        private readonly QuestModel _quests;
        private readonly IEconomyService _economy;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly ISaveService _save;

        [Inject]
        public LiveOpsService(
            ProgressionModel progression,
            QuestModel quests,
            IEconomyService economy,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save)
        {
            _progression = progression;
            _quests = quests;
            _economy = economy;
            _bus = bus;
            _analytics = analytics;
            _save = save;
        }

        public void CompleteLevel(bool won, long rewardCoins)
        {
            var finishedLevel = _progression.CurrentLevel.CurrentValue;
            _progression.RecordLevelResult(won);
            if (won && rewardCoins > 0)
            {
                _economy.Grant(ItemIds.Coin, rewardCoins, $"level_{finishedLevel}");
            }
            _save.SaveDirty();
            _bus.Publish(new LevelFinishedEvent(finishedLevel, won, rewardCoins));
            _analytics.Track("level_complete", new Dictionary<string, object>
            {
                ["level"] = finishedLevel,
                ["won"] = won,
                ["streak"] = _progression.WinStreak.CurrentValue,
            });
        }

        public bool TryClaimDailyCheckIn()
        {
            if (!_progression.TryClaimDailyCheckIn(out var dayNumber)) return false;

            var coins = 80L + dayNumber * 20L;
            var gems = dayNumber == 7 ? 25L : 5L;
            _economy.GrantBundle(
                new[] { new ItemStack(ItemIds.Coin, coins), new ItemStack(ItemIds.Gem, gems) },
                $"daily_day_{dayNumber}");
            return true;
        }

        public bool TryClaimQuest(string questId)
        {
            if (!_quests.TryClaim(questId, out var rewardCoins)) return false;
            _economy.Grant(ItemIds.Coin, rewardCoins, $"quest_{questId}");
            _save.SaveDirty();
            return true;
        }

        public long ClaimOfflineEarnings(int multiplier = 1)
        {
            var baseCoins = _progression.ConsumeOfflineCoins();
            if (baseCoins <= 0) return 0;
            var total = baseCoins * Math.Max(1, multiplier);
            _economy.Grant(ItemIds.Coin, total, "offline_earnings");
            _save.SaveDirty();
            return total;
        }
    }

    public sealed class LiveOpsInstaller : IInstaller
    {
        private readonly LiveOpsSettings _settings;

        public LiveOpsInstaller(LiveOpsSettings settings = null) => _settings = settings ?? new LiveOpsSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<ProgressionModel>();
            builder.RegisterSaveable<QuestModel>();
            builder.Register<LiveOpsService>(Lifetime.Singleton).As<ILiveOpsService>().AsSelf();
        }
    }
}
