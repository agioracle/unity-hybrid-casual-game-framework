using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using HCGF.Config;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;

namespace Game.Features.Shop
{
    /// <summary>Pluggable Shop feature service driven by <see cref="ShopConfigTable"/>.</summary>
    public interface IShopService
    {
        ShopOfferConfig[] GetOffers();
        UniTask<bool> TryPurchaseOfferAsync(string offerId, CancellationToken cancellationToken = default);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ShopService : IShopService
    {
        private readonly IConfigService _configs;
        private readonly IEconomyService _economy;
        private readonly IMonetizationService _monetization;

        [UnityEngine.Scripting.Preserve]
        public ShopService(IConfigService configs, IEconomyService economy, IMonetizationService monetization)
        {
            _configs = configs;
            _economy = economy;
            _monetization = monetization;
        }

        public ShopOfferConfig[] GetOffers()
        {
            return _configs.TryGet<ShopConfigTable>(out var table) && table.offers != null
                ? table.offers
                : System.Array.Empty<ShopOfferConfig>();
        }

        public async UniTask<bool> TryPurchaseOfferAsync(string offerId, CancellationToken cancellationToken = default)
        {
            if (!_configs.TryGet<ShopConfigTable>(out var table)) return false;
            var offer = table.FindById(offerId);
            if (offer == null) return false;

            if (offer.isNoAdsIap)
                return await _monetization.PurchaseNoAdsAsync(offer.id, cancellationToken);

            if (offer.costAmount > 0 && !_economy.TrySpend(offer.costItemId, offer.costAmount, $"shop:{offer.id}"))
                return false;

            if (offer.rewardAmount > 0 && !string.IsNullOrEmpty(offer.rewardItemId))
                _economy.Grant(offer.rewardItemId, offer.rewardAmount, $"shop:{offer.id}");

            return true;
        }
    }
}
