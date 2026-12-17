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
        // A successful SDK callback belongs to the original session even after its presenter closes.
        private sealed class ObservedReward
        {
            public string Id;
            public PlayerSessionSnapshot Owner;
            public long Epoch;
            public Func<OperationResult> Commit;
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

        public bool IsRewardedReady(string placement = "default") => !_stopping && _ads.IsRewardedReady(placement);

        public async UniTask<OperationResult> ShowRewardedAsync(string placement, string operationId, Func<SaveBatch, bool> prepareReward, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(operationId) || operationId.Length > 256 || prepareReward == null)
                return new OperationResult(OperationStatus.Rejected, "reward_plan_required");
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (_stopping || _rewardBusy || !_save.IsLoaded || !_session.Current.IsReady) return new OperationResult(OperationStatus.Unavailable);
            if (_history.HasRewardedOperation(operationId)) return new OperationResult(OperationStatus.Completed, receipt: operationId);
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery, receipt: operationId);
            var owner = _session.Current;
            var epoch = _save.CommittedSnapshot.epoch;
            _rewardBusy = true;
            _rewardIdle = new UniTaskCompletionSource();
            try
            {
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
                        if (_stopping || ct.IsCancellationRequested || !_session.IsCurrent(owner) || _save.CommittedSnapshot.epoch != epoch)
                            return new OperationResult(OperationStatus.Cancelled);
                        if (_save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable);
                    }
                }

                var reward = new ObservedReward { Id = operationId, Owner = owner, Epoch = epoch };
                bool Prepare(SaveBatch batch)
                {
                    if (!prepareReward(batch)) return false;
                    _history.PrepareRewarded(batch, operationId);
                    batch.NotifyAfterCommit(() =>
                    {
                        if (_settings.resetInterstitialCooldownOnRewarded) _lastInterstitialAnchorUtc = _time.UtcNowSeconds;
                        _bus.Publish(new RewardedAdCompletedEvent(placement));
                        _analytics.Track("ad_reward_claimed", new Dictionary<string, object> { ["placement"] = placement ?? string.Empty, ["total_watched"] = _history.RewardedAdsWatched.CurrentValue });
                    });
                    return true;
                }
                reward.Commit = _save is SaveService local ? local.DeferLocalCommit(Prepare) : () => CommitCustom(Prepare);
                // From dispatch through the provider's terminal callback the service owns this
                // impression. Closing the view must not detach or reassign its receiver.
                ct.ThrowIfCancellationRequested();
                var result = await _ads.ShowRewardedAsync(placement, CancellationToken.None);
                if (!Owns(reward))
                    return new OperationResult(OperationStatus.Cancelled, "owner_changed");
                if (result != AdResult.Rewarded) return new OperationResult(OperationStatus.Rejected, "ad_not_rewarded");
                _observed = reward;
                var settlement = Settle(reward);
                if (!_stopping && settlement.Status == OperationStatus.PendingRecovery)
                    RetryObservedAsync(reward, _lifetime.Token).Forget();
                return settlement;
            }
            catch (OperationCanceledException) { return new OperationResult(OperationStatus.Cancelled); }
            finally { _rewardBusy = false; _rewardIdle.TrySetResult(); }
        }

        private bool Owns(ObservedReward reward) => _session.IsCurrent(reward.Owner) && _save.CommittedSnapshot.epoch == reward.Epoch;

        private OperationResult CommitCustom(Func<SaveBatch, bool> prepare)
        {
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.PendingRecovery);
            var batch = _save.BeginBatch();
            return prepare(batch) ? _save.Commit(batch).ToOperationResult() : new OperationResult(OperationStatus.Rejected, "plan_rejected");
        }

        private OperationResult Settle(ObservedReward reward)
        {
            var result = reward.Commit();
            if (result.Succeeded) _observed = null;
            if (result.Reason == "plan_rejected") return new OperationResult(OperationStatus.Rejected, "reward_plan_rejected");
            // A definite storage rejection leaves no candidate. Retry the original plan, never the SDK.
            if (result.Status == OperationStatus.Rejected)
                return new OperationResult(OperationStatus.PendingRecovery, "reward_not_persisted", reward.Id);
            if (result.Status == OperationStatus.PendingRecovery && result.Receipt == null)
                return new OperationResult(OperationStatus.PendingRecovery, receipt: reward.Id);
            return result;
        }

        private async UniTask RetryObservedAsync(ObservedReward reward, CancellationToken ct)
        {
            for (var delay = 1; ; delay = Math.Min(30, delay * 2))
            {
                if (await UniTask.Delay(TimeSpan.FromSeconds(delay), ignoreTimeScale: true, cancellationToken: ct).SuppressCancellationThrow()) return;
                if (_stopping || _observed != reward) return;
                if (!Owns(reward) || _history.HasRewardedOperation(reward.Id)) { _observed = null; return; }
                if (_rewardBusy || _save.RecoveryRequired) continue;
                _rewardBusy = true;
                _rewardIdle = new UniTaskCompletionSource();
                try
                {
                    if (Settle(reward).Status != OperationStatus.PendingRecovery) return;
                }
                catch (Exception error) { Log.Exception(error); return; }
                finally { _rewardBusy = false; _rewardIdle.TrySetResult(); }
            }
        }

        public UniTask<OperationResult> PurchaseProductAsync(string productId, CancellationToken ct = default)
            => _purchases?.PurchaseAsync(productId, ct) ?? UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchases_not_installed"));
        public UniTask<OperationResult> RecoverPendingPurchasesAsync(CancellationToken ct = default)
            => _purchases?.RecoverAsync(ct) ?? UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "purchases_not_installed"));
        public UniTask<OperationResult> PurchaseNoAdsAsync(string productId = null, CancellationToken ct = default)
            => PurchaseProductAsync(productId ?? _settings.noAdsEntitlementId, ct);

        public async UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default)
        {
            if (_stopping || _suppression?.HasNoAds.CurrentValue == true) return AdResult.Dismissed;
            if (_remoteConfig != null && !string.IsNullOrEmpty(_settings.interstitialRemoteConfigKey) &&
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

        public void StopAccepting() { if (_stopping) return; _stopping = true; _lifetime.Cancel(); }
        public async UniTask DrainAsync()
        {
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
