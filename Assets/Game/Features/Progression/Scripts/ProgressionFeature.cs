using System;
using System.Collections.Generic;
using Game.Core;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using R3;
using UnityEngine;

namespace Game.Features.Progression
{
    [Serializable]
    public sealed class ProgressionSaveDto
    {
        public int version = 1;
        public int currentLevel = 1;
        public int highestUnlockedLevel = 1;
        public int winStreak;
    }

    /// <summary>
    /// Concrete game linear stage progression &amp; win-streak model (Tier 3).
    /// Lives in <c>Assets/Game/</c> because progression topology varies drastically across genres (linear, chapters, roguelike, idle).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class ProgressionModel : SaveableModel<ProgressionSaveDto>, IPlayerProgression, IDisposable
    {
        private readonly ReactiveProperty<int> _currentLevel = new ReactiveProperty<int>(1);
        private readonly ReactiveProperty<int> _winStreak = new ReactiveProperty<int>(0);

        [UnityEngine.Scripting.Preserve]
        public ProgressionModel() { }

        public override string SaveKey => "game.progression";

        public ReadOnlyReactiveProperty<int> CurrentLevel => _currentLevel;
        public ReadOnlyReactiveProperty<int> WinStreak => _winStreak;
        public int HighestUnlockedLevel => Data.highestUnlockedLevel;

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

        protected override void OnLoaded()
        {
            _currentLevel.Value = Mathf.Max(1, Data.currentLevel);
            Data.highestUnlockedLevel = Mathf.Max(_currentLevel.Value, Data.highestUnlockedLevel);
            _winStreak.Value = Mathf.Max(0, Data.winStreak);
        }

        protected override void OnBeforeSave()
        {
            Data.currentLevel = _currentLevel.CurrentValue;
            Data.winStreak = _winStreak.CurrentValue;
        }

        public void Dispose()
        {
            _currentLevel.Dispose();
            _winStreak.Dispose();
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ProgressionService : IProgressionService
    {
        private readonly ProgressionModel _progression;
        private readonly IEconomyService _economy;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public ProgressionService(
            ProgressionModel progression,
            IEconomyService economy,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save)
        {
            _progression = progression;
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
    }

    /// <summary>
    /// Tier 3 glue bridging concrete game events, reward formulas, and analytics with the policy-free
    /// Tier 2 <see cref="ICheckInService"/> and <see cref="IQuestService"/> kernels.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameLiveOpsCoordinator : IGameLiveOpsService, IDisposable
    {
        private readonly IEventBus _bus;
        private readonly ICheckInService _checkIn;
        private readonly IQuestService _quests;
        private readonly IEconomyService _economy;
        private readonly IAnalyticsService _analytics;
        private readonly List<IDisposable> _subs = new List<IDisposable>(2);
        private bool _started;

        [UnityEngine.Scripting.Preserve]
        public GameLiveOpsCoordinator(
            IEventBus bus,
            ICheckInService checkIn,
            IQuestService quests,
            IEconomyService economy,
            IAnalyticsService analytics)
        {
            _bus = bus;
            _checkIn = checkIn;
            _quests = quests;
            _economy = economy;
            _analytics = analytics;
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            _subs.Add(_bus.Subscribe<LevelFinishedEvent>(e =>
            {
                if (e.Won) _quests.Advance("win_levels", 1);
            }));

            _subs.Add(_bus.Subscribe<ItemChangedEvent>(e =>
            {
                if (e.ItemId == ItemIds.Coin && e.Delta < 0)
                {
                    _quests.Advance("spend_coins", (int)Math.Min(int.MaxValue, -e.Delta));
                }

                _analytics.Track(e.Delta >= 0 ? "economy_earn" : "economy_spend", new Dictionary<string, object>
                {
                    ["item"] = e.ItemId,
                    ["amount"] = Math.Abs(e.Delta),
                    ["balance"] = e.Balance,
                    ["source"] = e.Source ?? string.Empty,
                });
            }));
        }

        public bool TryClaimDailyCheckIn()
        {
            if (!_checkIn.TryClaim(out var dayNumber)) return false;

            var coins = 80L + dayNumber * 20L;
            var gems = dayNumber == 7 ? 25L : 5L;
            _economy.GrantBundle(
                new[] { new ItemStack(ItemIds.Coin, coins), new ItemStack(ItemIds.Gem, gems) },
                $"daily_day_{dayNumber}");
            return true;
        }

        public bool TryClaimQuest(string questId)
        {
            if (!_quests.TryClaim(questId)) return false;

            var rewardCoins = questId == "win_levels" ? 120L : 80L;
            _economy.Grant(ItemIds.Coin, rewardCoins, $"quest_{questId}");
            return true;
        }

        public void Dispose()
        {
            for (var i = 0; i < _subs.Count; i++) _subs[i].Dispose();
            _subs.Clear();
        }
    }
}
