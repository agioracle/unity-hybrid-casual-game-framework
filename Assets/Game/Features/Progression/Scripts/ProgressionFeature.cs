using System;
using System.Collections.Generic;
using Game.Core;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using R3;
using UnityEngine;

namespace Game.Features.Progression
{
    [Serializable]
    public sealed class ProgressionSaveDto
    {
        public int version = 2;
        public int currentLevel = 1;
        public int highestUnlockedLevel = 1;
        public int winStreak;
        public int bestWinStreak;
    }

    /// <summary>
    /// Concrete game linear stage progression &amp; win-streak model (Tier 3).
    /// Demonstrates <see cref="SaveableModel{TData}.Migrate"/> for backward-compatible schema upgrades (v1 -&gt; v2).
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
        public int BestWinStreak => Data.bestWinStreak;

        internal void RecordLevelResult(bool won)
        {
            if (won)
            {
                _currentLevel.Value++;
                if (_currentLevel.Value > Data.highestUnlockedLevel) Data.highestUnlockedLevel = _currentLevel.Value;
                _winStreak.Value++;
                if (_winStreak.Value > Data.bestWinStreak) Data.bestWinStreak = _winStreak.Value;
            }
            else
            {
                _winStreak.Value = 0;
            }
            MarkDirty();
        }

        protected override void Migrate(ProgressionSaveDto loaded)
        {
            if (loaded.version < 2)
            {
                loaded.bestWinStreak = Mathf.Max(loaded.bestWinStreak, loaded.winStreak);
                loaded.version = 2;
            }
        }

        protected override void OnLoaded()
        {
            _currentLevel.Value = Mathf.Max(1, Data.currentLevel);
            Data.highestUnlockedLevel = Mathf.Max(_currentLevel.Value, Data.highestUnlockedLevel);
            _winStreak.Value = Mathf.Max(0, Data.winStreak);
            Data.bestWinStreak = Mathf.Max(Data.bestWinStreak, _winStreak.Value);
        }

        protected override void OnBeforeSave()
        {
            Data.currentLevel = _currentLevel.CurrentValue;
            Data.winStreak = _winStreak.CurrentValue;
            Data.bestWinStreak = Mathf.Max(Data.bestWinStreak, Data.winStreak);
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
        private readonly ISidebarService _sidebar;
        private readonly List<IDisposable> _subs = new List<IDisposable>(3);
        private bool _started;
        private bool _sidebarClaimed;

        [UnityEngine.Scripting.Preserve]
        public GameLiveOpsCoordinator(
            IEventBus bus,
            ICheckInService checkIn,
            IQuestService quests,
            IEconomyService economy,
            IAnalyticsService analytics,
            ISidebarService sidebar)
        {
            _bus = bus;
            _checkIn = checkIn;
            _quests = quests;
            _economy = economy;
            _analytics = analytics;
            _sidebar = sidebar;
        }

        public bool IsSidebarRewardClaimed => _sidebarClaimed;

        public void Start()
        {
            if (_started) return;
            _started = true;
            _subs.Add(_bus.Subscribe<LevelFinishedEvent>(e =>
            {
                if (e.Won) _quests.Advance("win_levels", 1);
            }));

            _subs.Add(_bus.Subscribe<RewardedAdCompletedEvent>(_ =>
            {
                _quests.Advance("watch_ad", 1);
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

            var rewardCoins = questId == "win_levels" ? 120L : questId == "watch_ad" ? 100L : 80L;
            _economy.Grant(ItemIds.Coin, rewardCoins, $"quest_{questId}");
            return true;
        }

        public bool TryClaimSidebarReward()
        {
            if (_sidebarClaimed) return false;
            if (_sidebar == null || !_sidebar.IsSupported || !_sidebar.LaunchedFromSidebar) return false;

            _sidebarClaimed = true;
            _economy.GrantBundle(
                new[] { new ItemStack(ItemIds.Coin, 50L), new ItemStack(ItemIds.Energy, 5L) },
                "sidebar_revisit");
            _analytics.Track("sidebar_reward_claimed");
            return true;
        }

        public void Dispose()
        {
            for (var i = 0; i < _subs.Count; i++) _subs[i].Dispose();
            _subs.Clear();
        }
    }
}
