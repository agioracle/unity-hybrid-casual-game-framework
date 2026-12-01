using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.Home;
using Game.Features.Result;
using Game.Gameplay;
using HCGF.Core.FSM;

namespace Game.Bootstrap
{
    /// <summary>
    /// Composition-root implementation of <see cref="IGameFlowNavigator"/> bridging macro states
    /// across peer feature assemblies without introducing circular dependencies.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameFlowNavigator : IGameFlowNavigator
    {
        private readonly IGameStateMachine _fsm;

        [UnityEngine.Scripting.Preserve]
        public GameFlowNavigator(IGameStateMachine fsm) => _fsm = fsm;

        public UniTask GoHomeAsync(CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<HomeState>(cancellationToken);

        public UniTask StartGameplayAsync(CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<GameplayState>(cancellationToken);

        public UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<ResultState, LevelOutcomeArgs>(args, cancellationToken);
    }
}
