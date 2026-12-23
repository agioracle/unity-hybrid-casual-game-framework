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
        public const string ResultRewardEnabled = "result.reward_enabled";
        public const string ResultOfferEnabled = "result.offer_enabled";
    }

    /// <summary>Shared payload passed from Gameplay to Result without coupling peer feature assemblies.</summary>
    public readonly struct LevelOutcomeArgs
    {
        public readonly string OutcomeId;
        public readonly bool Won;
        public readonly long BaseCoins;

        public LevelOutcomeArgs(bool won, long baseCoins, string outcomeId = null)
        {
            OutcomeId = outcomeId ?? System.Guid.NewGuid().ToString("N");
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

    /// <summary>Optional run identity for a local, single-active-run game. Capture once when entering gameplay.</summary>
    public interface ILevelAttemptSource
    {
        string BeginAttempt();
    }

    public interface ILevelAdmission
    {
        string PendingEntry { get; }
        HCGF.Core.OperationResult Reserve(int energy);
        HCGF.Core.OperationResult Consume(string ticket);
    }

    public interface IGameplayPreflight
    {
        UniTask PrepareGameplayAsync(CancellationToken ct);
    }

    /// <summary>Game-specific level completion domain service.</summary>
    public interface IProgressionService
    {
        void CompleteLevel(bool won, long rewardCoins);
        UniTask<HCGF.Core.OperationResult> CompleteLevelAsync(LevelOutcomeArgs outcome, CancellationToken ct = default);
    }

    /// <summary>Capture the owner and reset epoch once per result opening.</summary>
    public interface IResultDecisions
    {
        System.Func<bool, ResultDecision> ForResult(LevelOutcomeArgs outcome);
    }

    /// <summary>Outcome rewards own their atomic claims; presenters never prepare save batches.</summary>
    public interface IResultRewardService
    {
        int AdMultiplier { get; }
        long ShareCoins { get; }
        bool HasAdReward(string outcomeId);
        bool HasShareReward(string outcomeId);
        UniTask<HCGF.Core.OperationResult> ClaimAdAsync(string outcomeId, CancellationToken ct = default);
        UniTask<HCGF.Core.OperationResult> ShareAsync(string outcomeId, string title, CancellationToken ct = default);
    }

    /// <summary>Reject a changed offer between the popup click and the durable reservation.</summary>
    public interface IResultAdConfirmation
    {
        UniTask<HCGF.Core.OperationResult> ConfirmAdAsync(string outcomeId, int displayedMultiplier, CancellationToken ct);
    }

    /// <summary>Optional evidence for displaying a completed grant. Never infer it from a live quote.</summary>
    public interface IClaimedResultMultiplier
    {
        int? GetClaimedMultiplier(LevelOutcomeArgs outcome);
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
        UniTask<HCGF.Core.OperationResult> UpgradeAsync(CancellationToken ct = default);
        UniTask<HCGF.Core.OperationResult> BreakthroughAsync(CancellationToken ct = default);
        bool TryUpgrade();
        bool TryBreakthrough();
    }

    /// <summary>Cross-feature LiveOps reward claim contract consumed by Lobby &amp; LiveOps UI without referencing Progression directly.</summary>
    public interface IGameLiveOpsService
    {
        bool IsSidebarRewardClaimed { get; }
        UniTask<HCGF.Core.OperationResult> ClaimDailyCheckInAsync(CancellationToken ct = default);
        UniTask<HCGF.Core.OperationResult> ClaimQuestAsync(string questId, CancellationToken ct = default);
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
