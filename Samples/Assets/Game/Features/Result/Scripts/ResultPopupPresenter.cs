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
        private bool _continuing;
        private bool _superseded;
        private readonly IResultDecisions _decisions;
        private Func<bool, ResultDecision> _decide;
        private ResultAction _entry;
        private bool _entryUsed;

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
            : this(bus, rewards, monetization, progression, loc, audio, haptics, recorder, flying, toast, navigator, null) { }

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
            IGameFlowNavigator navigator, IResultDecisions decisions)
        {
            _decisions = decisions;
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
            View.ClaimX3AdButton.OnClickAsObservable().Subscribe(_ => ChooseEntryAsync().Forget()).AddTo(Bindings);
            if (View.ShareVideoButton != null)
            {
                View.ShareVideoButton.OnClickAsObservable().Subscribe(_ => ShareVideoAsync().Forget()).AddTo(Bindings);
            }
            View.ContinueButton.OnClickAsObservable().Subscribe(_ => ContinueToHomeAsync().Forget()).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(LevelOutcomeArgs args, CancellationToken cancellationToken)
        {
            _args = args;
            _continuing = false;
            _superseded = false;
            _entryUsed = false;
            _decide = _decisions?.ForResult(args);
            // A later settlement can replace the model while this result is still visible.
            _bus.Subscribe<LevelFinishedEvent>(_ =>
            {
                _superseded = true;
                View.ClaimX3AdButton.interactable = false;
                if (View.ShareVideoButton != null) View.ShareVideoButton.interactable = false;
            }).AddTo(OpenBindings);
            View.ContinueButton.interactable = true;
            void RefreshClaims()
            {
                // A recovery notification may concern another operation. Only reflect confirmed claims.
                if (_superseded || _continuing || OpenToken.IsCancellationRequested) return;
                if (_rewards.HasAdReward(args.OutcomeId)) ShowConfirmedReward();
                if (View.ShareVideoButton != null && _rewards.HasShareReward(args.OutcomeId))
                {
                    View.ShareVideoButton.interactable = false;
                    SetButtonText(View.ShareVideoButton, _loc.Get("result.shared"));
                }
            }
            _bus.Subscribe<LocalSaveRecoveredEvent>(_ => RefreshClaims()).AddTo(OpenBindings);
            _bus.Subscribe<RewardedAdCompletedEvent>(e =>
            {
                if (e.Placement == "result_x3" && _rewards.HasAdReward(args.OutcomeId)) RefreshClaims();
            }).AddTo(OpenBindings);

            View.OutcomeText.text = args.Won ? _loc.Get("result.victory") : _loc.Get("result.defeat");
            View.RewardText.text = args.Won ? _loc.Format("result.reward_win", args.BaseCoins) : _loc.Get("result.reward_lose");
            SetButtonText(View.ContinueButton, _loc.Get("result.continue"));
            if (_rewards.HasAdReward(args.OutcomeId))
            {
                _entry = ResultAction.Skip;
                View.ClaimX3AdButton.gameObject.SetActive(false);
            }
            else
            {
                AdBonusMultiplier = _rewards.AdMultiplier;
                ShowOffer();
                if (RefreshEntry() && !_rewards.HasAdReward(args.OutcomeId))
                    WaitForAdAsync(OpenToken).Forget();
                View.ClaimX3AdButton.interactable = !_rewards.HasAdReward(args.OutcomeId);
            }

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
            _decide = null;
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

        private void ShowOffer()
        {
            if (AdBonusMultiplier < 2 || _args.BaseCoins > long.MaxValue / AdBonusMultiplier) return;
            var total = _args.BaseCoins * AdBonusMultiplier;
            SetButtonText(View.ClaimX3AdButton, _loc.Format("result.watch_ad_mult", AdBonusMultiplier) + " (" + total + ")");
        }

        private void ShowConfirmedReward()
        {
            View.ClaimX3AdButton.interactable = false;
            var rate = (_rewards as IClaimedResultMultiplier)?.GetClaimedMultiplier(_args);
            View.RewardText.text = rate is int multiplier && multiplier >= 2 &&
                _args.BaseCoins > 0 && _args.BaseCoins <= long.MaxValue / multiplier
                ? _loc.Format("result.reward_mult", _args.BaseCoins * multiplier, multiplier)
                : _loc.Get("result.ad_claimed");
        }

        private bool RefreshEntry()
        {
            var token = OpenToken;
            var decision = _decide?.Invoke(false);
            if (token.IsCancellationRequested) return false;
            _entry = decision?.Action ?? (_args.Won && _monetization.IsRewardedReady("result_x3")
                ? ResultAction.RewardEntry : ResultAction.Skip);
            if (_entry == ResultAction.OfferEntry)
                SetButtonText(View.ClaimX3AdButton, _loc.Get("home.shop"));
            View.ClaimX3AdButton.gameObject.SetActive(_entry != ResultAction.Skip);
            return _args.Won && _entry == ResultAction.Skip &&
                (!decision.HasValue || decision.Value.Reason == "reward_not_ready");
        }

        private async UniTask WaitForAdAsync(CancellationToken ct)
        {
            while (!await UniTask.Delay(500, ignoreTimeScale: true, cancellationToken: ct).SuppressCancellationThrow())
            {
                if (_continuing || _superseded || !RefreshEntry()) return;
            }
        }

        private async UniTaskVoid ChooseEntryAsync()
        {
            var token = OpenToken;
            if (_continuing || _superseded || token.IsCancellationRequested ||
                _entry == ResultAction.Skip || !View.ClaimX3AdButton.interactable) return;
            // An explicit choice (including a refusal) consumes the opportunity for a forced ad.
            _entryUsed = true;
            View.ClaimX3AdButton.interactable = false;
            var decision = _decide?.Invoke(false);
            if (token.IsCancellationRequested || _superseded || _continuing) return;
            if (decision.HasValue && decision.Value.Action != _entry)
            {
                View.ClaimX3AdButton.gameObject.SetActive(false);
                return;
            }
            if (_entry == ResultAction.OfferEntry)
            {
                try { await _navigator.OpenShopAsync(token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception error)
                {
                    Log.Warning("Result", "Shop unavailable: " + error.GetType().Name);
                }
                return;
            }
            var currentMultiplier = _rewards.AdMultiplier;
            if (token.IsCancellationRequested || _superseded || _continuing) return;
            if (AdBonusMultiplier != currentMultiplier)
            {
                AdBonusMultiplier = currentMultiplier;
                ShowOffer();
                View.ClaimX3AdButton.interactable = true;
                return; // The player must accept the updated offer before dispatch.
            }
            var claimed = _rewards is IResultAdConfirmation confirmation
                ? await confirmation.ConfirmAdAsync(_args.OutcomeId, AdBonusMultiplier, token)
                : await _rewards.ClaimAdAsync(_args.OutcomeId, token);
            // Settlement belongs to the original outcome. Only a still-current popup may react.
            if (token.IsCancellationRequested || _superseded || _continuing) return;
            if (claimed.Succeeded)
            {
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.8f);
                ShowConfirmedReward();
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
            if (_superseded || _continuing || View.ShareVideoButton == null || !View.ShareVideoButton.interactable ||
                _rewards.HasShareReward(_args.OutcomeId)) return;
            View.ShareVideoButton.interactable = false;
            var token = OpenToken;
            var result = await _rewards.ShareAsync(_args.OutcomeId, _loc.Get("result.share_title"), token);
            if (token.IsCancellationRequested || _superseded || _continuing) return;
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
            if (_continuing || token.IsCancellationRequested) return;
            // A second click must not treat a busy ad slot as permission to leave early.
            _continuing = true;
            View.ContinueButton.interactable = false;
            try
            {
                if (!_superseded && !_entryUsed && (_decide == null || _decide(true).Action == ResultAction.Interstitial)
                    && !token.IsCancellationRequested)
                    await _monetization.TryShowInterstitialAsync("post_level", token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                Log.Warning("Result", "Skipping unavailable interstitial: " + error.GetType().Name);
            }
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
