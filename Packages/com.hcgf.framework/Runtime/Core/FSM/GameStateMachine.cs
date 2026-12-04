using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer.Unity;

namespace HCGF.Core.FSM
{
    /// <summary>State type -> factory registry. Populated at composition time via RegisterState or directly in unit tests.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameStateRegistry
    {
        private readonly Dictionary<Type, Func<IExitableState>> _factories = new Dictionary<Type, Func<IExitableState>>();

        public void Register<TState>(Func<TState> factory) where TState : class, IExitableState
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            _factories[typeof(TState)] = factory;
        }

        public TState Resolve<TState>() where TState : class, IExitableState
        {
            if (_factories.TryGetValue(typeof(TState), out var factory)) return (TState)factory();
            throw new KeyNotFoundException($"State {typeof(TState).Name} is not registered. Use builder.RegisterState<{typeof(TState).Name}>().");
        }
    }

    /// <summary>
    /// Async, container-agnostic state machine. States are created via <see cref="GameStateRegistry"/>,
    /// transitions are queued so overlapping requests (double-tap on "Play") are handled deterministically.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameStateMachine : IGameStateMachine, ITickable, IDisposable
    {
        private readonly GameStateRegistry _registry;
        private readonly Queue<Transition> _queue = new Queue<Transition>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private ITickableState _tickable;
        private bool _processing;

        [UnityEngine.Scripting.Preserve]
        public GameStateMachine(GameStateRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public IExitableState Current { get; private set; }

        public event Action<IExitableState> StateChanged;

        public UniTask ChangeStateAsync<TState>(CancellationToken cancellationToken = default) where TState : class, IState
        {
            return Schedule(async ct =>
            {
                var next = await ExitCurrentAndResolveAsync<TState>(ct);
                await EnterAndActivateAsync(next, static (state, token) => state.EnterAsync(token), ct);
            }, cancellationToken);
        }

        public UniTask ChangeStateAsync<TState, TPayload>(TPayload payload, CancellationToken cancellationToken = default)
            where TState : class, IPayloadState<TPayload>
        {
            return Schedule(async ct =>
            {
                var next = await ExitCurrentAndResolveAsync<TState>(ct);
                await EnterAndActivateAsync(next, (state, token) => state.EnterAsync(payload, token), ct);
            }, cancellationToken);
        }

        public void Tick() => _tickable?.Tick(Time.deltaTime);

        public void Dispose()
        {
            _tickable = null;
            _lifetime.Cancel();
            _lifetime.Dispose();
            while (_queue.Count > 0) _queue.Dequeue().Completion.TrySetCanceled();
        }

        private async UniTask<TState> ExitCurrentAndResolveAsync<TState>(CancellationToken ct) where TState : class, IExitableState
        {
            if (Current != null)
            {
                // Detach Current and _tickable before awaiting ExitAsync so the outgoing state is never ticked while exiting.
                _tickable = null;
                var previous = Current;
                Current = null;
                await previous.ExitAsync(ct);
            }

            return _registry.Resolve<TState>();
        }

        private async UniTask EnterAndActivateAsync<TState>(
            TState next,
            Func<TState, CancellationToken, UniTask> enter,
            CancellationToken ct) where TState : class, IExitableState
        {
            _tickable = null;
            try
            {
                await enter(next, ct);
            }
            catch
            {
                _tickable = null;
                Current = null;
                throw;
            }

            // Activate Current/_tickable only after EnterAsync succeeds to avoid ticking a half-initialized state.
            Current = next;
            _tickable = next as ITickableState;
            Log.Info("FSM", $"-> {typeof(TState).Name}");
            StateChanged?.Invoke(next);
        }

        private UniTask Schedule(Func<CancellationToken, UniTask> run, CancellationToken cancellationToken)
        {
            var transition = new Transition(run, cancellationToken);
            _queue.Enqueue(transition);
            if (!_processing) ProcessQueueAsync().Forget();
            return transition.Completion.Task;
        }

        private async UniTaskVoid ProcessQueueAsync()
        {
            _processing = true;
            try
            {
                while (_queue.Count > 0)
                {
                    var transition = _queue.Dequeue();
                    if (transition.Token.IsCancellationRequested || _lifetime.IsCancellationRequested)
                    {
                        transition.Completion.TrySetCanceled();
                        continue;
                    }

                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(transition.Token, _lifetime.Token);
                    try
                    {
                        await transition.Run(linked.Token);
                        transition.Completion.TrySetResult();
                    }
                    catch (OperationCanceledException)
                    {
                        transition.Completion.TrySetCanceled();
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e);
                        transition.Completion.TrySetException(e);
                    }
                }
            }
            finally
            {
                _processing = false;
            }
        }

        private sealed class Transition
        {
            public readonly Func<CancellationToken, UniTask> Run;
            public readonly CancellationToken Token;
            public readonly UniTaskCompletionSource Completion = new UniTaskCompletionSource();

            public Transition(Func<CancellationToken, UniTask> run, CancellationToken token)
            {
                Run = run;
                Token = token;
            }
        }
    }
}
