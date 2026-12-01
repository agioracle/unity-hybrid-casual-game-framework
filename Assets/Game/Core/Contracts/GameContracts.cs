using System.Threading;
using Cysharp.Threading.Tasks;

namespace Game.Core
{
    /// <summary>Shared payload passed from Gameplay to Result without coupling peer feature assemblies.</summary>
    public readonly struct LevelOutcomeArgs
    {
        public readonly bool Won;
        public readonly long BaseCoins;

        public LevelOutcomeArgs(bool won, long baseCoins)
        {
            Won = won;
            BaseCoins = baseCoins;
        }
    }

    /// <summary>Read-only combat stats contract consumed by Gameplay and implemented by HeroUpgrade.</summary>
    public interface IHeroCombatStats
    {
        int AttackDamage { get; }
    }

    /// <summary>
    /// Macro flow navigation contract implemented in <c>Game.Bootstrap</c> so peer features
    /// (<c>Home</c>, <c>Gameplay</c>, <c>Result</c>) never reference each other directly.
    /// </summary>
    public interface IGameFlowNavigator
    {
        UniTask GoHomeAsync(CancellationToken cancellationToken = default);
        UniTask StartGameplayAsync(CancellationToken cancellationToken = default);
        UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default);
    }
}
