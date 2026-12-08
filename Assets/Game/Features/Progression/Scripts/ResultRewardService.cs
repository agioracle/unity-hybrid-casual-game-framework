using System;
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
    /// <summary>Game policy: reward and claim marker share one commit; old outcomes and owners cannot claim.</summary>
    public sealed class ResultRewardService : IResultRewardService
    {
        private readonly ProgressionModel _model;
        private readonly IEconomyService _economy;
        private readonly IMonetizationService _monetization;
        private readonly IGameRecorderService _recorder;
        private readonly IRemoteConfigService _config;
        private readonly IQuestService _quests;
        private readonly ISaveService _save;
        private readonly IPlayerSession _session;
        private bool _sharing;
        private string _observedShare;
        private PlayerSessionSnapshot _shareOwner;
        private long _shareEpoch;
        [UnityEngine.Scripting.Preserve]
        public ResultRewardService(ProgressionModel model, IEconomyService economy, IMonetizationService monetization,
            IGameRecorderService recorder, IRemoteConfigService config, IQuestService quests, ISaveService save, IPlayerSession session)
        { _model = model; _economy = economy; _monetization = monetization; _recorder = recorder; _config = config; _quests = quests; _save = save; _session = session; }
        public int AdMultiplier => Math.Max(2, _config.GetInt(GameRemoteKeys.ResultAdMultiplier, 3));
        public long ShareCoins => 30;
        public bool HasAdReward(string id) => _model.LastOutcomeId == id && _model.AdRewardClaimed;
        public bool HasShareReward(string id) => _model.LastOutcomeId == id && _model.ShareRewardClaimed;
        private bool Current(string id) => _session.Current.IsReady && _save.IsLoaded && !_save.RecoveryRequired &&
            !string.IsNullOrWhiteSpace(id) && _model.LastOutcomeId == id && _model.LastOutcomeWon;
        public UniTask<OperationResult> ClaimAdAsync(string outcomeId, CancellationToken ct = default)
        {
            if (!Current(outcomeId)) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "outcome_not_ready"));
            if (HasAdReward(outcomeId)) return UniTask.FromResult(new OperationResult(OperationStatus.Completed));
            var extra = checked(_model.LastOutcomeCoins * (AdMultiplier - 1L));
            return _monetization.ShowRewardedAsync("result_x3", "result:" + outcomeId, batch =>
            {
                // Monetization fences the captured owner/epoch and deduplicates this stable outcome ID.
                // A newer result may replace the visible projection while the ad is open; it must not erase an earned reward.
                var draft = batch.Edit(_model);
                if (draft.lastOutcomeId == outcomeId) draft.adRewardClaimed = true;
                _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, extra) }, "ad_result_x3");
                _quests.PrepareAdvance(batch, "watch_ad", 1);
                return true;
            }, ct);
        }
        public async UniTask<OperationResult> ShareAsync(string outcomeId, string title, CancellationToken ct = default)
        {
            if (!Current(outcomeId) || _sharing) return new OperationResult(OperationStatus.Unavailable, "outcome_not_ready");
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
                if (!_session.IsCurrent(owner) || _save.CommittedSnapshot.epoch != epoch || !Current(outcomeId))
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
