using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.UI;
using R3;
using UnityEngine.UI;

namespace Game.Features.Settings
{
    /// <summary>
    /// Settings modal demonstrating <see cref="IAudioService"/> BGM/SFX toggles, <see cref="IHapticsService.Enabled"/>,
    /// declarative <see cref="LocalizedTextView"/> auto-refresh, and <see cref="UIWindowConfig.CloseOnBack"/>.
    /// </summary>
    public sealed class SettingsPopupPresenter : Presenter<SettingsPopupView>
    {
        private readonly IAudioService _audio;
        private readonly IHapticsService _haptics;
        private readonly ILocalizationService _loc;
        private readonly IEventBus _bus;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public SettingsPopupPresenter(
            IAudioService audio,
            IHapticsService haptics,
            ILocalizationService loc,
            IEventBus bus,
            IUIService ui)
        {
            _audio = audio;
            _haptics = haptics;
            _loc = loc;
            _bus = bus;
            _ui = ui;
        }

        protected override void OnBind()
        {
            View.MusicToggleButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.MusicEnabled = !_audio.MusicEnabled;
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                RefreshToggleLabels();
            }).AddTo(Bindings);

            View.SfxToggleButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.SfxEnabled = !_audio.SfxEnabled;
                if (_audio.SfxEnabled) _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                RefreshToggleLabels();
            }).AddTo(Bindings);

            View.HapticsToggleButton.OnClickAsObservable().Subscribe(_ =>
            {
                _haptics.Enabled = !_haptics.Enabled;
                if (_haptics.Enabled) _haptics.Play(HapticStyle.Light);
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                RefreshToggleLabels();
            }).AddTo(Bindings);

            View.LanguageButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                var next = _loc.CurrentLanguage == "zh" ? "en" : "zh";
                _loc.SetLanguage(next);
            }).AddTo(Bindings);

            View.CloseButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _ui.CloseAsync<SettingsPopupPresenter>().Forget();
            }).AddTo(Bindings);

            if (View.TitleLocalizedText != null)
            {
                View.TitleLocalizedText.Bind(_loc, _bus, "settings.title");
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _bus.Subscribe<LanguageChangedEvent>(_ => RefreshToggleLabels()).AddTo(OpenBindings);
            RefreshToggleLabels();
            return UniTask.CompletedTask;
        }

        private void RefreshToggleLabels()
        {
            var on = _loc.Get("settings.on");
            var off = _loc.Get("settings.off");
            SetButtonText(View.MusicToggleButton, _loc.Format("settings.music", _audio.MusicEnabled ? on : off));
            SetButtonText(View.SfxToggleButton, _loc.Format("settings.sfx", _audio.SfxEnabled ? on : off));
            SetButtonText(View.HapticsToggleButton, _loc.Format("settings.haptics", _haptics.Enabled ? on : off));
            SetButtonText(View.LanguageButton, _loc.Get("home.lang"));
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
