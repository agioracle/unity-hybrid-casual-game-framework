using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.Template.LiveOps;
using HCGF.Template.UI;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.LiveOps
{
    /// <summary>
    /// 7-day Daily Check-In modal showcasing <see cref="DailyCheckInModel"/>, <see cref="IPopupQueue"/> scheduling,
    /// and <see cref="IFlyingRewardService"/> arrival callbacks.
    /// </summary>
    public sealed class CheckInPopupPresenter : Presenter<CheckInPopupView>
    {
        private readonly DailyCheckInModel _checkIn;
        private readonly IGameLiveOpsService _liveOps;
        private readonly ILocalizationService _loc;
        private readonly IEventBus _bus;
        private readonly IAudioService _audio;
        private readonly IHapticsService _haptics;
        private readonly IFlyingRewardService _flying;
        private readonly IToastService _toast;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public CheckInPopupPresenter(
            DailyCheckInModel checkIn,
            IGameLiveOpsService liveOps,
            ILocalizationService loc,
            IEventBus bus,
            IAudioService audio,
            IHapticsService haptics,
            IFlyingRewardService flying,
            IToastService toast,
            IUIService ui)
        {
            _checkIn = checkIn;
            _liveOps = liveOps;
            _loc = loc;
            _bus = bus;
            _audio = audio;
            _haptics = haptics;
            _flying = flying;
            _toast = toast;
            _ui = ui;
        }

        private bool _claimBusy;
        private async UniTaskVoid ClaimAsync()
        {
            if (_claimBusy) return;
            _claimBusy = true;
            var token = OpenToken;
            try
            {
                var result = await _liveOps.ClaimDailyCheckInAsync(token);
                if (token.IsCancellationRequested) return;
            if (!result.Succeeded)
            {
                if (result.Status != HCGF.Core.OperationStatus.Cancelled)
                    _toast.Show(_loc.Get(result.Status == HCGF.Core.OperationStatus.PendingRecovery ? "operation.pending" : "operation.unavailable"));
                return;
            }
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.75f);
                _flying.PlayBurst(new FlyingRewardRequest(new Vector2(0, -180), new Vector2(0, 420),
                    new Color(1f, 0.84f, 0.2f), 10,
                    onAllArrived: () => { if (!token.IsCancellationRequested) _toast.Show(_loc.Get("home.toast_checkin")); }));
                RefreshView();
            }
            finally { _claimBusy = false; }
        }

        protected override void OnBind()
        {
            View.ClaimButton.OnClickAsObservable().Subscribe(_ => ClaimAsync().Forget()).AddTo(Bindings);

            View.CloseButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _ui.CloseAsync<CheckInPopupPresenter>().Forget();
            }).AddTo(Bindings);

            if (View.TitleLocalizedText != null)
            {
                View.TitleLocalizedText.Bind(_loc, _bus, "checkin.title");
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _checkIn.CanClaim.Subscribe(_ => RefreshView()).AddTo(OpenBindings);
            _checkIn.CurrentDayIndex.Subscribe(_ => RefreshView()).AddTo(OpenBindings);
            _bus.Subscribe<LanguageChangedEvent>(_ => RefreshView()).AddTo(OpenBindings);
            RefreshView();
            return UniTask.CompletedTask;
        }

        private void RefreshView()
        {
            var canClaim = _checkIn.CanClaim.CurrentValue;
            var currentIndex = _checkIn.CurrentDayIndex.CurrentValue;
            var displayDay = Mathf.Clamp(currentIndex + 1, 1, 7);

            if (View.SummaryText != null)
            {
                View.SummaryText.text = canClaim
                    ? _loc.Format("checkin.ready_day", displayDay)
                    : _loc.Get("home.daily_claimed");
            }

            if (View.DaySlotTexts != null)
            {
                for (var i = 0; i < View.DaySlotTexts.Length; i++)
                {
                    var slot = View.DaySlotTexts[i];
                    if (slot == null) continue;
                    var dayNum = i + 1;
                    var coins = 80 + dayNum * 20;
                    var gems = dayNum == 7 ? 25 : 5;
                    var status = i < currentIndex ? "[v]" : (i == currentIndex && canClaim ? "[*]" : "[ ]");
                    slot.text = $"{status} D{dayNum}: +{coins}C +{gems}G";
                }
            }

            View.ClaimButton.interactable = canClaim;
            SetButtonText(View.ClaimButton, canClaim ? _loc.Format("home.daily_claim", displayDay) : _loc.Get("home.daily_claimed"));
            SetButtonText(View.CloseButton, _loc.Get("shop.close"));
        }

        private static void SetButtonText(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
