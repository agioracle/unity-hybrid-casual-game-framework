using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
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

        /// <summary>Optional per-request check. Capture identity before callbacks, return null for unrelated placements.</summary>
        [NonSerialized]
        public Func<string, Func<bool>> captureAdGuard;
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

    /// <summary>Retry only the original observed plan. This operation never invokes the ad provider.</summary>
    public interface IObservedRewardRecovery
    {
        OperationResult RetryObservedReward(string operationId);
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
    public sealed class MonetizationService : IMonetizationService, IDisposable, IInterstitialReadiness, IObservedRewardRecovery
    {
        private readonly IAdsService _ads;
        private readonly IPurchaseService _purchases;
        private readonly IPlayerSession _session;
        private bool _rewardBusy;
        private bool _probingAds;
        private bool _stopping;
        private UniTaskCompletionSource _rewardIdle;
        // A successful SDK callback belongs to the original session even after its presenter closes.
        private sealed class ObservedReward
        {
            public string Id;
            public PlayerSessionSnapshot Owner;
            public long Epoch;
            public Func<OperationResult> Commit;
            public bool PlanOverflow;
        }
        private ObservedReward _observed;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly IDisposable _entitlementSubscription;
        private readonly IAdRewardHistory _history;
        private readonly IAdSuppressionPolicy _suppression;
        private readonly MonetizationSettings _settings;
        private readonly IRemoteConfigService _remoteConfig;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly ISaveService _save;
        private readonly ITimeService _time;

        private long? _lastInterstitialAnchorUtc;
        private UniTaskCompletionSource _interstitialIdle;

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
            : this(ads, purchases, session, model, model, settings, remoteConfig, bus, analytics, save, time) { }

        [UnityEngine.Scripting.Preserve]
        public MonetizationService(
            IAdsService ads,
            IPurchaseService purchases,
            IPlayerSession session,
            IAdRewardHistory history,
            IAdSuppressionPolicy suppression,
            MonetizationSettings settings,
            IRemoteConfigService remoteConfig,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save,
            ITimeService time)
        {
            _ads = ads;
            _purchases = purchases; _session = session;
            _history = history ?? throw new ArgumentNullException(nameof(history));
            _suppression = suppression;
            _settings = settings ?? new MonetizationSettings();
            _remoteConfig = remoteConfig;
            _bus = bus;
            _analytics = analytics;
            _save = save;
            _time = time;
            _entitlementSubscription = _suppression?.HasNoAds.Subscribe(owned => { if (owned) _ads.HideBanner(); });
        }

        private UniTask<AdResult> DisplayAsync(string placement, bool rewarded, Func<bool> guard, CancellationToken ct)
        {
            if (_stopping || ct.IsCancellationRequested) return UniTask.FromResult(AdResult.NotReady);
            if (guard != null)
            {
                bool Allowed() => guard() && (rewarded || (!InterstitialDisabled() && !CoolingDown())) &&
                    !_stopping && !ct.IsCancellationRequested;
                if (_ads is IGuardedAdDisplay guarded)
                    return guarded.ShowGuardedAsync(placement, rewarded, Allowed);
                // A legacy facade owns its internal probes. Check at the last boundary we control.
                if (!Allowed()) return UniTask.FromResult(AdResult.NotReady);
            }
            return rewarded ? _ads.ShowRewardedAsync(placement, CancellationToken.None)
                : _ads.ShowInterstitialAsync(placement, CancellationToken.None);
        }

        private bool DisplayBusy => _probingAds || _rewardBusy || _interstitialIdle != null;

        public bool IsRewardedReady(string placement = "default")
        {
            if (_stopping || DisplayBusy) return false;
            _probingAds = true;
            try { return _ads.IsRewardedReady(placement) && !_stopping; }
            finally { _probingAds = false; }
        }

        public async UniTask<OperationResult> ShowRewardedAsync(string placement, string operationId, Func<SaveBatch, bool> prepareReward, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(operationId) || operationId.Length > 256 || prepareReward == null)
                return new OperationResult(OperationStatus.Rejected, "reward_plan_required");
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled, "ad_not_dispatched");
            if (_stopping || _probingAds || _rewardBusy || !_save.IsLoaded || !_session.Current.IsReady) return new OperationResult(OperationStatus.Unavailable, "ad_not_dispatched");
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery, receipt: operationId);
            var owner = _session.Current;
            var snapshot = _save.CommittedSnapshot;
            if (snapshot?.scopeId != owner.Scope.StorageId) return new OperationResult(OperationStatus.Unavailable, "owner_mismatch");
            var epoch = snapshot.epoch;
            _rewardBusy = true;
            _rewardIdle = new UniTaskCompletionSource();
            try
            {
                if (_history.HasRewardedOperation(operationId)) return new OperationResult(OperationStatus.Completed, receipt: operationId);
                if (_interstitialIdle != null) return new OperationResult(OperationStatus.Unavailable, "ad_not_dispatched");
                // Capture the requested outcome before settling another operation can run its notifications.
                // Replaying the same observed reward never needs fresh display eligibility.
                var guard = _observed?.Id == operationId && Owns(_observed) ? null : _settings.captureAdGuard?.Invoke(placement);
                if (_observed != null)
                {
                    var previous = _observed;
                    if (!Owns(previous) || _history.HasRewardedOperation(previous.Id)) _observed = null;
                    else
                    {
                        var recovered = Settle(previous);
                        if (previous.Id == operationId) return recovered;
                        if (!recovered.Succeeded)
                            return new OperationResult(OperationStatus.Unavailable, "retry_observed_reward", previous.Id);
                        // Commit notifications may have switched owners, closed the UI or changed eligibility.
                        if (_stopping || ct.IsCancellationRequested || !Owns(previous))
                            return new OperationResult(OperationStatus.Cancelled, "ad_not_dispatched");
                        if (_save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable, "ad_not_dispatched");
                    }
                }

                var reward = new ObservedReward { Id = operationId, Owner = owner, Epoch = epoch };
                if (_stopping || _save.RecoveryRequired || !Owns(reward))
                    return new OperationResult(OperationStatus.Unavailable, "ad_not_dispatched");
                bool Prepare(SaveBatch batch)
                {
                    // The wallet can fill while the provider owns the impression. Discard the
                    // entire draft and retry the earned plan when there is room again.
                    reward.PlanOverflow = false;
                    try { if (!prepareReward(batch)) return false; }
                    catch (OverflowException) { reward.PlanOverflow = true; return false; }
                    _history.PrepareRewarded(batch, operationId);
                    batch.NotifyAfterCommit(() =>
                    {
                        if (_settings.resetInterstitialCooldownOnRewarded) _lastInterstitialAnchorUtc = _time.UtcNowSeconds;
                        _bus.Publish(new RewardedAdCompletedEvent(placement));
                        _analytics.Track("ad_reward_claimed", new Dictionary<string, object> { ["placement"] = placement ?? string.Empty, ["total_watched"] = _history.RewardedAdsWatched.CurrentValue });
                    });
                    return true;
                }
                reward.Commit = _save is IDeferredLocalCommit deferred
                    ? deferred.DeferLocalCommit(Prepare)
                    : () => CommitCustom(reward, Prepare);
                // From dispatch through the provider's terminal callback the service owns this
                // impression. Closing the view must not detach or reassign its receiver.
                ct.ThrowIfCancellationRequested();
                var result = await DisplayAsync(placement, true, guard, ct);
                if (!Owns(reward))
                    return new OperationResult(OperationStatus.Cancelled, "owner_changed");
                if (result != AdResult.Rewarded)
                {
                    // Only an explicit refusal or pre-display denial proves that no reward was earned.
                    var denied = result == AdResult.Dismissed || result == AdResult.NotReady || result == AdResult.Cooldown;
                    return new OperationResult(OperationStatus.Rejected, denied ? "ad_not_rewarded" : "ad_failed");
                }
                _observed = reward;
                var settlement = Settle(reward);
                // A rejected write delays the commit callback, but the player already watched the ad.
                if (!settlement.Succeeded && _settings.resetInterstitialCooldownOnRewarded)
                    ResetInterstitialCooldown();
                if (!_stopping && settlement.Status == OperationStatus.PendingRecovery)
                    RetryObservedAsync(reward, _lifetime.Token).Forget();
                return settlement;
            }
            catch (OperationCanceledException) { return new OperationResult(OperationStatus.Cancelled); }
            finally { _rewardBusy = false; _rewardIdle.TrySetResult(); }
        }

        private bool Owns(ObservedReward reward)
        {
            if (!_session.IsCurrent(reward.Owner) || !_save.IsLoaded) return false;
            var snapshot = _save.CommittedSnapshot;
            return snapshot?.scopeId == reward.Owner.Scope.StorageId && snapshot.epoch == reward.Epoch;
        }

        private OperationResult CommitCustom(ObservedReward reward, Func<SaveBatch, bool> prepare)
        {
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery);
            var batch = _save.BeginBatch();
            if (!prepare(batch)) return new OperationResult(OperationStatus.Rejected, "plan_rejected");
            if (!Owns(reward)) return new OperationResult(OperationStatus.Cancelled, "owner_changed");
            return _save.Commit(batch).ToOperationResult();
        }

        private OperationResult Settle(ObservedReward reward)
        {
            var result = reward.Commit();
            if (result.Succeeded) _observed = null;
            if (result.Reason == "plan_rejected")
                return reward.PlanOverflow
                    ? new OperationResult(OperationStatus.PendingRecovery, "reward_overflow", reward.Id)
                    : new OperationResult(OperationStatus.Rejected, "reward_plan_rejected");
            // A definite storage rejection leaves no candidate. Retry the original plan, never the SDK.
            if (result.Status == OperationStatus.Rejected)
                return new OperationResult(OperationStatus.PendingRecovery, "reward_not_persisted", reward.Id);
            if (result.Status == OperationStatus.Unavailable)
                return new OperationResult(OperationStatus.PendingRecovery, "reward_not_persisted", reward.Id);
            if (result.Status == OperationStatus.PendingRecovery && result.Receipt == null)
                return new OperationResult(OperationStatus.PendingRecovery, receipt: reward.Id);
            return result;
        }

        public OperationResult RetryObservedReward(string operationId)
        {
            var reward = _observed;
            var unresolved = new OperationResult(OperationStatus.PendingRecovery, "reconcile_ad", operationId);
            if (string.IsNullOrWhiteSpace(operationId) || _stopping || _rewardBusy || _probingAds ||
                !_session.Current.IsReady || !_save.IsLoaded || _save.RecoveryRequired ||
                _save.CommittedSnapshot?.scopeId != _session.Current.Scope.StorageId) return unresolved;
            if (_history.HasRewardedOperation(operationId))
            {
                if (reward?.Id == operationId) _observed = null;
                return new OperationResult(OperationStatus.Completed, receipt: operationId);
            }
            if (reward == null || reward.Id != operationId || !Owns(reward)) return unresolved;
            _rewardBusy = true;
            _rewardIdle = new UniTaskCompletionSource();
            try { return Settle(reward); }
            finally { _rewardBusy = false; _rewardIdle.TrySetResult(); }
        }

        private async UniTask RetryObservedAsync(ObservedReward reward, CancellationToken ct)
        {
            for (var delay = 1; ; delay = Math.Min(30, delay * 2))
            {
                if (await UniTask.Delay(TimeSpan.FromSeconds(delay), ignoreTimeScale: true, cancellationToken: ct).SuppressCancellationThrow()) return;
                if (_stopping || _observed != reward) return;
                if (!Owns(reward)) { _observed = null; return; }
                try
                {
                    if (RetryObservedReward(reward.Id).Status != OperationStatus.PendingRecovery) return;
                }
                catch (Exception error) { Log.Exception(error); return; }
            }
        }

        public UniTask<OperationResult> PurchaseProductAsync(string productId, CancellationToken ct = default)
        {
            if (_purchases == null) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchases_not_installed"));
            if (ct.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (_stopping || !_purchases.AcceptNewPurchases)
                return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "new_purchases_disabled"));
            return _purchases.PurchaseAsync(productId, ct);
        }
        public UniTask<OperationResult> RecoverPendingPurchasesAsync(CancellationToken ct = default)
            => _purchases?.RecoverAsync(ct) ?? UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchases_not_installed"));
        public UniTask<OperationResult> PurchaseNoAdsAsync(string productId = null, CancellationToken ct = default)
        {
            if (!ct.IsCancellationRequested && _purchases != null && _suppression?.HasNoAds.CurrentValue == true)
                return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "already_owned"));
            return PurchaseProductAsync(productId ?? _settings.noAdsEntitlementId, ct);
        }

        // An inspection cannot consume the game gate or start an impression.
        public CapabilityReadiness GetInterstitialReadiness(string placement)
        {
            if (DisplayBusy) return new CapabilityReadiness(CapabilityState.Busy, "ad_showing");
            _probingAds = true;
            try
            {
                if (InterstitialDisabled()) return new CapabilityReadiness(CapabilityState.Disabled, "disabled");
                if (CoolingDown()) return new CapabilityReadiness(CapabilityState.Unavailable, "cooldown");
                return (_ads as IInterstitialReadiness)?.GetInterstitialReadiness(placement)
                    ?? new CapabilityReadiness(CapabilityState.Unavailable, "readiness_unknown");
            }
            finally { _probingAds = false; }
        }

        private bool CoolingDown()
        {
            if (!(_lastInterstitialAnchorUtc is long anchor) || _settings.interstitialMinIntervalSeconds <= 0f) return false;
            var now = _time.UtcNowSeconds;
            // Normalize a backwards clock once, including when an inspection prevents dispatch.
            if (now < anchor) { _lastInterstitialAnchorUtc = now; return true; }
            return now - anchor < _settings.interstitialMinIntervalSeconds;
        }

        public UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default)
        {
            if (_stopping) return UniTask.FromResult(AdResult.Dismissed);
            if (DisplayBusy) return UniTask.FromResult(AdResult.Failed);
            var request = RunInterstitialAsync(placement, ct);
            // Cancellation only detaches a pending wait. Preserve immediate policy and cooldown results.
            return request.Status.IsCompleted() ? request : request.AttachExternalCancellation(ct);
        }

        private bool InterstitialDisabled() => _stopping || _suppression?.HasNoAds.CurrentValue == true ||
            (_remoteConfig != null && !string.IsNullOrEmpty(_settings.interstitialRemoteConfigKey) &&
             !_remoteConfig.GetBool(_settings.interstitialRemoteConfigKey, true));

        private async UniTask<AdResult> RunInterstitialAsync(string placement, CancellationToken ct)
        {
            // Own both policy evaluation and display, even if a custom facade has no busy guard.
            var idle = _interstitialIdle = new UniTaskCompletionSource();
            try
            {
                if (InterstitialDisabled()) return AdResult.Dismissed;
                var guard = _settings.captureAdGuard?.Invoke(placement);
                var gate = _settings.interstitialGate;
                if (gate != null && (!gate(placement) || InterstitialDisabled())) return AdResult.Dismissed;
                if (CoolingDown()) return AdResult.Cooldown;
                ct.ThrowIfCancellationRequested();
                var result = await DisplayAsync(placement, false, guard, ct);
                if (result == AdResult.Rewarded || result == AdResult.Dismissed)
                    _lastInterstitialAnchorUtc = _time.UtcNowSeconds;
                return result;
            }
            finally
            {
                _interstitialIdle = null;
                idle.TrySetResult();
            }
        }

        public void StopAccepting() { if (_stopping) return; _stopping = true; _lifetime.Cancel(); }
        public async UniTask DrainAsync()
        {
            if (_interstitialIdle != null) await _interstitialIdle.Task;
            if (_rewardBusy) await _rewardIdle.Task;
            var reward = _observed;
            if (reward == null || !Owns(reward) || _history.HasRewardedOperation(reward.Id)) { _observed = null; return; }
            if (!Settle(reward).Succeeded)
                throw new InvalidOperationException("An observed reward still requires local settlement.");
        }
        public void Dispose() { StopAccepting(); _lifetime.Dispose(); _entitlementSubscription?.Dispose(); }

        public void ResetInterstitialCooldown() => _lastInterstitialAnchorUtc = _time.UtcNowSeconds;

        public void TryShowBanner(string placement = "default")
        {
            if (_stopping || _suppression?.HasNoAds.CurrentValue == true) return;
            _ads.ShowBanner(placement);
        }
    }
}
