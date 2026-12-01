using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Core.Lifecycle;

namespace Game.Bootstrap
{
    [UnityEngine.Scripting.Preserve]
    public sealed class GameEntry : IGameEntry
    {
        private readonly IGameFlowNavigator _navigator;

        [UnityEngine.Scripting.Preserve]
        public GameEntry(IGameFlowNavigator navigator) => _navigator = navigator;

        public UniTask OnBootCompletedAsync(CancellationToken cancellationToken) =>
            _navigator.GoHomeAsync(cancellationToken);
    }
}
