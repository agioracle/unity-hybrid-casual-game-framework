using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.Progression;
using HCGF.Core.Lifecycle;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;

namespace Game.Bootstrap
{
    [UnityEngine.Scripting.Preserve]
    public sealed class GameEntry : IGameEntry
    {
        private readonly IGameFlowNavigator _navigator;
        private readonly IDebugCommandRegistry _debug;
        private readonly IEconomyService _economy;
        private readonly IProgressionService _progression;
        private readonly GameLiveOpsCoordinator _liveOps;

        [UnityEngine.Scripting.Preserve]
        public GameEntry(
            IGameFlowNavigator navigator,
            IDebugCommandRegistry debug,
            IEconomyService economy,
            IProgressionService progression,
            GameLiveOpsCoordinator liveOps)
        {
            _navigator = navigator;
            _debug = debug;
            _economy = economy;
            _progression = progression;
            _liveOps = liveOps;
        }

        public UniTask OnBootCompletedAsync(CancellationToken cancellationToken)
        {
            _liveOps.Start();
            _debug.Register("Economy", "+500 Coins", () => _economy.Grant(ItemIds.Coin, 500, "gm"));
            _debug.Register("Economy", "+10 Energy", () => _economy.Grant(ItemIds.Energy, 10, "gm"));
            _debug.Register("Gameplay", "Win Current Level", () => _progression.CompleteLevel(true, 100));
            return _navigator.GoHomeAsync(cancellationToken);
        }
    }
}
