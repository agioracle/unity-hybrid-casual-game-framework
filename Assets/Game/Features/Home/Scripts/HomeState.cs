using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Audio;
using HCGF.Core.FSM;
using HCGF.Platform;
using HCGF.UI;

namespace Game.Features.Home
{
    public sealed class HomeState : IState
    {
        private readonly IUIService _ui;
        private readonly IPreloadService _preload;
        private readonly IPlatformService _platform;
        private readonly IAudioService _audio;
        private readonly IPopupQueue _popupQueue;

        [UnityEngine.Scripting.Preserve]
        public HomeState(
            IUIService ui,
            IPreloadService preload,
            IPlatformService platform,
            IAudioService audio,
            IPopupQueue popupQueue)
        {
            _ui = ui;
            _preload = preload;
            _platform = platform;
            _audio = audio;
            _popupQueue = popupQueue;
        }

        public async UniTask EnterAsync(CancellationToken cancellationToken)
        {
            await _ui.OpenAsync<HomePresenter>(cancellationToken);
            _audio.PlayMusicAsync("Audio/Music/lobby", 0.4f, cancellationToken).Forget();
            _popupQueue.Resume();
            _preload.Resume();
            _platform.TriggerGC();
        }

        public UniTask ExitAsync(CancellationToken cancellationToken)
        {
            _popupQueue.Clear();
            return _ui.CloseAsync<HomePresenter>(cancellationToken);
        }
    }
}
