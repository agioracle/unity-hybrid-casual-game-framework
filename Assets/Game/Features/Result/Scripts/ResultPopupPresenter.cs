using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using HCGF.UI;
using R3;
using UnityEngine.UI;

namespace Game.Features.Result
{
    public sealed class ResultPopupPresenter : Presenter<ResultPopupView, LevelOutcomeArgs>
    {
        private readonly IEconomyService _economy;
        private readonly IMonetizationService _monetization;
        private readonly ILocalizationService _loc;
        private readonly IAudioService _audio;
        private readonly IGameFlowNavigator _navigator;
        private LevelOutcomeArgs _args;

        [UnityEngine.Scripting.Preserve]
        public ResultPopupPresenter(
            IEconomyService economy,
            IMonetizationService monetization,
            ILocalizationService loc,
            IAudioService audio,
            IGameFlowNavigator navigator)
        {
            _economy = economy;
            _monetization = monetization;
            _loc = loc;
            _audio = audio;
            _navigator = navigator;
        }

        protected override void OnBind()
        {
            View.ClaimX3AdButton.OnClickAsObservable().Subscribe(_ => ClaimBonusAdAsync().Forget()).AddTo(Bindings);
            View.ContinueButton.OnClickAsObservable().Subscribe(_ => ContinueToHomeAsync().Forget()).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(LevelOutcomeArgs args, CancellationToken cancellationToken)
        {
            _args = args;
            View.OutcomeText.text = args.Won ? _loc.Get("result.victory") : _loc.Get("result.defeat");
            View.RewardText.text = args.Won ? _loc.Format("result.reward_win", args.BaseCoins) : _loc.Get("result.reward_lose");
            SetButtonText(View.ClaimX3AdButton, _loc.Get("result.watch_ad_x3"));
            SetButtonText(View.ContinueButton, _loc.Get("result.continue"));
            View.ClaimX3AdButton.gameObject.SetActive(args.Won && _monetization.IsRewardedReady("result_x3"));
            View.ClaimX3AdButton.interactable = true;
            if (args.Won) _audio.PlaySfx("Audio/Sfx/reward", 0.75f);
            return UniTask.CompletedTask;
        }

        private async UniTaskVoid ClaimBonusAdAsync()
        {
            View.ClaimX3AdButton.interactable = false;
            var extraCoins = _args.BaseCoins * 2;
            var claimed = await _monetization.ShowRewardedAsync(
                "result_x3",
                () => _economy.Grant(ItemIds.Coin, extraCoins, "ad_result_x3"),
                OpenToken);
            if (claimed)
            {
                _audio.PlaySfx("Audio/Sfx/reward", 0.8f);
                View.RewardText.text = _loc.Format("result.reward_x3", _args.BaseCoins * 3);
            }
            await ContinueToHomeAsync();
        }

        private async UniTask ContinueToHomeAsync()
        {
            await _monetization.TryShowInterstitialAsync("post_level", OpenToken);
            await _navigator.GoHomeAsync();
        }

        private static void SetButtonText(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
