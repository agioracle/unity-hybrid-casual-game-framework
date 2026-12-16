#if UNITY_EDITOR
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Features.Counter;
using HCGF.Core.Lifecycle;
using HCGF.UI;

namespace Game.Bootstrap
{
    public sealed class CounterEntry : IGameEntry
    {
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public CounterEntry(IUIService ui) => _ui = ui;

        public async UniTask OnBootCompletedAsync(CancellationToken cancellationToken)
            => await _ui.OpenAsync<CounterPresenter>(cancellationToken);
    }
}
#endif
