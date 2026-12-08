using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core.FSM
{
    // State pattern for the macro game flow (Boot -> Home -> Gameplay -> Result -> Home ...),
    // and reusable for any async state machine (enemy AI, tutorial, level phases).

    public interface IExitableState
    {
        UniTask ExitAsync(CancellationToken cancellationToken);
    }

    /// <summary>A state entered without arguments.</summary>
    public interface IState : IExitableState
    {
        UniTask EnterAsync(CancellationToken cancellationToken);
    }

    /// <summary>A state that requires a payload, e.g. <c>ResultState : IPayloadState&lt;LevelResult&gt;</c>.</summary>
    public interface IPayloadState<in TPayload> : IExitableState
    {
        UniTask EnterAsync(TPayload payload, CancellationToken cancellationToken);
    }

    /// <summary>Optional per-frame update for the active state (avoids a MonoBehaviour per state).</summary>
    public interface ITickableState
    {
        void Tick(float deltaTime);
    }

    public interface IGameStateMachine
    {
        IExitableState Current { get; }
        bool IsFaulted { get; }

        /// <summary>
        /// Requests a transition. Requests are serialized: calling this while a transition is running queues it.
        /// Do NOT await it inside EnterAsync/ExitAsync; use DeferStateChange.
        /// </summary>
        UniTask ChangeStateAsync<TState>(CancellationToken cancellationToken = default) where TState : class, IState;

        UniTask ChangeStateAsync<TState, TPayload>(TPayload payload, CancellationToken cancellationToken = default)
            where TState : class, IPayloadState<TPayload>;

        void DeferStateChange<TState>(CancellationToken cancellationToken = default) where TState : class, IState;
        void DeferStateChange<TState, TPayload>(TPayload payload, CancellationToken cancellationToken = default)
            where TState : class, IPayloadState<TPayload>;

        event System.Action<IExitableState> StateChanged;
    }
}
