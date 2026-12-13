using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using HCGF.Audio;
using HCGF.Core;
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
        {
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
            var ready = available && (!(_purchases is IPurchaseReadiness state) || state.NewPurchaseReadiness.IsReady);
            View.NoAdsButton.gameObject.SetActive(owned || available);
            View.NoAdsButton.interactable = !owned && ready;
            SetButtonText(View.NoAdsButton, _loc.Get(owned ? "shop.owned" : ready ? noAds.titleKey : "operation.unavailable"));
        }

        private async UniTaskVoid BuyAsync(string offerId, Color burstColor)
        {
            var token = OpenToken;
            var quote = System.Array.Find(_displayed, item => item.id == offerId);
            var ok = await _shop.PurchaseQuotedAsync(quote, token);
            if (token.IsCancellationRequested) return;
            if (ok.Reason == "quote_changed")
            {
                RefreshOffers();
                _toast.Show(_loc.Get("shop.changed"));
                return;
            }
            if (ok.Status == OperationStatus.Unavailable) RefreshOffers();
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
