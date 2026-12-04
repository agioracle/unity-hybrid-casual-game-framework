using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core.Commands;
using HCGF.Platform;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Result
{
    public sealed class ResultPopupPresenter : Presenter<ResultPopupView, LevelOutcomeArgs>
    {
        private const long ShareVideoRewardCoins = 30L;

        private readonly IEconomyService _economy;
        private readonly IMonetizationService _monetization;
        private readonly IPlayerProgression _progression;
        private readonly ILocalizationService _loc;
        private readonly IRemoteConfigService _remoteConfig;
        private readonly IAudioService _audio;
        private readonly IHapticsService _haptics;
        private readonly IGameRecorderService _recorder;
        private readonly IFlyingRewardService _flying;
        private readonly IToastService _toast;
        private readonly IGameFlowNavigator _navigator;
        private readonly AsyncCommandQueue _presentationQueue = new AsyncCommandQueue();

        private LevelOutcomeArgs _args;
        private bool _videoShared;

        [UnityEngine.Scripting.Preserve]
        public ResultPopupPresenter(
            IEconomyService economy,
            IMonetizationService monetization,
            IPlayerProgression progression,
            ILocalizationService loc,
            IRemoteConfigService remoteConfig,
            IAudioService audio,
            IHapticsService haptics,
            IGameRecorderService recorder,
            IFlyingRewardService flying,
            IToastService toast,
            IGameFlowNavigator navigator)
        {
            _economy = economy;
            _monetization = monetization;
            _progression = progression;
            _loc = loc;
            _remoteConfig = remoteConfig;
            _audio = audio;
            _haptics = haptics;
            _recorder = recorder;
            _flying = flying;
            _toast = toast;
            _navigator = navigator;
        }

        private int AdBonusMultiplier => Mathf.Max(2, _remoteConfig.GetInt(GameRemoteKeys.ResultAdMultiplier, 3));

        protected override void OnBind()
        {
            View.ClaimX3AdButton.OnClickAsObservable().Subscribe(_ => ClaimBonusAdAsync().Forget()).AddTo(Bindings);
            if (View.ShareVideoButton != null)
            {
                View.ShareVideoButton.OnClickAsObservable().Subscribe(_ => ShareVideoAsync().Forget()).AddTo(Bindings);
            }
            View.ContinueButton.OnClickAsObservable().Subscribe(_ => ContinueToHomeAsync().Forget()).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(LevelOutcomeArgs args, CancellationToken cancellationToken)
        {
            _args = args;
            _videoShared = false;
            var mult = AdBonusMultiplier;

            View.OutcomeText.text = args.Won ? _loc.Get("result.victory") : _loc.Get("result.defeat");
            View.RewardText.text = args.Won ? _loc.Format("result.reward_win", args.BaseCoins) : _loc.Get("result.reward_lose");
            SetButtonText(View.ClaimX3AdButton, _loc.Format("result.watch_ad_mult", mult));
            SetButtonText(View.ContinueButton, _loc.Get("result.continue"));
            View.ClaimX3AdButton.gameObject.SetActive(args.Won && _monetization.IsRewardedReady("result_x3"));
            View.ClaimX3AdButton.interactable = true;

            if (View.ShareVideoButton != null)
            {
                var showShare = args.Won && (_recorder.HasRecordedClip || _recorder.IsSupported);
                View.ShareVideoButton.gameObject.SetActive(showShare);
                View.ShareVideoButton.interactable = showShare;
                SetButtonText(View.ShareVideoButton, _loc.Format("result.share_video", ShareVideoRewardCoins));
            }

            if (args.Won)
            {
                _audio.PlaySfx("Audio/Sfx/reward", 0.75f);
                EnqueueVictoryPresentation();
            }
            return UniTask.CompletedTask;
        }

        protected override UniTask OnCloseAsync(CancellationToken cancellationToken)
        {
            _presentationQueue.Cancel();
            return UniTask.CompletedTask;
        }

        public override void Dispose()
        {
            _presentationQueue.Dispose();
            base.Dispose();
        }

        private void EnqueueVictoryPresentation()
        {
            _presentationQueue.Cancel();
            _presentationQueue.Enqueue(new DelegateAsyncCommand(ct =>
            {
                var done = new UniTaskCompletionSource();
                _flying.PlayBurst(new FlyingRewardRequest(
                    new Vector2(0, 140),
                    new Vector2(0, 420),
                    new Color(1f, 0.84f, 0.2f),
                    8,
                    onAllArrived: () => done.TrySetResult()));
                return done.Task.AttachExternalCancellation(ct);
            }));

            var streak = _progression.WinStreak.CurrentValue;
            if (streak >= 2)
            {
                _presentationQueue.Enqueue(new DelegateAsyncCommand(_ =>
                {
                    _toast.Show(_loc.Format("result.toast_streak", streak, _progression.BestWinStreak));
                    return UniTask.CompletedTask;
                }));
            }
        }

        private async UniTaskVoid ClaimBonusAdAsync()
        {
            View.ClaimX3AdButton.interactable = false;
            var mult = AdBonusMultiplier;
            var extraCoins = _args.BaseCoins * (mult - 1);
            var claimed = await _monetization.ShowRewardedAsync(
                "result_x3",
                () => _economy.Grant(ItemIds.Coin, extraCoins, "ad_result_x3"),
                OpenToken);
            if (claimed)
            {
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.8f);
                View.RewardText.text = _loc.Format("result.reward_mult", _args.BaseCoins * mult, mult);
            }
            await ContinueToHomeAsync();
        }

        private async UniTaskVoid ShareVideoAsync()
        {
            if (_videoShared || View.ShareVideoButton == null) return;
            View.ShareVideoButton.interactable = false;
            var shared = await _recorder.ShareRecordingAsync(
                _loc.Get("result.share_title"),
                new[] { "HCGF", "MiniGame" },
                OpenToken);
            if (shared)
            {
                _videoShared = true;
                _economy.Grant(ItemIds.Coin, ShareVideoRewardCoins, "share_video");
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                _toast.Show(_loc.Format("result.toast_shared", ShareVideoRewardCoins));
                SetButtonText(View.ShareVideoButton, _loc.Get("result.shared"));
            }
            else
            {
                View.ShareVideoButton.interactable = true;
            }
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

        private sealed class DelegateAsyncCommand : IAsyncCommand
        {
            private readonly Func<CancellationToken, UniTask> _work;
            public DelegateAsyncCommand(Func<CancellationToken, UniTask> work) => _work = work;
            public UniTask ExecuteAsync(CancellationToken cancellationToken) => _work(cancellationToken);
        }
    }
}
