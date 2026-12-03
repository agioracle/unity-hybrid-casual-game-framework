using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.Home;
using Game.Features.Result;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Core.FSM;
using HCGF.UI;

namespace Game.Bootstrap
{
    /// <summary>
    /// Composition-root implementation of <see cref="IGameFlowNavigator"/> bridging macro states and cross-feature popups
    /// across peer feature slices without introducing peer dependencies.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameFlowNavigator : IGameFlowNavigator
    {
        private readonly IGameStateMachine _fsm;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public GameFlowNavigator(IGameStateMachine fsm, IUIService ui)
        {
            _fsm = fsm;
            _ui = ui;
        }

        public UniTask GoHomeAsync(CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<HomeState>(cancellationToken);

        public UniTask StartGameplayAsync(CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<GameplayState>(cancellationToken);

        public UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<ResultState, LevelOutcomeArgs>(args, cancellationToken);

        public UniTask OpenShopAsync(CancellationToken cancellationToken = default) =>
            _ui.OpenAsync<ShopPopupPresenter>(cancellationToken).AsUniTask();
    }
}
