using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Core.FSM;
using HCGF.UI;

namespace Game.Features.Result
{
    public sealed class ResultState : IPayloadState<LevelOutcomeArgs>
    {
        private readonly IProgressionService _progression;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public ResultState(IProgressionService progression, IUIService ui)
        {
            _progression = progression;
            _ui = ui;
        }

        public async UniTask EnterAsync(LevelOutcomeArgs payload, CancellationToken cancellationToken)
        {
            var result = await _progression.CompleteLevelAsync(payload, cancellationToken);
            if (!result.Succeeded) throw new System.InvalidOperationException("Level result requires recovery: " + result.Receipt);
            await _ui.OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>(payload, cancellationToken);
        }

        public UniTask ExitAsync(CancellationToken cancellationToken) => _ui.CloseAsync<ResultPopupPresenter>(cancellationToken);
    }
}
