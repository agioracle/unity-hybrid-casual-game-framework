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
    /// Daily Quests modal displaying multi-quest progress bars (including <see cref="RewardedAdCompletedEvent"/>-driven quests)
    /// and individual claim buttons with flying reward callbacks.
    /// </summary>
    public sealed class QuestPopupPresenter : Presenter<QuestPopupView>
    {
        private readonly QuestTrackerModel _quests;
        private readonly IGameLiveOpsService _liveOps;
        private readonly ILocalizationService _loc;
        private readonly IEventBus _bus;
        private readonly IAudioService _audio;
        private readonly IHapticsService _haptics;
        private readonly IFlyingRewardService _flying;
        private readonly IToastService _toast;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public QuestPopupPresenter(
            QuestTrackerModel quests,
            IGameLiveOpsService liveOps,
            ILocalizationService loc,
            IEventBus bus,
            IAudioService audio,
            IHapticsService haptics,
            IFlyingRewardService flying,
            IToastService toast,
            IUIService ui)
        {
            _quests = quests;
            _liveOps = liveOps;
            _loc = loc;
            _bus = bus;
            _audio = audio;
            _haptics = haptics;
            _flying = flying;
            _toast = toast;
            _ui = ui;
        }

        protected override void OnBind()
        {
            if (View.QuestRowButtons != null)
            {
                for (var i = 0; i < View.QuestRowButtons.Length; i++)
                {
                    var index = i;
                    var btn = View.QuestRowButtons[i];
                    if (btn == null) continue;
                    btn.OnClickAsObservable().Subscribe(_ => ClaimQuestAtAsync(index).Forget()).AddTo(Bindings);
                }
            }

            View.CloseButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _ui.CloseAsync<QuestPopupPresenter>().Forget();
            }).AddTo(Bindings);

            if (View.TitleLocalizedText != null)
            {
                View.TitleLocalizedText.Bind(_loc, _bus, "quests.title");
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _quests.ClaimableCount.Subscribe(_ => RefreshRows()).AddTo(OpenBindings);
            _bus.Subscribe<LanguageChangedEvent>(_ => RefreshRows()).AddTo(OpenBindings);
            RefreshRows();
            return UniTask.CompletedTask;
        }

        private async UniTaskVoid ClaimQuestAtAsync(int index)
        {
            var list = _quests.Quests;
            if (index < 0 || index >= list.Count) return;
            var q = list[index];
            var token = OpenToken;
            var result = await _liveOps.ClaimQuestAsync(q.id, token);
            if (token.IsCancellationRequested) return;
            if (!result.Succeeded)
            {
                if (result.Status != HCGF.Core.OperationStatus.Cancelled)
                    _toast.Show(_loc.Get(result.Status == HCGF.Core.OperationStatus.PendingRecovery ? "operation.pending" : "operation.unavailable"));
                return;
            }

            _haptics.Play(HapticStyle.Success);
            _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
            _flying.PlayBurst(new FlyingRewardRequest(
                Vector2.zero,
                new Vector2(0, 420),
                new Color(1f, 0.84f, 0.2f),
                8,
                onAllArrived: () => { if (!token.IsCancellationRequested) _toast.Show(_loc.Format("home.toast_quest", q.id)); }));
            RefreshRows();
        }

        private void RefreshRows()
        {
            var list = _quests.Quests;
            if (View.QuestRowButtons != null)
            {
                for (var i = 0; i < View.QuestRowButtons.Length; i++)
                {
                    var btn = View.QuestRowButtons[i];
                    if (btn == null) continue;
                    if (i >= list.Count)
                    {
                        btn.gameObject.SetActive(false);
                        continue;
                    }

                    btn.gameObject.SetActive(true);
                    var q = list[i];
                    var ready = !q.claimed && q.progress >= q.target;
                    btn.interactable = ready;
                    var title = _loc.Get($"quest.{q.id}");
                    var state = q.claimed ? _loc.Get("quests.claimed") : (ready ? _loc.Get("quests.claim") : $"{q.progress}/{q.target}");
                    SetButtonText(btn, $"{title}  [{state}]");
                }
            }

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
