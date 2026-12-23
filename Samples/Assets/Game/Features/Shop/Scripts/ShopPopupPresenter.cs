using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using HCGF.Audio;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Save;
using HCGF.Config;
using HCGF.Platform;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Shop
{
    public sealed class ShopPopupPresenter : Presenter<ShopPopupView>
    {
        private readonly IShopService _shop;
        private ShopOfferConfig[] _displayed;
        private readonly IPurchaseService _purchases;
        private readonly MonetizationModel _monetization;
        private readonly ILocalizationService _loc;
        private readonly IToastService _toast;
        private readonly IFlyingRewardService _flying;
        private readonly IAudioService _audio;
        private readonly IHapticsService _haptics;
        private readonly IUIService _ui;

        private readonly IPlayerSession _session;
        private readonly ISaveService _save;
        private PlayerSessionSnapshot _owner;
        private long? _epoch;

        [UnityEngine.Scripting.Preserve]
        public ShopPopupPresenter(
            IShopService shop,
            MonetizationModel monetization,
            ILocalizationService loc,
            IToastService toast,
            IFlyingRewardService flying,
            IAudioService audio,
            IHapticsService haptics,
            IUIService ui, System.Collections.Generic.IEnumerable<IPurchaseService> purchases)
            : this(shop, monetization, loc, toast, flying, audio, haptics, ui, purchases, null, null) { }

        [UnityEngine.Scripting.Preserve]
        public ShopPopupPresenter(
            IShopService shop,
            MonetizationModel monetization,
            ILocalizationService loc,
            IToastService toast,
            IFlyingRewardService flying,
            IAudioService audio,
            IHapticsService haptics,
            IUIService ui, System.Collections.Generic.IEnumerable<IPurchaseService> purchases,
            IPlayerSession session, ISaveService save)
        {
            _session = session;
            _save = save;
            _shop = shop;
            foreach (var service in purchases) _purchases = service;
            _monetization = monetization;
            _loc = loc;
            _toast = toast;
            _flying = flying;
            _audio = audio;
            _haptics = haptics;
            _ui = ui;
        }

        protected override void OnBind()
        {
            View.CoinPackButton.OnClickAsObservable().Subscribe(_ => BuyAsync("coin_pack_small", new Color(1f, 0.84f, 0.2f)).Forget()).AddTo(Bindings);
            View.EnergyRefillButton.OnClickAsObservable().Subscribe(_ => BuyAsync("energy_refill", new Color(0.32f, 0.86f, 1f)).Forget()).AddTo(Bindings);
            View.NoAdsButton.OnClickAsObservable().Subscribe(_ => BuyAsync("remove_ads", new Color(0.55f, 0.92f, 0.55f)).Forget()).AddTo(Bindings);
            View.CloseButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _ui.CloseAsync<ShopPopupPresenter>().Forget();
            }).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _owner = _session?.Current ?? default;
            _epoch = _save?.CommittedSnapshot?.epoch;
            _monetization.HasNoAds.Subscribe(_ => RefreshOffers()).AddTo(OpenBindings);
            return UniTask.CompletedTask;
        }

        private void RefreshOffers()
        {
            View.TitleText.text = _loc.Get("shop.title");
            var offers = _displayed = _shop.GetOffers();
            BindOffer(View.CoinPackButton, "coin_pack_small");
            BindOffer(View.EnergyRefillButton, "energy_refill");
            var noAds = System.Array.Find(offers, item => item.id == "remove_ads" && item.isNoAdsIap);

            void BindOffer(Button button, string id)
            {
                var offer = System.Array.Find(offers, item => item.id == id && !item.isNoAdsIap);
                button.gameObject.SetActive(offer != null);
                if (offer == null) return;
                var price = offer.isFree ? _loc.Get("shop.free") :
                    _loc.Format("shop.amount", offer.costAmount, _loc.Get("item." + offer.costItemId));
                SetButtonText(button, _loc.Format(offer.titleKey, offer.rewardAmount,
                    _loc.Get("item." + offer.rewardItemId), price));
            }

            SetButtonText(View.CloseButton, _loc.Get("shop.close"));

            var owned = _monetization.HasNoAds.CurrentValue;
            var available = _purchases != null && noAds != null;
            var readiness = available && !owned ? (_purchases as IPurchaseReadiness)?.NewPurchaseReadiness : null;
            // Legacy services still handle explicit requests, but cannot advertise readiness.
            var canRequest = available && _purchases.AcceptNewPurchases && (readiness?.IsReady ?? true);
            View.NoAdsButton.gameObject.SetActive(owned || available);
            View.NoAdsButton.interactable = !owned && canRequest;
            var label = owned ? "shop.owned" : !canRequest ? "operation.unavailable" :
                readiness.HasValue ? noAds.titleKey : "shop.no_ads_unknown";
            SetButtonText(View.NoAdsButton, _loc.Get(label));
        }

        private bool QuoteIsCurrent()
        {
            if (_session == null) return true; // Original constructor for standalone presenters.
            if (!_owner.IsReady || !_session.IsCurrent(_owner) || !_save.IsLoaded) return false;
            var snapshot = _save.CommittedSnapshot;
            return snapshot?.scopeId == _owner.Scope.StorageId && snapshot.epoch == _epoch;
        }

        private async UniTaskVoid BuyAsync(string offerId, Color burstColor)
        {
            var token = OpenToken;
            if (token.IsCancellationRequested) return;
            var quote = System.Array.Find(_displayed, item => item.id == offerId);
            if (quote?.isNoAdsIap == true)
            {
                if (!View.NoAdsButton.interactable) return;
                View.NoAdsButton.interactable = false;
                if (_purchases == null || !_purchases.AcceptNewPurchases ||
                    (_purchases is IPurchaseReadiness probe && !probe.NewPurchaseReadiness.IsReady))
                {
                    if (!token.IsCancellationRequested) RefreshOffers();
                    return;
                }
            }
            if (token.IsCancellationRequested || !QuoteIsCurrent()) return;
            if (_save?.RecoveryRequired == true)
            {
                _toast.Show(_loc.Get("operation.pending"));
                return;
            }
            var ok = await _shop.PurchaseQuotedAsync(quote, token);
            if (token.IsCancellationRequested || !QuoteIsCurrent()) return;
            if (ok.Reason == "quote_changed")
            {
                RefreshOffers();
                _toast.Show(_loc.Get("shop.changed"));
                return;
            }
            if (ok.Status == OperationStatus.Unavailable || quote?.isNoAdsIap == true) RefreshOffers();
            if (ok.Succeeded)
            {
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                _flying.PlayBurst(Vector2.zero, new Vector2(0, 400), burstColor, 8);
                _toast.Show(_loc.Format("shop.toast_bought", offerId));
            }
            else if (ok.Status != OperationStatus.Cancelled)
            {
                _haptics.Play(HapticStyle.Warning);
                _toast.Show(_loc.Get(ok.Status == OperationStatus.PendingRecovery ? "operation.pending" : ok.Status == OperationStatus.Unavailable ? "operation.unavailable" : "shop.toast_failed"));
            }
        }

        private static void SetButtonText(Button button, string text)
        {
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
