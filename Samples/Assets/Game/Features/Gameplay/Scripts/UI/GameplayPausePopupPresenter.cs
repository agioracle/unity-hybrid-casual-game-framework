using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core.Events;
using HCGF.UI;
using R3;
using UnityEngine.UI;

namespace Game.Gameplay
{
    /// <summary>
    /// Gameplay pause modal demonstrating <see cref="UILayer.Popup"/> stacked over <see cref="UILayer.Screen"/>
    /// and pausing <see cref="GameplayState.Tick"/>.
    /// </summary>
    public sealed class GameplayPausePopupPresenter : Presenter<GameplayPausePopupView>
    {
        private readonly CombatSession _session;
        private readonly ILocalizationService _loc;
        private readonly IEventBus _bus;
        private readonly IAudioService _audio;
        private readonly IUIService _ui;
        private readonly IGameFlowNavigator _navigator;

        [UnityEngine.Scripting.Preserve]
        public GameplayPausePopupPresenter(
            CombatSession session,
            ILocalizationService loc,
            IEventBus bus,
            IAudioService audio,
            IUIService ui,
            IGameFlowNavigator navigator)
        {
            _session = session;
            _loc = loc;
            _bus = bus;
            _audio = audio;
            _ui = ui;
            _navigator = navigator;
        }

        protected override void OnBind()
        {
            View.ResumeButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _session.SetPaused(false);
                _ui.CloseAsync<GameplayPausePopupPresenter>().Forget();
            }).AddTo(Bindings);

            View.RestartButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _session.RestartCurrentLevel();
                _ui.CloseAsync<GameplayPausePopupPresenter>().Forget();
            }).AddTo(Bindings);

            View.HomeButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _session.SetPaused(false);
                _navigator.GoHomeAsync().Forget();
            }).AddTo(Bindings);

            if (View.TitleLocalizedText != null)
            {
                View.TitleLocalizedText.Bind(_loc, _bus, "pause.title");
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            SetButtonText(View.ResumeButton, _loc.Get("pause.resume"));
            SetButtonText(View.RestartButton, _loc.Get("pause.restart"));
            SetButtonText(View.HomeButton, _loc.Get("pause.home"));
            return UniTask.CompletedTask;
        }

        protected override UniTask OnCloseAsync(CancellationToken cancellationToken)
        {
            _session.SetPaused(false);
            return UniTask.CompletedTask;
        }

        private static void SetButtonText(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
