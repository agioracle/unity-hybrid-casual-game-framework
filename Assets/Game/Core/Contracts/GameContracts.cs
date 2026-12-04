using System.Threading;
using Cysharp.Threading.Tasks;
using R3;

namespace Game.Core
{
    /// <summary>Concrete game red-dot hierarchy paths (defined in Tier 3, never hardcoded inside Tier 2 templates).</summary>
    public static class GameRedDots
    {
        public const string LobbyRoot = "Lobby";
        public const string DailyCheckIn = "Lobby/DailyCheckIn";
        public const string Quests = "Lobby/Quests";
    }

    /// <summary>Remote config A/B override keys consumed by game features.</summary>
    public static class GameRemoteKeys
    {
        public const string LevelEnergyCost = "level_energy_cost";
        public const string ResultAdMultiplier = "result_ad_multiplier";
    }

    /// <summary>Shared payload passed from Gameplay to Result without coupling peer feature assemblies.</summary>
    public readonly struct LevelOutcomeArgs
    {
        public readonly bool Won;
        public readonly long BaseCoins;

        public LevelOutcomeArgs(bool won, long baseCoins)
        {
            Won = won;
            BaseCoins = baseCoins;
        }
    }

    /// <summary>Game-specific event published when a stage finishes (consumed by quests, analytics, etc.).</summary>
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

    /// <summary>Read-only stage progression contract shared across Gameplay, Home, and Result.</summary>
    public interface IPlayerProgression
    {
        ReadOnlyReactiveProperty<int> CurrentLevel { get; }
        ReadOnlyReactiveProperty<int> WinStreak { get; }
        int HighestUnlockedLevel { get; }
        int BestWinStreak { get; }
    }

    /// <summary>Game-specific level completion domain service.</summary>
    public interface IProgressionService
    {
        void CompleteLevel(bool won, long rewardCoins);
    }

    /// <summary>Read-only combat stats contract consumed by Gameplay and implemented by HeroUpgrade.</summary>
    public interface IHeroCombatStats
    {
        int AttackDamage { get; }
    }

    /// <summary>Cross-feature hero progression &amp; upgrade contract consumed by Lobby UI without referencing HeroUpgrade directly.</summary>
    public interface IHeroUpgradeService : IHeroCombatStats
    {
        ReadOnlyReactiveProperty<int> PowerLevel { get; }
        long UpgradeCost { get; }
        long BreakthroughCoinCost { get; }
        long BreakthroughGemCost { get; }
        bool TryUpgrade();
        bool TryBreakthrough();
    }

    /// <summary>Cross-feature LiveOps reward claim contract consumed by Lobby &amp; LiveOps UI without referencing Progression directly.</summary>
    public interface IGameLiveOpsService
    {
        bool IsSidebarRewardClaimed { get; }
        bool TryClaimDailyCheckIn();
        bool TryClaimQuest(string questId);
        bool TryClaimSidebarReward();
    }

    /// <summary>
    /// Macro flow &amp; cross-feature navigation contract implemented in <c>Game.Bootstrap</c> so peer features
    /// (<c>Home</c>, <c>Gameplay</c>, <c>Result</c>, <c>Shop</c>, <c>Settings</c>, <c>LiveOps</c>) never reference each other directly.
    /// </summary>
    public interface IGameFlowNavigator
    {
        UniTask GoHomeAsync(CancellationToken cancellationToken = default);
        UniTask StartGameplayAsync(CancellationToken cancellationToken = default);
        UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default);
        UniTask OpenShopAsync(CancellationToken cancellationToken = default);
        UniTask OpenSettingsAsync(CancellationToken cancellationToken = default);
        UniTask OpenCheckInAsync(CancellationToken cancellationToken = default);
        UniTask OpenQuestsAsync(CancellationToken cancellationToken = default);
        UniTask OpenGameplayPauseAsync(CancellationToken cancellationToken = default);
        void EnqueueLobbyPopups();
    }
}
