using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Core.FSM;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Save;
using HCGF.Config;
using HCGF.Template.UI;
using HCGF.UI;

namespace Game.Features.Result
{
    public sealed class ResultState : IPayloadState<LevelOutcomeArgs>
    {
        private readonly IProgressionService _progression;
        private readonly IUIService _ui;
        private readonly IEventBus _bus;
        private readonly IToastService _toast;
        private readonly ILocalizationService _loc;

        [UnityEngine.Scripting.Preserve]
        public ResultState(IProgressionService progression, IUIService ui, IEventBus bus, IToastService toast, ILocalizationService loc)
        {
            _progression = progression;
            _ui = ui;
            _bus = bus;
            _toast = toast;
            _loc = loc;
        }

        public async UniTask EnterAsync(LevelOutcomeArgs payload, CancellationToken cancellationToken)
        {
            var result = await _progression.CompleteLevelAsync(payload, cancellationToken);
            if (result.Status == OperationStatus.PendingRecovery)
            {
                _toast.Show(_loc.Get("operation.pending"));
                await LocalSaveRecoveredEvent.WaitAsync(_bus, result.Receipt, cancellationToken);
            }
            else if (!result.Succeeded) throw new System.InvalidOperationException("Level result requires recovery: " + result.Receipt);
            await _ui.OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>(payload, cancellationToken);
        }

        public UniTask ExitAsync(CancellationToken cancellationToken) => _ui.CloseAsync<ResultPopupPresenter>(cancellationToken);
    }
}
