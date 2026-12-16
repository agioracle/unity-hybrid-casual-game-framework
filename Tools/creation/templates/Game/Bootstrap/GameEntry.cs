using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Features.Startup;
using HCGF.Core.Lifecycle;
using HCGF.UI;
using UnityEngine;

namespace Game.Bootstrap
{
    public sealed class GameEntry : IGameEntry
    {
        private readonly IUIService _ui;
        private readonly StartupMessage _message;

        [UnityEngine.Scripting.Preserve]
        public GameEntry(IUIService ui, StartupMessage message)
        {
            _ui = ui;
            _message = message;
        }

        public async UniTask OnBootCompletedAsync(CancellationToken ct)
        {
            await _ui.OpenAsync<StartupPresenter, string>(Application.productName + "\n\n" + _message.Read(), ct);
        }
    }
}
