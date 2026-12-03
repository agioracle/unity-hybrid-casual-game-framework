using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Events;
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

    [Serializable]
    public sealed class MonetizationSaveDto
    {
        public int version = 2;
        public List<string> ownedEntitlements = new List<string>();
        public int totalRewardedAdsWatched;
        public int totalPurchases;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class MonetizationModel : SaveableModel<MonetizationSaveDto>, IDisposable
    {
        private readonly MonetizationSettings _settings;
        private readonly Dictionary<string, ReactiveProperty<bool>> _entitlements =
            new Dictionary<string, ReactiveProperty<bool>>(4, StringComparer.Ordinal);
        private readonly ReactiveProperty<int> _rewardedAdsWatched = new ReactiveProperty<int>(0);

        [UnityEngine.Scripting.Preserve]
        public MonetizationModel(MonetizationSettings settings)
        {
            _settings = settings ?? new MonetizationSettings();
        }

        public override string SaveKey => "tpl.monetization";

        public ReadOnlyReactiveProperty<bool> HasNoAds => ObserveEntitlement(_settings.noAdsEntitlementId);
        public ReadOnlyReactiveProperty<int> RewardedAdsWatched => _rewardedAdsWatched;
        public int TotalPurchases => Data.totalPurchases;

        public ReadOnlyReactiveProperty<bool> ObserveEntitlement(string entitlementId) => GetOrCreateEntitlement(entitlementId);
        public bool HasEntitlement(string entitlementId) => GetOrCreateEntitlement(entitlementId).CurrentValue;

        internal void GrantEntitlement(string entitlementId)
        {
            if (string.IsNullOrEmpty(entitlementId)) return;
            var prop = GetOrCreateEntitlement(entitlementId);
            if (prop.CurrentValue) return;
            prop.Value = true;
            MarkDirty();
        }

        internal void RestoreEntitlements(IEnumerable<string> entitlementIds)
        {
            if (entitlementIds == null) return;
            var changed = false;
            foreach (var id in entitlementIds)
            {
                if (string.IsNullOrEmpty(id)) continue;
                var prop = GetOrCreateEntitlement(id);
                if (!prop.CurrentValue)
                {
                    prop.Value = true;
                    changed = true;
                }
            }
            if (changed) MarkDirty();
        }

        internal void RecordRewardedAd()
        {
            _rewardedAdsWatched.Value++;
            MarkDirty();
        }

        internal void RecordPurchase()
        {
            Data.totalPurchases++;
            MarkDirty();
        }

        protected override void OnLoaded()
        {
            foreach (var prop in _entitlements.Values) prop.Value = false;
            if (Data.ownedEntitlements != null)
            {
                for (var i = 0; i < Data.ownedEntitlements.Count; i++)
                {
                    var id = Data.ownedEntitlements[i];
                    if (!string.IsNullOrEmpty(id)) GetOrCreateEntitlement(id).Value = true;
                }
            }
            _rewardedAdsWatched.Value = Data.totalRewardedAdsWatched;
        }

        protected override void OnBeforeSave()
        {
            Data.ownedEntitlements.Clear();
            foreach (var kv in _entitlements)
            {
                if (kv.Value.CurrentValue) Data.ownedEntitlements.Add(kv.Key);
            }
            Data.totalRewardedAdsWatched = _rewardedAdsWatched.CurrentValue;
        }

        public void Dispose()
        {
            foreach (var prop in _entitlements.Values) prop.Dispose();
            _entitlements.Clear();
            _rewardedAdsWatched.Dispose();
        }

        private ReactiveProperty<bool> GetOrCreateEntitlement(string entitlementId)
        {
            var key = string.IsNullOrEmpty(entitlementId) ? _settings.noAdsEntitlementId : entitlementId;
            if (!_entitlements.TryGetValue(key, out var prop))
            {
                prop = new ReactiveProperty<bool>(false);
                _entitlements.Add(key, prop);
            }
            return prop;
        }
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

        /// <summary>
        /// Unified rewarded-ad entry point for any reward type (currency grant, revive, skill reroll, speed-up, x2 claim).
        /// Records counters, publishes <see cref="RewardedAdCompletedEvent"/>, tracks analytics, and optionally resets interstitial cooldown.
        /// </summary>
        UniTask<bool> ShowRewardedAsync(string placement = "default", Action onRewarded = null, CancellationToken ct = default);

        /// <summary>
        /// Generic IAP purchase flow supporting consumables and non-consumable entitlements.
        /// </summary>
        UniTask<PurchaseResult> PurchaseProductAsync(
            string productId,
            bool isEntitlement = false,
            Action onGranted = null,
            CancellationToken ct = default);

        UniTask<bool> PurchaseNoAdsAsync(string productId = null, CancellationToken ct = default);
        void RestoreEntitlements(IEnumerable<string> entitlementIds);

        UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default);
        void ResetInterstitialCooldown();
        void TryShowBanner(string placement = "default");
    }

    /// <summary>
    /// Policy-free IAA + IAP domain service decoupled from concrete Economy models.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class MonetizationService : IMonetizationService
    {
        private readonly IAdsService _ads;
        private readonly IIapService _iap;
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
            IIapService iap,
            MonetizationModel model,
            MonetizationSettings settings,
            IRemoteConfigService remoteConfig,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save,
            ITimeService time)
        {
            _ads = ads;
            _iap = iap;
            _model = model;
            _settings = settings ?? new MonetizationSettings();
            _remoteConfig = remoteConfig;
            _bus = bus;
            _analytics = analytics;
            _save = save;
            _time = time;
        }

        public bool IsRewardedReady(string placement = "default") => _ads.IsRewardedReady(placement);

        public async UniTask<bool> ShowRewardedAsync(string placement = "default", Action onRewarded = null, CancellationToken ct = default)
        {
            var result = await _ads.ShowRewardedAsync(placement, ct);
            if (result != AdResult.Rewarded) return false;

            _model.RecordRewardedAd();
            if (_settings.resetInterstitialCooldownOnRewarded)
            {
                _lastInterstitialAnchorUtc = _time.UtcNowSeconds;
            }

            onRewarded?.Invoke();
            _save.SaveDirty();
            _bus.Publish(new RewardedAdCompletedEvent(placement));
            _analytics.Track("ad_reward_claimed", new Dictionary<string, object>
            {
                ["placement"] = placement ?? string.Empty,
                ["total_watched"] = _model.RewardedAdsWatched.CurrentValue,
            });
            return true;
        }

        public async UniTask<PurchaseResult> PurchaseProductAsync(
            string productId,
            bool isEntitlement = false,
            Action onGranted = null,
            CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(productId)) return new PurchaseResult(false, productId, error: "empty_product_id");

            var res = await _iap.PurchaseAsync(productId, ct);
            if (!res.Success) return res;

            _model.RecordPurchase();
            if (isEntitlement)
            {
                _model.GrantEntitlement(productId);
                if (productId == _settings.noAdsEntitlementId) _ads.HideBanner();
                _bus.Publish(new EntitlementGrantedEvent(productId));
            }

            onGranted?.Invoke();
            _save.SaveDirty();
            _analytics.Track("iap_purchase", new Dictionary<string, object>
            {
                ["product_id"] = productId,
                ["tx_id"] = res.TransactionId ?? string.Empty,
            });
            return res;
        }

        public async UniTask<bool> PurchaseNoAdsAsync(string productId = null, CancellationToken ct = default)
        {
            var targetId = string.IsNullOrEmpty(productId) ? _settings.noAdsEntitlementId : productId;
            var res = await PurchaseProductAsync(targetId, isEntitlement: true, onGranted: null, ct: ct);
            if (res.Success && targetId != _settings.noAdsEntitlementId)
            {
                _model.GrantEntitlement(_settings.noAdsEntitlementId);
                _ads.HideBanner();
                _save.SaveDirty();
            }
            return res.Success;
        }

        public void RestoreEntitlements(IEnumerable<string> entitlementIds)
        {
            _model.RestoreEntitlements(entitlementIds);
            if (_model.HasNoAds.CurrentValue) _ads.HideBanner();
            _save.SaveDirty();
        }

        public async UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default)
        {
            if (_model.HasNoAds.CurrentValue) return AdResult.Dismissed;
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

        public void ResetInterstitialCooldown() => _lastInterstitialAnchorUtc = _time.UtcNowSeconds;

        public void TryShowBanner(string placement = "default")
        {
            if (_model.HasNoAds.CurrentValue) return;
            _ads.ShowBanner(placement);
        }
    }
}
