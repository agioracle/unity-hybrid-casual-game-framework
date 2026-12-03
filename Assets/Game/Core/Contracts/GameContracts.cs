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
        bool TryUpgrade();
    }

    /// <summary>Cross-feature LiveOps reward claim contract consumed by Lobby UI without referencing Progression directly.</summary>
    public interface IGameLiveOpsService
    {
        bool TryClaimDailyCheckIn();
        bool TryClaimQuest(string questId);
    }

    /// <summary>
    /// Macro flow &amp; cross-feature navigation contract implemented in <c>Game.Bootstrap</c> so peer features
    /// (<c>Home</c>, <c>Gameplay</c>, <c>Result</c>, <c>Shop</c>) never reference each other directly.
    /// </summary>
    public interface IGameFlowNavigator
    {
        UniTask GoHomeAsync(CancellationToken cancellationToken = default);
        UniTask StartGameplayAsync(CancellationToken cancellationToken = default);
        UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default);
        UniTask OpenShopAsync(CancellationToken cancellationToken = default);
    }
}
