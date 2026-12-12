using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Platform;
using HCGF.Save;
using R3;

namespace HCGF.Template.Monetization
{
    [Serializable]
    public sealed class MonetizationSettings
    {
        public string noAdsEntitlementId = "remove_ads";
        public string interstitialRemoteConfigKey = "ads.interstitial_enabled";
        public float interstitialMinIntervalSeconds = 45f;
        public bool resetInterstitialCooldownOnRewarded = true;

        /// <summary>
        /// Optional game-level gate for interstitials (e.g. suppress ads during first N tutorial levels).
        /// Receives the placement name; return false to skip showing the interstitial.
        /// </summary>
        [NonSerialized]
        public Func<string, bool> interstitialGate;
    }

    public readonly struct RewardedAdCompletedEvent
    {
        public readonly string Placement;
        public RewardedAdCompletedEvent(string placement) => Placement = placement;
    }

    public readonly struct EntitlementGrantedEvent
    {
        public readonly string EntitlementId;
        public EntitlementGrantedEvent(string entitlementId) => EntitlementId = entitlementId;
    }

    public interface IMonetizationService
    {
        bool IsRewardedReady(string placement = "default");

        /// <summary>Stable operation ID and synchronous detached reward preparation. Without a replayable adapter receipt, uncommitted ad rewards are session-scoped.</summary>
        UniTask<OperationResult> ShowRewardedAsync(string placement, string operationId, Func<SaveBatch, bool> prepareReward, CancellationToken ct = default);
        UniTask<OperationResult> PurchaseProductAsync(string productId, CancellationToken ct = default);
        UniTask<OperationResult> PurchaseNoAdsAsync(string productId = null, CancellationToken ct = default);
        UniTask<OperationResult> RecoverPendingPurchasesAsync(CancellationToken ct = default);

        UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default);
        void ResetInterstitialCooldown();
        void TryShowBanner(string placement = "default");
    }

    /// <summary>
    /// Policy-free IAA + IAP domain service decoupled from concrete Economy models.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class MonetizationService : IMonetizationService, IDisposable
    {
        private readonly IAdsService _ads;
        private readonly IPurchaseService _purchases;
        private readonly IPlayerSession _session;
        private bool _rewardBusy;
        private bool _stopping;
        private UniTaskCompletionSource _rewardIdle;
        private string _observedReward;
        private PlayerSessionSnapshot _rewardOwner;
        private long _rewardEpoch;
        private Func<SaveBatch, bool> _rewardPlan;
        private readonly IDisposable _entitlementSubscription;
        private readonly MonetizationModel _model;
        private readonly MonetizationSettings _settings;
        private readonly IRemoteConfigService _remoteConfig;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly ISaveService _save;
        private readonly ITimeService _time;

        private long _lastInterstitialAnchorUtc = -1;

        [UnityEngine.Scripting.Preserve]
        public MonetizationService(
            IAdsService ads,
            IPurchaseService purchases,
            IPlayerSession session,
            MonetizationModel model,
            MonetizationSettings settings,
            IRemoteConfigService remoteConfig,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save,
            ITimeService time)
        {
            _ads = ads;
            _purchases = purchases; _session = session;
            _model = model;
            _settings = settings ?? new MonetizationSettings();
            _remoteConfig = remoteConfig;
            _bus = bus;
            _analytics = analytics;
            _save = save;
            _time = time;
            _entitlementSubscription = _model.HasNoAds.Subscribe(owned => { if (owned) _ads.HideBanner(); });
        }

        public bool IsRewardedReady(string placement = "default") => !_stopping && _ads.IsRewardedReady(placement);

        public async UniTask<OperationResult> ShowRewardedAsync(string placement, string operationId, Func<SaveBatch, bool> prepareReward, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(operationId) || operationId.Length > 256 || prepareReward == null)
                return new OperationResult(OperationStatus.Rejected, "reward_plan_required");
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (_stopping || _rewardBusy || !_save.IsLoaded || !_session.Current.IsReady) return new OperationResult(OperationStatus.Unavailable);
            if (_observedReward != null && _model.HasRewardedOperation(_observedReward)) { _observedReward = null; _rewardPlan = null; }
            if (_model.HasRewardedOperation(operationId)) return new OperationResult(OperationStatus.Completed, receipt: operationId);
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery, receipt: operationId);
            if (_observedReward != null && (!_session.IsCurrent(_rewardOwner) || _save.CommittedSnapshot.epoch != _rewardEpoch)) _observedReward = null;
            if (_observedReward != null && _observedReward != operationId) return new OperationResult(OperationStatus.PendingRecovery, "retry_observed_reward", _observedReward);
            _rewardBusy = true; _rewardIdle = new UniTaskCompletionSource();
            try
            {
                if (_observedReward == null)
                {
                    _rewardOwner = _session.Current; _rewardEpoch = _save.CommittedSnapshot.epoch; _rewardPlan = prepareReward;
                    var result = await _ads.ShowRewardedAsync(placement, ct);
                    if (_stopping || !_session.IsCurrent(_rewardOwner) || _save.CommittedSnapshot.epoch != _rewardEpoch)
                        return new OperationResult(OperationStatus.Cancelled, "owner_changed");
                    if (result != AdResult.Rewarded) return new OperationResult(OperationStatus.Rejected, "ad_not_rewarded");
                    _observedReward = operationId;
                }
                // A different write can become ambiguous while the SDK is presenting the ad.
                if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery, receipt: operationId);
                // UI cancellation after the SDK reward never cancels this synchronous durable commit.
                var batch = _save.BeginBatch();
                if (!_rewardPlan(batch)) return new OperationResult(OperationStatus.Rejected, "reward_plan_rejected");
                _model.PrepareRewarded(batch, operationId);
                batch.NotifyAfterCommit(() =>
                {
                    if (_settings.resetInterstitialCooldownOnRewarded) _lastInterstitialAnchorUtc = _time.UtcNowSeconds;
                    _bus.Publish(new RewardedAdCompletedEvent(placement));
                    _analytics.Track("ad_reward_claimed", new Dictionary<string, object> { ["placement"] = placement ?? string.Empty, ["total_watched"] = _model.RewardedAdsWatched.CurrentValue });
                });
                var committed = _save.Commit(batch).ToOperationResult();
                if (committed.Succeeded) _observedReward = null;
                return committed;
            }
            catch (OperationCanceledException) { return new OperationResult(OperationStatus.Cancelled); }
            finally { _rewardBusy = false; _rewardIdle.TrySetResult(); }
        }
        public UniTask<OperationResult> PurchaseProductAsync(string productId, CancellationToken ct = default)
            => _purchases?.PurchaseAsync(productId, ct) ?? UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchases_not_installed"));
        public UniTask<OperationResult> RecoverPendingPurchasesAsync(CancellationToken ct = default)
            => _purchases?.RecoverAsync(ct) ?? UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchases_not_installed"));
        public UniTask<OperationResult> PurchaseNoAdsAsync(string productId = null, CancellationToken ct = default)
            => PurchaseProductAsync(productId ?? _settings.noAdsEntitlementId, ct);

        public async UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default)
        {
            if (_stopping || _model.HasNoAds.CurrentValue) return AdResult.Dismissed;
            if (!string.IsNullOrEmpty(_settings.interstitialRemoteConfigKey) &&
                !_remoteConfig.GetBool(_settings.interstitialRemoteConfigKey, true))
            {
                return AdResult.Dismissed;
            }
            if (_settings.interstitialGate != null && !_settings.interstitialGate(placement))
            {
                return AdResult.Dismissed;
            }
            var nowUtc = _time.UtcNowSeconds;
            if (_lastInterstitialAnchorUtc >= 0 && _settings.interstitialMinIntervalSeconds > 0f)
            {
                // Clamp backward clock drift so rolling back device time never freezes interstitials indefinitely.
                if (nowUtc < _lastInterstitialAnchorUtc)
                {
                    _lastInterstitialAnchorUtc = nowUtc;
                }

                var elapsed = nowUtc - _lastInterstitialAnchorUtc;
                if (elapsed < _settings.interstitialMinIntervalSeconds)
                {
                    return AdResult.Cooldown;
                }
            }

            var result = await _ads.ShowInterstitialAsync(placement, ct);
            if (result == AdResult.Rewarded || result == AdResult.Dismissed)
            {
                _lastInterstitialAnchorUtc = _time.UtcNowSeconds;
            }
            return result;
        }

        public void StopAccepting() => _stopping = true;
        public UniTask DrainAsync() => _rewardBusy ? _rewardIdle.Task : UniTask.CompletedTask;
        public void Dispose() { StopAccepting(); _entitlementSubscription.Dispose(); }

        public void ResetInterstitialCooldown() => _lastInterstitialAnchorUtc = _time.UtcNowSeconds;

        public void TryShowBanner(string placement = "default")
        {
            if (_stopping || _model.HasNoAds.CurrentValue) return;
            _ads.ShowBanner(placement);
        }
    }
}
