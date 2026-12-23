using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;

namespace Game.Features.Progression
{
    [Serializable]
    public sealed class ResultDispatches
    {
        [Serializable]
        public struct Entry
        {
            public string operationId;
            public long epoch, coins;
            public ResultAdTerms terms;
        }
        public List<Entry> pending = new List<Entry>();
    }

    // An unresolved dispatch survives replacement and progress reset in this owner's local journal.
    // This is a replay fence, never proof of a completed impression.
    public sealed class ResultAdDispatchModel : SaveableModel<ResultDispatches>
    {
        [UnityEngine.Scripting.Preserve]
        public ResultAdDispatchModel(IAdRewardHistory history) { History = history; }
        internal IAdRewardHistory History { get; }
        internal string ActiveOperation { get; set; }
        public override string SaveKey => "game.result_dispatches";
        public override bool SyncEligible => false;
        internal bool Pending(string id) => Data.pending.Exists(e => e.operationId == id);
        internal bool Remove(SaveBatch batch, string id, long epoch) =>
            batch.Edit(this).pending.RemoveAll(e => e.operationId == id && e.epoch == epoch) == 1;
    }

    /// <summary>Game policy: reward and claim marker share one commit; old outcomes and owners cannot claim.</summary>
    public sealed class ResultRewardService : IResultRewardService, IClaimedResultMultiplier, IResultAdConfirmation
    {
        private readonly ProgressionModel _model;
        private readonly IEconomyService _economy;
        private readonly IMonetizationService _monetization;
        private readonly IGameRecorderService _recorder;
        private readonly IRemoteConfigService _config;
        private readonly IQuestService _quests;
        private readonly ISaveService _save;
        private readonly IPlayerSession _session;
        private bool _claiming;
        private bool _sharing;
        private string _observedShare;
        private PlayerSessionSnapshot _shareOwner;
        private long _shareEpoch;
        [UnityEngine.Scripting.Preserve]
        public ResultRewardService(ProgressionModel model, IEconomyService economy, IMonetizationService monetization,
            IGameRecorderService recorder, IRemoteConfigService config, IQuestService quests, ISaveService save, IPlayerSession session)
        { _model = model; _economy = economy; _monetization = monetization; _recorder = recorder; _config = config; _quests = quests; _save = save; _session = session; }
        internal static string AdOperationId(string outcomeId) => "result:" + outcomeId;
        public int AdMultiplier
        {
            get
            {
                // A preserved receipt can outlive the projection that held its price.
                if (!_model.ResultReady || (!_model.AdRewardClaimed && HasAdReward(_model.LastOutcomeId))) return 0;
                var terms = _model.Offer(_config);
                return terms.Payable(_model.LastOutcomeCoins, 0) ? terms.multiplier : 0;
            }
        }
        public long ShareCoins => 30;
        public bool HasAdReward(string id) => _model.ResultReady && !string.IsNullOrEmpty(id) && _model.LastOutcomeId == id &&
            (_model.AdRewardClaimed || _model.Dispatches?.History.HasRewardedOperation(AdOperationId(id)) == true);
        public int? GetClaimedMultiplier(LevelOutcomeArgs outcome) =>
            outcome.Won && _model.AdRewardClaimed && _model.LastOutcomeId == outcome.OutcomeId &&
            outcome.BaseCoins == _model.LastOutcomeCoins && AdMultiplier > 0 ? _model.LastAdPolicy?.Multiplier : null;
        public bool HasShareReward(string id) => _model.ResultReady && _model.LastOutcomeId == id && _model.ShareRewardClaimed;
        // Only the sample's first stage is a tutorial. Settlement advances the level on a win.
        public bool AllowsInterstitial(string placement)
        {
            if (placement != "post_level") return true;
            if (!_model.ResultReady || !_session.Current.IsReady || !_save.IsLoaded || _save.RecoveryRequired ||
                string.IsNullOrEmpty(_model.LastOutcomeId) || HasAdReward(_model.LastOutcomeId)) return false;
            return !_model.IsTutorialResult;
        }

        private bool Current(string id) => _model.ResultReady && _session.Current.IsReady && _save.IsLoaded &&
            !string.IsNullOrWhiteSpace(id) && _model.LastOutcomeId == id && _model.LastOutcomeWon;
        public UniTask<OperationResult> ClaimAdAsync(string outcomeId, CancellationToken ct = default) =>
            ClaimAsync(outcomeId, null, ct);

        public UniTask<OperationResult> ConfirmAdAsync(string outcomeId, int displayedMultiplier, CancellationToken ct) =>
            ClaimAsync(outcomeId, displayedMultiplier, ct);

        private async UniTask<OperationResult> ClaimAsync(string id, int? accepted, CancellationToken ct)
        {
            var op = AdOperationId(id);
            var log = _model.Dispatches;
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery, "save_recovery_required", op);
            if (!_model.ResultReady || log == null || !_session.Current.IsReady ||
                _save.CommittedSnapshot?.scopeId != _session.Current.Scope.StorageId || string.IsNullOrWhiteSpace(id))
                return new OperationResult(OperationStatus.Unavailable, "outcome_not_ready");
            // The durable receipt remains authoritative even after the visible result has changed.
            if ((_model.LastOutcomeId == id && _model.AdRewardClaimed) || log.History.HasRewardedOperation(op))
                return new OperationResult(OperationStatus.Completed, receipt: op);
            if (_claiming) return new OperationResult(OperationStatus.Unavailable, "ad_busy");
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);

            var owner = _session.Current;
            var epoch = _save.CommittedSnapshot.epoch;
            var coins = _model.LastOutcomeCoins;
            bool Owns() => _model.ResultReady && _session.IsCurrent(owner) && _save.IsLoaded && !_save.RecoveryRequired &&
                _save.CommittedSnapshot?.scopeId == owner.Scope.StorageId && _save.CommittedSnapshot.epoch == epoch;
            bool SameResult() => Owns() && Current(id) && _model.LastOutcomeCoins == coins && !HasAdReward(id);
            var unresolved = new OperationResult(OperationStatus.PendingRecovery, "reconcile_ad", op);
            _claiming = true;
            try
            {
                if (log.Pending(op))
                {
                    // The kit owns the only observed plan. Recovery must also work after a newer result.
                    try { return (_monetization as IObservedRewardRecovery)?.RetryObservedReward(op) ?? unresolved; }
                    catch (Exception error)
                    {
                        Log.Warning("Result", "Unresolved settlement: " + error.GetType().Name);
                        return unresolved;
                    }
                }
                if (!Current(id)) return new OperationResult(OperationStatus.Unavailable, "outcome_not_ready");
                if (_model.NeedsConfirmation && !accepted.HasValue)
                    return new OperationResult(OperationStatus.Rejected, "confirmation_required");
                var terms = _model.Offer(_config);
                if (!terms.neverDispatched) return unresolved;
                if (!terms.Payable(coins, 0) || op.Length > 256)
                    return new OperationResult(OperationStatus.Rejected, "invalid_bonus");
                if (accepted.HasValue && accepted.Value != terms.multiplier)
                    return new OperationResult(OperationStatus.Rejected, "offer_changed");
                bool enabled;
                try { enabled = _config.GetBool(GameRemoteKeys.ResultRewardEnabled, true); }
                catch (Exception) { enabled = false; }
                if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
                if (!enabled || !SameResult())
                    return new OperationResult(OperationStatus.Unavailable, "stale_or_disabled");

                // Bind an external offer and its dispatch in one confirmed write. A failed or
                // indeterminate reservation cannot cross the provider boundary.
                var reservation = _save.BeginBatch();
                terms.neverDispatched = false;
                reservation.Edit(_model).adTerms = terms;
                reservation.Edit(log).pending.Add(new ResultDispatches.Entry
                    { operationId = op, epoch = epoch, coins = coins, terms = terms });
                var reserved = _save.Commit(reservation).ToOperationResult();
                if (!reserved.Succeeded) return reserved;
                if (!SameResult()) return unresolved;

                bool Prepare(SaveBatch batch)
                {
                    if (!log.Remove(batch, op, epoch)) return false;
                    if (_model.LastOutcomeId == id) batch.Edit(_model).adRewardClaimed = true;
                    _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, terms.extra) }, "ad_result_x3");
                    _quests.PrepareAdvance(batch, "watch_ad", 1);
                    return true;
                }

                OperationResult result;
                log.ActiveOperation = op;
                try { result = await _monetization.ShowRewardedAsync("result_x3", op, Prepare, ct); }
                catch (Exception error)
                {
                    // The adapter may have started the impression. Without a terminal response keep the fence.
                    Log.Warning("Result", "Unresolved reward: " + error.GetType().Name);
                    return unresolved;
                }
                finally { log.ActiveOperation = null; }
                if (result.Succeeded || result.Status == OperationStatus.PendingRecovery) return result;
                if (!Owns() || (result.Reason != "ad_not_dispatched" && result.Reason != "retry_observed_reward" &&
                    !(result.Status == OperationStatus.Rejected && result.Reason == "ad_not_rewarded"))) return unresolved;

                // Definitive denial before display or terminal no-reward. Keep the accepted price.
                var release = _save.BeginBatch();
                if (!log.Remove(release, op, epoch)) return unresolved;
                if (_model.LastOutcomeId == id) release.Edit(_model).adTerms.neverDispatched = true;
                return _save.Commit(release).ToOperationResult().Succeeded ? result : unresolved;
            }
            finally { _claiming = false; }
        }

        public async UniTask<OperationResult> ShareAsync(string outcomeId, string title, CancellationToken ct = default)
        {
            if (!Current(outcomeId) || _save.RecoveryRequired || _sharing) return new OperationResult(OperationStatus.Unavailable, "outcome_not_ready");
            if (HasShareReward(outcomeId)) return new OperationResult(OperationStatus.Completed);
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            var owner = _session.Current; var epoch = _save.CommittedSnapshot.epoch;
            if (_observedShare != null && (!_session.IsCurrent(_shareOwner) || _shareEpoch != epoch)) _observedShare = null;
            _sharing = true;
            try
            {
                if (_observedShare != outcomeId)
                {
                    if (!await _recorder.ShareRecordingAsync(title, new[] { "HCGF", "MiniGame" }, ct))
                        return new OperationResult(OperationStatus.Rejected, "share_not_completed");
                    _observedShare = outcomeId; _shareOwner = owner; _shareEpoch = epoch;
                }
                if (!_session.IsCurrent(owner) || _save.CommittedSnapshot.epoch != epoch || _save.RecoveryRequired || !Current(outcomeId))
                    return new OperationResult(OperationStatus.Unavailable, "stale_outcome");
                // Once success is observed, a canceled UI wait cannot discard the claim's durable commit.
                var batch = _save.BeginBatch(); batch.Edit(_model).shareRewardClaimed = true;
                _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, ShareCoins) }, "share_video");
                var result = _save.Commit(batch).ToOperationResult();
                if (result.Succeeded) _observedShare = null;
                return result;
            }
            catch (OperationCanceledException) { return new OperationResult(OperationStatus.Cancelled); }
            finally { _sharing = false; }
        }
    }
}
