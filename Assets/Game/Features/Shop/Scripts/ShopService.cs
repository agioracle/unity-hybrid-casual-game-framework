using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using HCGF.Config;
using HCGF.Core;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;

namespace Game.Features.Shop
{
    /// <summary>Pluggable Shop feature service driven by <see cref="ShopConfigTable"/>.</summary>
    public interface IShopService
    {
        ShopOfferConfig[] GetOffers();
        UniTask<OperationResult> TryPurchaseOfferAsync(string offerId, CancellationToken cancellationToken = default);
    }

    public static class ShopQuotes
    {
        // The config service can atomically install a new generation while a shop is open.
        public static UniTask<OperationResult> PurchaseQuotedAsync(this IShopService shop, ShopOfferConfig quote, CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            var current = quote == null ? null : System.Array.Find(shop.GetOffers(), item => item.id == quote.id);
            if (current == null || current.costItemId != quote.costItemId || current.costAmount != quote.costAmount ||
                current.rewardItemId != quote.rewardItemId || current.rewardAmount != quote.rewardAmount ||
                current.isFree != quote.isFree || current.isNoAdsIap != quote.isNoAdsIap || current.titleKey != quote.titleKey)
                return UniTask.FromResult(new OperationResult(OperationStatus.Rejected, "quote_changed"));
            // No yield between validation and the service's authoritative lookup.
            return shop.TryPurchaseOfferAsync(current.id, ct);
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ShopService : IShopService
    {
        private readonly IConfigService _configs;
        private readonly ISaveService _save;
        private readonly IEconomyService _economy;
        private readonly IMonetizationService _monetization;

        [UnityEngine.Scripting.Preserve]
        public ShopService(IConfigService configs, IEconomyService economy, IMonetizationService monetization, ISaveService save)
        {
            _configs = configs; _save = save;
            _economy = economy;
            _monetization = monetization;
        }

        public ShopOfferConfig[] GetOffers()
        {
            return _configs.TryGet<ShopConfigTable>(out var table) && table.offers != null
                ? table.offers
                : System.Array.Empty<ShopOfferConfig>();
        }

        public async UniTask<OperationResult> TryPurchaseOfferAsync(string offerId, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (!_configs.TryGet<ShopConfigTable>(out var table)) return new OperationResult(OperationStatus.Unavailable);
            var offer = table.FindById(offerId);
            if (offer == null) return new OperationResult(OperationStatus.Rejected, "unknown_offer");
            if (offer.isNoAdsIap) return await _monetization.PurchaseNoAdsAsync(offer.id, cancellationToken);
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable, "save_not_ready");
            if (offer.costAmount < 0 || (offer.costAmount == 0 && !offer.isFree) || offer.rewardAmount <= 0 || string.IsNullOrWhiteSpace(offer.rewardItemId))
                return new OperationResult(OperationStatus.Rejected, "invalid_offer");
            var batch = _save.BeginBatch();
            if (!_economy.PrepareSpend(batch, offer.costAmount == 0 ? System.Array.Empty<ItemStack>() :
                new[] { new ItemStack(offer.costItemId, offer.costAmount) }, "shop:" + offer.id))
                return new OperationResult(OperationStatus.Rejected, "insufficient_balance");
            _economy.PrepareGrant(batch, new[] { new ItemStack(offer.rewardItemId, offer.rewardAmount) }, "shop:" + offer.id);
            return _save.Commit(batch).ToOperationResult();
        }
    }
}
