using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using Game.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Platform;
using HCGF.Save;
using HCGF.UI;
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
        public int version = 6;
        public ResultAdTerms adTerms;
        public string entryTicket;
        public int entryEnergy;
        public int currentLevel = 1;
        public int highestUnlockedLevel = 1;
        public int winStreak;
        public int bestWinStreak;
        public string lastOutcomeId;
        public bool lastOutcomeWon;
        public long lastOutcomeCoins;
        public bool adRewardClaimed;
        public bool shareRewardClaimed;
        public string runSeries;
        public long settledRun;
        public List<string> externalOutcomes = new List<string>();
    }

    /// <summary>
    /// Concrete game linear stage progression &amp; win-streak model (Tier 3).
    /// Migrates legacy streaks and claim IDs while retaining a compact sequence for new runs.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class ProgressionModel : SaveableModel<ProgressionSaveDto>, IPlayerProgression, ILevelAttemptSource, IDisposable
    {
        private readonly ReactiveProperty<int> _currentLevel = new ReactiveProperty<int>(1);
        private readonly ReactiveProperty<int> _winStreak = new ReactiveProperty<int>(0);

        [UnityEngine.Scripting.Preserve]
        public ProgressionModel() { }

        public override string SaveKey => "game.progression";
        public override SaveResetPolicy ResetPolicy => SaveResetPolicy.ResetProgress;

        public ReadOnlyReactiveProperty<int> CurrentLevel => _currentLevel;
        public ReadOnlyReactiveProperty<int> WinStreak => _winStreak;
        public int HighestUnlockedLevel => Data.highestUnlockedLevel;
        public int BestWinStreak => Data.bestWinStreak;

        private const string RunPrefix = "hcgf-run/";
        private string _issuedId;
        private long _issuedNumber;
        private string _issuedSeries;
        private Func<ResultAdPolicy> _capture;
        private IPlayerSession _session;
        private ISaveService _save;
        private bool _capturing;
        private RunPolicy? _issuedPolicy;

        // Only the open attempt is transient. Settled terms belong to the committed snapshot.
        private readonly struct RunPolicy
        {
            public readonly PlayerSessionSnapshot Owner;
            public readonly long Epoch;
            public readonly ResultAdPolicy Policy;
            public readonly string SeriesAtStart;
            public RunPolicy(PlayerSessionSnapshot owner, long epoch, string series, ResultAdPolicy policy)
            { Owner = owner; Epoch = epoch; SeriesAtStart = series; Policy = policy; }
        }

        public void BindAdPolicy(IPlayerSession session, ISaveService save, Func<ResultAdPolicy> capture)
        {
            if (_capture != null) throw new InvalidOperationException("Result ad policy already bound.");
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _save = save ?? throw new ArgumentNullException(nameof(save));
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        }

        private bool Current(RunPolicy rule) => _session.IsCurrent(rule.Owner) &&
            _save.CommittedSnapshot?.epoch == rule.Epoch;
        public ResultAdPolicy? AttemptAdPolicy => _issuedPolicy is RunPolicy issued && Current(issued) ? issued.Policy : (ResultAdPolicy?)null;
        // A new session can have the same storage ID and epoch before the save service rebinds.
        internal bool ResultReady => CanMutate;
        public ResultAdPolicy? LastAdPolicy => ResultReady ? Data.adTerms.Policy : null;

        internal ResultAdDispatchModel Dispatches { get; private set; }
        public void BindDispatches(ResultAdDispatchModel dispatches)
        {
            if (Dispatches != null) throw new InvalidOperationException("Result dispatches already bound.");
            Dispatches = dispatches ?? throw new ArgumentNullException(nameof(dispatches));
        }

        internal bool NeedsConfirmation => Data.adTerms.reason == "confirmation_required";
        internal ResultAdTerms Offer(HCGF.Config.IRemoteConfigService remote)
        {
            var terms = Data.adTerms;
            // A reset can reuse an external ID while its previous local dispatch remains unresolved.
            if (terms.neverDispatched && Dispatches?.Pending(ResultRewardService.AdOperationId(Data.lastOutcomeId)) == true)
                return default;
            if (!Data.lastOutcomeWon || Data.adRewardClaimed || !terms.neverDispatched || terms.hasExtra ||
                (!string.IsNullOrEmpty(terms.reason) && !NeedsConfirmation) || terms.multiplier != 0) return terms;
            // A fresh external result has no issued price. Offer current terms for explicit acceptance.
            var coins = Data.lastOutcomeCoins;
            var policy = _capture?.Invoke() ?? ResultAdPolicy.Resolve(null, null,
                ResultAdPolicy.ReadOverride(remote), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return ResultAdTerms.Quote(coins, policy);
        }

        // Only an issued run can settle. Closing a result window cannot issue another ID.
        public string BeginAttempt()
        {
            // Issuance is transient. Only the domain commit may change persisted progress.
            if (_capturing || (HasSnapshot && !CanMutate)) throw new InvalidOperationException("Progress is not writable.");
            RunPolicy? captured = null;
            if (_capture != null)
            {
                if (!CanMutate) throw new InvalidOperationException("Start an attempt after Boot.");
                _capturing = true;
                try
                {
                    var revision = Revision;
                    var next = new RunPolicy(_session.Current, _save.CommittedSnapshot.epoch, Data.runSeries, _capture());
                    if (!ResultAdPolicy.Valid(next.Policy.Multiplier) || !Current(next) || revision != Revision || !CanMutate)
                        throw new InvalidOperationException("Stale attempt.");
                    captured = next;
                }
                finally { _capturing = false; }
            }
            _issuedNumber = checked(Math.Max(_issuedNumber, Data.settledRun) + 1);
            _issuedSeries = string.IsNullOrEmpty(Data.runSeries) ? Guid.NewGuid().ToString("N") : Data.runSeries;
            _issuedPolicy = captured;
            _issuedId = RunPrefix + _issuedSeries + "/" + _issuedNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return _issuedId;
        }

        internal bool CanSettle(string id)
        {
            if (id.StartsWith(RunPrefix, StringComparison.Ordinal))
                return id == _issuedId && _issuedNumber > Data.settledRun && (_capture == null || AttemptAdPolicy.HasValue);
            return !Data.externalOutcomes.Contains(id);
        }

        internal string PendingEntry => Data.entryTicket;
        internal string LastOutcomeId => Data.lastOutcomeId;
        internal bool LastOutcomeWon => Data.lastOutcomeWon;
        // Settlement advances the stage only on a win.
        internal bool IsTutorialResult => CurrentLevel.CurrentValue - (LastOutcomeWon ? 1 : 0) <= 1;
        internal long LastOutcomeCoins => Data.lastOutcomeCoins;
        internal bool AdRewardClaimed => Data.adRewardClaimed;
        internal bool ShareRewardClaimed => Data.shareRewardClaimed;
        internal void PrepareLevelResult(SaveBatch batch, LevelOutcomeArgs outcome)
        {
            var data = batch.Edit(this);
            if (outcome.OutcomeId == _issuedId)
            {
                data.runSeries = _issuedSeries;
                data.settledRun = _issuedNumber;
            }
            else data.externalOutcomes.Add(outcome.OutcomeId);
            data.entryTicket = null;
            data.entryEnergy = 0;
            data.lastOutcomeId = outcome.OutcomeId; data.lastOutcomeWon = outcome.Won; data.lastOutcomeCoins = outcome.BaseCoins;
            data.adTerms = outcome.Won && outcome.OutcomeId == _issuedId && AttemptAdPolicy is ResultAdPolicy policy
                ? ResultAdTerms.Quote(outcome.BaseCoins, policy)
                : new ResultAdTerms { neverDispatched = outcome.Won };
            data.adRewardClaimed = false; data.shareRewardClaimed = false;
            if (outcome.Won)
            {
                data.currentLevel = checked(data.currentLevel + 1);
                data.highestUnlockedLevel = Math.Max(data.highestUnlockedLevel, data.currentLevel);
                data.winStreak = checked(data.winStreak + 1);
                data.bestWinStreak = Math.Max(data.bestWinStreak, data.winStreak);
            }
            else data.winStreak = 0;
        }
        public override int SchemaVersion => 6;
        protected override void Migrate(ProgressionSaveDto loaded)
        {
            if (loaded.version > SchemaVersion) throw new NotSupportedException("Future progression schema.");
            if (loaded.version < 2) { loaded.bestWinStreak = Math.Max(loaded.bestWinStreak, loaded.winStreak); loaded.version = 2; }
            loaded.externalOutcomes ??= new List<string>();
            // A partial import can retain the last ID without its external replay history.
            if (!string.IsNullOrEmpty(loaded.lastOutcomeId) && !loaded.lastOutcomeId.StartsWith(RunPrefix, StringComparison.Ordinal) &&
                !loaded.externalOutcomes.Contains(loaded.lastOutcomeId))
                loaded.externalOutcomes.Add(loaded.lastOutcomeId);
            if (loaded.version < 5) { loaded.entryTicket = null; loaded.entryEnergy = 0; }
            if (loaded.version < 6 && loaded.lastOutcomeWon) loaded.adTerms.Migrate(loaded.lastOutcomeCoins);
            loaded.version = SchemaVersion;
        }
        protected override void Validate(ProgressionSaveDto data)
        {
            if (string.IsNullOrEmpty(data.entryTicket) ? data.entryEnergy != 0 :
                data.entryEnergy <= 0 || !Guid.TryParseExact(data.entryTicket, "N", out _))
                throw new InvalidOperationException("Invalid pending level admission.");
            if (data.settledRun < 0 || (data.settledRun > 0 && !Guid.TryParseExact(data.runSeries, "N", out _)))
                throw new InvalidOperationException("Invalid run sequence.");
            if (data.currentLevel < 1 || data.highestUnlockedLevel < data.currentLevel || data.winStreak < 0 || data.bestWinStreak < data.winStreak || data.lastOutcomeCoins < 0)
                throw new InvalidOperationException("Invalid progression state.");
        }
        protected override void OnLoaded()
        {
            // Before the first numbered settlement a legacy claim can publish the same empty series.
            // Compare with the persisted series at issuance, not the provisional ID for the new run.
            if (_issuedId != null && (Data.settledRun >= _issuedNumber ||
                (_issuedPolicy is RunPolicy pending
                    ? pending.SeriesAtStart != Data.runSeries || !Current(pending)
                    : _issuedSeries != Data.runSeries)))
            {
                _issuedId = null;
                _issuedPolicy = null;
            }
            _currentLevel.Value = Data.currentLevel;
            _winStreak.Value = Data.winStreak;
        }


        public void Dispose()
        {
            _currentLevel.Dispose();
            _winStreak.Dispose();
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ProgressionService : IProgressionService, ILevelAdmission
    {
        private readonly ProgressionModel _progression;
        private readonly IEconomyService _economy;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly ISaveService _save;
        private readonly IQuestService _levelQuests;

        [UnityEngine.Scripting.Preserve]
        public ProgressionService(
            ProgressionModel progression,
            IEconomyService economy,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save, IQuestService quests = null)
        {
            _progression = progression;
            _economy = economy;
            _bus = bus;
            _analytics = analytics;
            _save = save; _levelQuests = quests;
        }

        public string PendingEntry => _progression.PendingEntry;

        public OperationResult Reserve(int energy)
        {
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable);
            if (!string.IsNullOrEmpty(PendingEntry)) return new OperationResult(OperationStatus.Completed, receipt: PendingEntry);
            if (energy <= 0) return new OperationResult(OperationStatus.Rejected, "invalid_quote");
            var batch = _save.BeginBatch();
            if (!_economy.PrepareSpend(batch, new[] { new ItemStack(ItemIds.Energy, energy) }, "start_level"))
                return new OperationResult(OperationStatus.Rejected, "insufficient_balance");
            var draft = batch.Edit(_progression);
            if (string.IsNullOrEmpty(draft.runSeries)) draft.runSeries = Guid.NewGuid().ToString("N");
            draft.entryTicket = Guid.NewGuid().ToString("N");
            draft.entryEnergy = energy;
            return _save.Commit(batch).ToOperationResult();
        }

        public OperationResult Consume(string ticket)
        {
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable);
            if (string.IsNullOrEmpty(ticket) || ticket != PendingEntry)
                return new OperationResult(OperationStatus.Rejected, "stale_entry");
            var batch = _save.BeginBatch();
            var draft = batch.Edit(_progression);
            draft.entryTicket = null;
            draft.entryEnergy = 0;
            return _save.Commit(batch).ToOperationResult();
        }

        public void CompleteLevel(bool won, long rewardCoins)
        {
            var result = CompleteLevel(new LevelOutcomeArgs(won, rewardCoins, _progression.BeginAttempt()), default);
            if (!result.Succeeded) throw new InvalidOperationException("Level completion unresolved: " + result.Receipt);
        }
        public UniTask<OperationResult> CompleteLevelAsync(LevelOutcomeArgs outcome, CancellationToken ct = default)
            => UniTask.FromResult(CompleteLevel(outcome, ct));
        private OperationResult CompleteLevel(LevelOutcomeArgs outcome, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (string.IsNullOrWhiteSpace(outcome.OutcomeId) || outcome.BaseCoins < 0 || (!outcome.Won && outcome.BaseCoins != 0))
                return new OperationResult(OperationStatus.Rejected, "invalid_outcome");
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable, "save_not_ready");
            if (_progression.LastOutcomeId == outcome.OutcomeId)
                return new OperationResult(_progression.LastOutcomeWon == outcome.Won && _progression.LastOutcomeCoins == outcome.BaseCoins
                    ? OperationStatus.Completed : OperationStatus.Rejected, "outcome_replay");
            if (!_progression.CanSettle(outcome.OutcomeId))
                return new OperationResult(OperationStatus.Rejected, "stale_outcome");
            var finishedLevel = _progression.CurrentLevel.CurrentValue;
            var batch = _save.BeginBatch();
            _progression.PrepareLevelResult(batch, outcome);
            if (outcome.Won && outcome.BaseCoins > 0)
                _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, outcome.BaseCoins) }, $"level_{finishedLevel}");
            batch.NotifyAfterCommit(() => _bus.Publish(new LevelFinishedEvent(finishedLevel, outcome.Won, outcome.BaseCoins)));
            if (outcome.Won) _levelQuests?.PrepareAdvance(batch, "win_levels", 1);
            batch.NotifyAfterCommit(() => _analytics.Track("level_complete", new Dictionary<string, object>
            {
                ["level"] = finishedLevel, ["won"] = outcome.Won, ["streak"] = _progression.WinStreak.CurrentValue,
            }));
            return _save.Commit(batch).ToOperationResult();
        }
    }

    [Serializable] public sealed class SidebarRewardDto { public bool claimed; }
    [UnityEngine.Scripting.Preserve]
    public sealed class SidebarRewardModel : SaveableModel<SidebarRewardDto>
    {
        public override string SaveKey => "game.sidebar_reward";
        public bool Claimed => Data.claimed;
        internal bool PrepareClaim(SaveBatch batch)
        {
            var data = batch.Edit(this);
            if (data.claimed) return false;
            data.claimed = true; return true;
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
        private readonly DailyCheckInModel _checkInModel;
        private readonly QuestTrackerModel _questModel;
        private readonly IRedDotService _redDots;
        private readonly List<IDisposable> _subs = new List<IDisposable>(3);
        private bool _started;
        private readonly SidebarRewardModel _sidebarReward;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public GameLiveOpsCoordinator(
            IEventBus bus,
            ICheckInService checkIn,
            IQuestService quests,
            IEconomyService economy,
            IAnalyticsService analytics,
            ISidebarService sidebar,
            DailyCheckInModel checkInModel,
            QuestTrackerModel questModel,
            IRedDotService redDots, ISaveService save, SidebarRewardModel sidebarReward)
        {
            _bus = bus;
            _checkIn = checkIn;
            _quests = quests;
            _economy = economy;
            _analytics = analytics;
            _sidebar = sidebar;
            _checkInModel = checkInModel;
            _questModel = questModel;
            _redDots = redDots; _save = save; _sidebarReward = sidebarReward;
        }

        public bool IsSidebarRewardClaimed => _sidebarReward.Claimed;

        public void Start()
        {
            if (_started) return;
            _started = true;
            _subs.Add(_checkInModel.CanClaim.Subscribe(can => _redDots.SetLeafCount(GameRedDots.DailyCheckIn, can ? 1 : 0)));
            _subs.Add(_questModel.ClaimableCount.Subscribe(count => _redDots.SetLeafCount(GameRedDots.Quests, count)));

            _subs.Add(_bus.Subscribe<ItemChangedEvent>(e =>
            {
                _analytics.Track(e.Delta >= 0 ? "economy_earn" : "economy_spend", new Dictionary<string, object>
                {
                    ["item"] = e.ItemId,
                    ["amount"] = Math.Abs(e.Delta),
                    ["balance"] = e.Balance,
                    ["source"] = e.Source ?? string.Empty,
                });
            }));
        }

        private OperationResult ClaimDaily(CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable, "save_not_ready");
            var batch = _save.BeginBatch();
            if (!_checkIn.PrepareClaim(batch, out var dayNumber)) return new OperationResult(OperationStatus.Rejected, "already_claimed");
            var coins = 80L + dayNumber * 20L;
            var gems = dayNumber == 7 ? 25L : 5L;
            _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, coins), new ItemStack(ItemIds.Gem, gems) }, $"daily_day_{dayNumber}");
            return _save.Commit(batch).ToOperationResult();
        }
        private OperationResult ClaimQuest(string questId, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable, "save_not_ready");
            var batch = _save.BeginBatch();
            if (!_quests.PrepareClaim(batch, questId)) return new OperationResult(OperationStatus.Rejected, "quest_not_claimable");
            var rewardCoins = questId == "win_levels" ? 120L : questId == "watch_ad" ? 100L : 80L;
            _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, rewardCoins) }, $"quest_{questId}");
            return _save.Commit(batch).ToOperationResult();
        }
        public UniTask<OperationResult> ClaimDailyCheckInAsync(CancellationToken ct = default) => UniTask.FromResult(ClaimDaily(ct));
        public UniTask<OperationResult> ClaimQuestAsync(string questId, CancellationToken ct = default) => UniTask.FromResult(ClaimQuest(questId, ct));
        public bool TryClaimDailyCheckIn() => LocalResult(ClaimDaily(default));
        public bool TryClaimQuest(string questId) => LocalResult(ClaimQuest(questId, default));
        private static bool LocalResult(OperationResult result)
        {
            if (result.Status == OperationStatus.PendingRecovery) throw new InvalidOperationException("Claim pending recovery: " + result.Receipt);
            return result.Succeeded;
        }

        public bool TryClaimSidebarReward()
        {
            if (_sidebarReward.Claimed || _sidebar == null || !_sidebar.IsSupported || !_sidebar.LaunchedFromSidebar) return false;
            var batch = _save.BeginBatch();
            if (!_sidebarReward.PrepareClaim(batch)) return false;
            _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 50L), new ItemStack(ItemIds.Energy, 5L) }, "sidebar_revisit");
            batch.NotifyAfterCommit(() => _analytics.Track("sidebar_reward_claimed"));
            return LocalResult(_save.Commit(batch).ToOperationResult());
        }

        public void Dispose()
        {
            for (var i = 0; i < _subs.Count; i++) _subs[i].Dispose();
            _subs.Clear();
        }
    }
}
