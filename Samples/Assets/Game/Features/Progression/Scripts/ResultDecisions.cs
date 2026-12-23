using System;
using System.Collections.Generic;
using Game.Core;
using Game.Core.Configs;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;

namespace Game.Features.Progression
{
    /// <summary>Capture result identity once. Decisions never grant, order or display anything.</summary>
    public sealed class ResultDecisions : IResultDecisions
    {
        private readonly ProgressionModel _model;
        private readonly IPlayerSession _session;
        private readonly ISaveService _save;
        private readonly IMonetizationService _ads;
        private readonly IAdSuppressionPolicy _suppression;
        private readonly IRemoteConfigService _remote;
        private readonly MonetizationSettings _settings;
        private readonly IConfigService _config;
        private readonly IPurchaseService _store;

        private readonly IAdRewardHistory _history;
        private readonly InventoryModel _inventory;

        [UnityEngine.Scripting.Preserve]
        public ResultDecisions(ProgressionModel model, IPlayerSession session, ISaveService save,
            IMonetizationService ads, IAdSuppressionPolicy suppression, IRemoteConfigService remote,
            MonetizationSettings settings, IConfigService config, IEnumerable<IPurchaseService> purchases)
            : this(model, session, save, ads, suppression, remote, settings, config, purchases,
                suppression as IAdRewardHistory, null) { }

        [UnityEngine.Scripting.Preserve]
        public ResultDecisions(ProgressionModel model, IPlayerSession session, ISaveService save,
            IMonetizationService ads, IAdSuppressionPolicy suppression, IRemoteConfigService remote,
            MonetizationSettings settings, IConfigService config, IEnumerable<IPurchaseService> purchases,
            IAdRewardHistory history, InventoryModel inventory)
        {
            _history = history;
            _inventory = inventory;
            _model = model;
            _session = session;
            _save = save;
            _ads = ads;
            _suppression = suppression;
            _remote = remote;
            _settings = settings;
            _config = config;
            foreach (var service in purchases) _store = service;
        }

        public Func<bool, ResultDecision> ForResult(LevelOutcomeArgs outcome) => Capture(outcome, probe: true);

        // Run inside the occupied platform slot. Re-probing here would always report busy.
        public Func<bool> CaptureAdGuard(string placement)
        {
            if (placement != "post_level" && placement != "result_x3") return null;
            if (string.IsNullOrEmpty(_model.LastOutcomeId)) return () => false;
            var outcome = new LevelOutcomeArgs(_model.LastOutcomeWon, _model.LastOutcomeCoins, _model.LastOutcomeId);
            var validate = Capture(outcome, probe: false);
            return placement == "post_level"
                ? () => validate(true).Action == ResultAction.Interstitial
                : () => validate(false).Action == ResultAction.RewardEntry;
        }

        private Func<bool, ResultDecision> Capture(LevelOutcomeArgs outcome, bool probe)
        {
            var owner = _session.Current;
            var epoch = _save.CommittedSnapshot?.epoch;
            var operationId = ResultRewardService.AdOperationId(outcome.OutcomeId);
            bool Current()
            {
                if (!_model.ResultReady || !owner.IsReady || !_session.IsCurrent(owner) || !_save.IsLoaded || _save.RecoveryRequired) return false;
                var snapshot = _save.CommittedSnapshot;
                return snapshot?.scopeId == owner.Scope.StorageId && snapshot.epoch == epoch &&
                    !string.IsNullOrWhiteSpace(outcome.OutcomeId) && _model.LastOutcomeId == outcome.OutcomeId &&
                    _model.LastOutcomeWon == outcome.Won && _model.LastOutcomeCoins == outcome.BaseCoins;
            }

            bool EligibleReward()
            {
                var terms = _model.Offer(_remote);
                var log = _model.Dispatches;
                if (log == null || operationId.Length > 256) return false;
                return (probe ? terms.neverDispatched : !terms.neverDispatched &&
                    log.ActiveOperation == operationId && log.Pending(operationId)) &&
                    terms.Payable(outcome.BaseCoins, _inventory?.Get(ItemIds.Coin) ?? 0);
            }

            ResultDecision Evaluate(bool leaving)
            {
                if (!Current()) return ResultDecision.Skip("stale_result");
                var offer = !leaving && !outcome.Won;
                var key = leaving ? _settings.interstitialRemoteConfigKey :
                    offer ? GameRemoteKeys.ResultOfferEnabled : GameRemoteKeys.ResultRewardEnabled;
                var enabled = (string.IsNullOrEmpty(key) || _remote.GetBool(key, true)) &&
                    (!offer || _store?.AcceptNewPurchases == true);
                var claimed = _model.AdRewardClaimed || _history?.HasRewardedOperation(operationId) == true;
                var eligible = leaving || (offer
                    ? owner.IsAuthenticated && _config.TryGet<ShopConfigTable>(out var table) &&
                        table.FindById("remove_ads")?.isNoAdsIap == true
                    : claimed || EligibleReward());
                var moment = leaving ? ResultMoment.Continue : offer ? ResultMoment.Defeat : ResultMoment.Victory;
                var noAds = _suppression.HasNoAds.CurrentValue;
                if (!Current()) return ResultDecision.Skip("stale_result");
                return ResultDecision.Choose(moment, _model.IsTutorialResult, claimed, noAds, enabled, eligible);
            }

            return leaving =>
            {
                // Avoid calling an adapter for an ineligible opportunity. A probe may synchronously
                // change account, entitlement or switches, so validate the same capture again.
                try
                {
                    var candidate = Evaluate(leaving);
                    if (!probe || candidate.Action == ResultAction.Skip) return candidate;
                    var readiness = Probe(candidate.Action);
                    return Evaluate(leaving).WhenReady(readiness);
                }
                catch (Exception error)
                {
                    Log.Warning("Result", "Unavailable opportunity: " + error.GetType().Name);
                    return ResultDecision.Skip("probe_failed");
                }
            };
        }

        private CapabilityReadiness Probe(ResultAction action)
        {
            if (action == ResultAction.RewardEntry)
                return _ads.IsRewardedReady("result_x3") ? new CapabilityReadiness(CapabilityState.Ready)
                    : new CapabilityReadiness(CapabilityState.Unavailable, "reward_not_ready");
            var state = action == ResultAction.Interstitial
                ? (_ads as IInterstitialReadiness)?.GetInterstitialReadiness("post_level")
                : (_store as IPurchaseReadiness)?.NewPurchaseReadiness;
            return state ?? new CapabilityReadiness(CapabilityState.Unavailable, "readiness_unknown");
        }
    }
}
