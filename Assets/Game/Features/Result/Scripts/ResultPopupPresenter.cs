using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Audio;
using HCGF.Core.Events;
using HCGF.Save;
using HCGF.Config;
using HCGF.Core.Commands;
using HCGF.Core;
using HCGF.Platform;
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
        private readonly IResultRewardService _rewards;
        private readonly IEventBus _bus;
        private readonly IMonetizationService _monetization;
        private readonly IPlayerProgression _progression;
        private readonly ILocalizationService _loc;
        private readonly IAudioService _audio;
        private readonly IHapticsService _haptics;
        private readonly IGameRecorderService _recorder;
        private readonly IFlyingRewardService _flying;
        private readonly IToastService _toast;
        private readonly IGameFlowNavigator _navigator;
        private readonly AsyncCommandQueue _presentationQueue = new AsyncCommandQueue();

        private LevelOutcomeArgs _args;

        [UnityEngine.Scripting.Preserve]
        public ResultPopupPresenter(
            IEventBus bus,
            IResultRewardService rewards,
            IMonetizationService monetization,
            IPlayerProgression progression,
            ILocalizationService loc,
            IAudioService audio,
            IHapticsService haptics,
            IGameRecorderService recorder,
            IFlyingRewardService flying,
            IToastService toast,
            IGameFlowNavigator navigator)
        {
            _bus = bus;
            _rewards = rewards;
            _monetization = monetization;
            _progression = progression;
            _loc = loc;
            _audio = audio;
            _haptics = haptics;
            _recorder = recorder;
            _flying = flying;
            _toast = toast;
            _navigator = navigator;
        }

        private int AdBonusMultiplier;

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
            AdBonusMultiplier = _rewards.AdMultiplier;
            void RefreshClaims()
            {
                var earned = _rewards.HasAdReward(args.OutcomeId);
                View.ClaimX3AdButton.interactable = !earned;
                if (earned) View.RewardText.text = _loc.Format("result.reward_mult", args.BaseCoins * AdBonusMultiplier, AdBonusMultiplier);
                if (View.ShareVideoButton == null) return;
                var shared = _rewards.HasShareReward(args.OutcomeId);
                View.ShareVideoButton.interactable = !shared;
                if (shared) SetButtonText(View.ShareVideoButton, _loc.Get("result.shared"));
            }
            _bus.Subscribe<LocalSaveRecoveredEvent>(_ => RefreshClaims()).AddTo(OpenBindings);
            _bus.Subscribe<RewardedAdCompletedEvent>(e =>
            {
                if (e.Placement == "result_x3" && _rewards.HasAdReward(args.OutcomeId)) RefreshClaims();
            }).AddTo(OpenBindings);
            var mult = AdBonusMultiplier;

            View.OutcomeText.text = args.Won ? _loc.Get("result.victory") : _loc.Get("result.defeat");
            View.RewardText.text = args.Won ? _loc.Format("result.reward_win", args.BaseCoins) : _loc.Get("result.reward_lose");
            SetButtonText(View.ClaimX3AdButton, _loc.Format("result.watch_ad_mult", mult));
            SetButtonText(View.ContinueButton, _loc.Get("result.continue"));
            var ready = args.Won && _monetization.IsRewardedReady("result_x3");
            View.ClaimX3AdButton.gameObject.SetActive(ready);
            if (args.Won && !ready && !_rewards.HasAdReward(args.OutcomeId))
                WaitForAdAsync(OpenToken).Forget();
            View.ClaimX3AdButton.interactable = !_rewards.HasAdReward(args.OutcomeId);

            if (View.ShareVideoButton != null)
            {
                var showShare = args.Won && (_recorder.HasRecordedClip || _recorder.IsSupported);
                View.ShareVideoButton.gameObject.SetActive(showShare);
                View.ShareVideoButton.interactable = showShare && !_rewards.HasShareReward(args.OutcomeId);
                SetButtonText(View.ShareVideoButton, _loc.Format("result.share_video", _rewards.ShareCoins));
            }

            if (_rewards.HasAdReward(args.OutcomeId) || _rewards.HasShareReward(args.OutcomeId)) RefreshClaims();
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

        private async UniTask WaitForAdAsync(CancellationToken ct)
        {
            while (!await UniTask.Delay(500, ignoreTimeScale: true, cancellationToken: ct).SuppressCancellationThrow())
            {
                if (!_monetization.IsRewardedReady("result_x3")) continue;
                View.ClaimX3AdButton.gameObject.SetActive(true);
                return;
            }
        }

        private async UniTaskVoid ClaimBonusAdAsync()
        {
            if (AdBonusMultiplier != _rewards.AdMultiplier)
            {
                AdBonusMultiplier = _rewards.AdMultiplier;
                SetButtonText(View.ClaimX3AdButton, _loc.Format("result.watch_ad_mult", AdBonusMultiplier));
                return; // The player must accept the updated offer before dispatch.
            }
            View.ClaimX3AdButton.interactable = false;
            var mult = AdBonusMultiplier;
            var token = OpenToken;
            var claimed = await _rewards.ClaimAdAsync(_args.OutcomeId, token);
            if (token.IsCancellationRequested) return;
            if (claimed.Succeeded)
            {
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.8f);
                View.RewardText.text = _loc.Format("result.reward_mult", _args.BaseCoins * mult, mult);
            }
            else if (claimed.Status != OperationStatus.Cancelled)
            {
                _toast.Show(_loc.Get(claimed.Status == OperationStatus.PendingRecovery ? "operation.pending" : "operation.unavailable"));
                View.ClaimX3AdButton.interactable = claimed.Status != OperationStatus.PendingRecovery;
                return;
            }
            await ContinueToHomeAsync();
        }

        private async UniTaskVoid ShareVideoAsync()
        {
            if (_rewards.HasShareReward(_args.OutcomeId) || View.ShareVideoButton == null) return;
            View.ShareVideoButton.interactable = false;
            var token = OpenToken;
            var result = await _rewards.ShareAsync(_args.OutcomeId, _loc.Get("result.share_title"), token);
            if (token.IsCancellationRequested) return;
            if (result.Succeeded)
            {
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                _toast.Show(_loc.Format("result.toast_shared", _rewards.ShareCoins));
                SetButtonText(View.ShareVideoButton, _loc.Get("result.shared"));
            }
            else
            {
                View.ShareVideoButton.interactable = result.Status != OperationStatus.PendingRecovery;
                if (result.Status != OperationStatus.Cancelled)
                    _toast.Show(_loc.Get(result.Status == OperationStatus.PendingRecovery ? "operation.pending" : "operation.unavailable"));
            }
        }

        private async UniTask ContinueToHomeAsync()
        {
            var token = OpenToken;
            await _monetization.TryShowInterstitialAsync("post_level", token);
            if (!token.IsCancellationRequested) await _navigator.GoHomeAsync();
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
