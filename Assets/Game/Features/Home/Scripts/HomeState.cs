using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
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

        [UnityEngine.Scripting.Preserve]
        public HomeState(IUIService ui, IPreloadService preload, IPlatformService platform)
        {
            _ui = ui;
            _preload = preload;
            _platform = platform;
        }

        public async UniTask EnterAsync(CancellationToken cancellationToken)
        {
            await _ui.OpenAsync<HomePresenter>(cancellationToken);
            _preload.Resume();
            _platform.TriggerGC();
        }

        public UniTask ExitAsync(CancellationToken cancellationToken) => _ui.CloseAsync<HomePresenter>(cancellationToken);
    }
}
