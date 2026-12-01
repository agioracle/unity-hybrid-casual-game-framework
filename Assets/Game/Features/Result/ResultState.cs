using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Core.FSM;
using HCGF.Template.LiveOps;
using HCGF.UI;

namespace Game.Features.Result
{
    public sealed class ResultState : IPayloadState<LevelOutcomeArgs>
    {
        private readonly ILiveOpsService _liveOps;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public ResultState(ILiveOpsService liveOps, IUIService ui)
        {
            _liveOps = liveOps;
            _ui = ui;
        }

        public async UniTask EnterAsync(LevelOutcomeArgs payload, CancellationToken cancellationToken)
        {
            _liveOps.CompleteLevel(payload.Won, payload.BaseCoins);
            await _ui.OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>(payload, cancellationToken);
        }

        public UniTask ExitAsync(CancellationToken cancellationToken) => _ui.CloseAsync<ResultPopupPresenter>(cancellationToken);
    }
}
