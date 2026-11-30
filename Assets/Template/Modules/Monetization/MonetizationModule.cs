using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Config;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using R3;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Monetization
{
    [Serializable]
    public sealed class MonetizationSaveDto
    {
        public int version = 1;
        public bool hasNoAds;
        public int totalRewardedAdsWatched;
        public int totalPurchases;
    }

    [Preserve]
    public sealed class MonetizationModel : SaveableModel<MonetizationSaveDto>, IDisposable
    {
        private readonly ReactiveProperty<bool> _hasNoAds = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<int> _rewardedAdsWatched = new ReactiveProperty<int>(0);

        public override string SaveKey => "tpl.monetization";

        public ReadOnlyReactiveProperty<bool> HasNoAds => _hasNoAds;
        public ReadOnlyReactiveProperty<int> RewardedAdsWatched => _rewardedAdsWatched;
        public int TotalPurchases => Data.totalPurchases;

        internal void GrantNoAds()
        {
            if (_hasNoAds.CurrentValue) return;
            _hasNoAds.Value = true;
            MarkDirty();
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
            _hasNoAds.Value = Data.hasNoAds;
            _rewardedAdsWatched.Value = Data.totalRewardedAdsWatched;
        }

        protected override void OnBeforeSave()
        {
            Data.hasNoAds = _hasNoAds.CurrentValue;
            Data.totalRewardedAdsWatched = _rewardedAdsWatched.CurrentValue;
        }

        public void Dispose()
        {
            _hasNoAds.Dispose();
            _rewardedAdsWatched.Dispose();
        }
    }

    public readonly struct RewardedAdCompletedEvent
    {
        public readonly string Placement;
        public RewardedAdCompletedEvent(string placement) => Placement = placement;
    }

    public interface IMonetizationService
    {
        bool IsRewardedReady(string placement = "default");
        UniTask<bool> ClaimAdRewardAsync(ItemStack reward, string placement = "reward_multiply", CancellationToken ct = default);
        UniTask<bool> PurchaseNoAdsAsync(string productId = "remove_ads", CancellationToken ct = default);
        UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default);
        void TryShowBanner(string placement = "default");
    }

    /// <summary>
    /// Unified IAA + IAP domain service (rewarded ad claims, NoAds IAP, and RemoteConfig/NoAds-gated interstitials).
    /// Direct service methods keep call stacks transparent and eliminate per-action CommandBus generic codegen.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class MonetizationService : IMonetizationService
    {
        private readonly IAdsService _ads;
        private readonly IIapService _iap;
        private readonly MonetizationModel _model;
        private readonly IEconomyService _economy;
        private readonly IRemoteConfigService _remoteConfig;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly ISaveService _save;

        [Inject]
        public MonetizationService(
            IAdsService ads,
            IIapService iap,
            MonetizationModel model,
            IEconomyService economy,
            IRemoteConfigService remoteConfig,
            IEventBus bus,
            IAnalyticsService analytics,
            ISaveService save)
        {
            _ads = ads;
            _iap = iap;
            _model = model;
            _economy = economy;
            _remoteConfig = remoteConfig;
            _bus = bus;
            _analytics = analytics;
            _save = save;
        }

        public bool IsRewardedReady(string placement = "default") => _ads.IsRewardedReady(placement);

        public async UniTask<bool> ClaimAdRewardAsync(ItemStack reward, string placement = "reward_multiply", CancellationToken ct = default)
        {
            var result = await _ads.ShowRewardedAsync(placement, ct);
            if (result != AdResult.Rewarded) return false;

            _model.RecordRewardedAd();
            _economy.Grant(reward.ItemId, reward.Amount, $"ad_{placement}");
            _save.SaveDirty();
            _bus.Publish(new RewardedAdCompletedEvent(placement));
            return true;
        }

        public async UniTask<bool> PurchaseNoAdsAsync(string productId = "remove_ads", CancellationToken ct = default)
        {
            var res = await _iap.PurchaseAsync(productId, ct);
            if (!res.Success) return false;

            _model.GrantNoAds();
            _model.RecordPurchase();
            _ads.HideBanner();
            _save.SaveDirty();
            _analytics.Track("iap_purchase", new Dictionary<string, object>
            {
                ["product_id"] = productId,
                ["tx_id"] = res.TransactionId ?? string.Empty,
            });
            return true;
        }

        public UniTask<AdResult> TryShowInterstitialAsync(string placement = "post_level", CancellationToken ct = default)
        {
            if (_model.HasNoAds.CurrentValue || !_remoteConfig.GetBool("ads.interstitial_enabled", true))
                return UniTask.FromResult(AdResult.Dismissed);

            return _ads.TryShowInterstitialAsync(placement, ct);
        }

        public void TryShowBanner(string placement = "default")
        {
            if (_model.HasNoAds.CurrentValue) return;
            _ads.ShowBanner(placement);
        }
    }

    /// <summary>Zero-intrusion funnel analytics listener subscribing to Economy events.</summary>
    [UnityEngine.Scripting.Preserve]
    internal sealed class EconomyAnalyticsBridge : IInitializable, IDisposable
    {
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private IDisposable _itemSub;

        [Inject]
        public EconomyAnalyticsBridge(IEventBus bus, IAnalyticsService analytics)
        {
            _bus = bus;
            _analytics = analytics;
        }

        public void Initialize()
        {
            _itemSub = _bus.Subscribe<ItemChangedEvent>(e =>
            {
                _analytics.Track(e.Delta >= 0 ? "economy_earn" : "economy_spend", new Dictionary<string, object>
                {
                    ["item"] = e.ItemId,
                    ["amount"] = Math.Abs(e.Delta),
                    ["balance"] = e.Balance,
                    ["source"] = e.Source ?? string.Empty,
                });
            });
        }

        public void Dispose() => _itemSub?.Dispose();
    }

    public sealed class MonetizationInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterSaveable<MonetizationModel>();
            builder.Register<MonetizationService>(Lifetime.Singleton).As<IMonetizationService>().AsSelf();
            builder.RegisterEntryPoint<EconomyAnalyticsBridge>();
        }
    }
}
