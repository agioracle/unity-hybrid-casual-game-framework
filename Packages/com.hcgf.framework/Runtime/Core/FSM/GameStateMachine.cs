using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Core.FSM
{
    /// <summary>
    /// Async, DI-aware state machine. States are resolved from the container (constructor injection),
    /// transitions are queued so overlapping requests (double-tap on "Play") are handled deterministically.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameStateMachine : IGameStateMachine, ITickable, IDisposable
    {
        private readonly IObjectResolver _resolver;
        private readonly Queue<Transition> _queue = new Queue<Transition>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private ITickableState _tickable;
        private bool _processing;

        [UnityEngine.Scripting.Preserve]
        public GameStateMachine(IObjectResolver resolver)
        {
            _resolver = resolver;
        }

        public IExitableState Current { get; private set; }

        public event Action<IExitableState> StateChanged;

        public UniTask ChangeStateAsync<TState>(CancellationToken cancellationToken = default) where TState : class, IState
        {
            return Schedule(async ct =>
            {
                var next = await SwitchToAsync<TState>(ct);
                await next.EnterAsync(ct);
            }, cancellationToken);
        }

        public UniTask ChangeStateAsync<TState, TPayload>(TPayload payload, CancellationToken cancellationToken = default)
            where TState : class, IPayloadState<TPayload>
        {
            return Schedule(async ct =>
            {
                var next = await SwitchToAsync<TState>(ct);
                await next.EnterAsync(payload, ct);
            }, cancellationToken);
        }

        public void Tick() => _tickable?.Tick(Time.deltaTime);

        public void Dispose()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            while (_queue.Count > 0) _queue.Dequeue().Completion.TrySetCanceled();
        }

        private async UniTask<TState> SwitchToAsync<TState>(CancellationToken ct) where TState : class, IExitableState
        {
            if (Current != null)
            {
                _tickable = null;
                await Current.ExitAsync(ct);
            }

            var next = _resolver.Resolve<TState>();
            Current = next;
            _tickable = next as ITickableState;
            Log.Info("FSM", $"-> {typeof(TState).Name}");
            StateChanged?.Invoke(next);
            return next;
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
