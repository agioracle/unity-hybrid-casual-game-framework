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

        private bool _frozen;
        public void Freeze() => _frozen = true;
        public void Replace<TState>(Func<TState> factory) where TState : class, IExitableState
        {
            if (_frozen) throw new InvalidOperationException("State registrations are frozen.");
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            if (!_factories.ContainsKey(typeof(TState))) throw new InvalidOperationException("State is not registered.");
            _factories[typeof(TState)] = factory;
        }

        public void Register<TState>(Func<TState> factory) where TState : class, IExitableState
        {
            if (_frozen) throw new InvalidOperationException("State registrations are frozen.");
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            if (_factories.ContainsKey(typeof(TState)))
                throw new InvalidOperationException($"State {typeof(TState).Name} is already registered.");
            _factories.Add(typeof(TState), factory);
        }

        public TState Resolve<TState>() where TState : class, IExitableState
        {
            Freeze();
            if (_factories.TryGetValue(typeof(TState), out var factory))
                return (TState)factory() ?? throw new InvalidOperationException($"State factory {typeof(TState).Name} returned null.");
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
        private bool _disposed;
        private bool _stopping;
        private IExitableState _cleanupOwner;
        private Exception _fault;
        private bool _invokingLifecycle;
        private readonly TimeSpan _cleanupTimeout;
        private readonly TimeSpan _entryTimeout;
        private UniTaskCompletionSource _lateEntry;
        private UniTaskCompletionSource _cleanup;

        [VContainer.Inject]
        public GameStateMachine(GameStateRegistry registry) : this(registry, 10f) { }

        [UnityEngine.Scripting.Preserve]
        public GameStateMachine(GameStateRegistry registry, float cleanupTimeoutSeconds) : this(registry, cleanupTimeoutSeconds, 60f) { }

        [UnityEngine.Scripting.Preserve]
        public GameStateMachine(GameStateRegistry registry, float cleanupTimeoutSeconds, float entryTimeoutSeconds)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (float.IsNaN(cleanupTimeoutSeconds) || float.IsInfinity(cleanupTimeoutSeconds) || cleanupTimeoutSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(cleanupTimeoutSeconds));
            _cleanupTimeout = TimeSpan.FromSeconds(cleanupTimeoutSeconds);
            if (float.IsNaN(entryTimeoutSeconds) || float.IsInfinity(entryTimeoutSeconds) || entryTimeoutSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(entryTimeoutSeconds));
            _entryTimeout = TimeSpan.FromSeconds(entryTimeoutSeconds);
        }

        public IExitableState Current { get; private set; }
        public bool IsFaulted => _fault != null;
        public bool HasPendingCleanup => _cleanup != null || _lateEntry != null;
        public async UniTask WaitForPendingCleanupAsync()
        {
            if (_lateEntry != null) await _lateEntry.Task;
            if (_cleanup != null) await _cleanup.Task;
        }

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

        public void DeferStateChange<TState>(CancellationToken cancellationToken = default) where TState : class, IState
        {
            Schedule(async ct =>
            {
                var next = await ExitCurrentAndResolveAsync<TState>(ct);
                await EnterAndActivateAsync(next, static (state, token) => state.EnterAsync(token), ct);
            }, cancellationToken, deferred: true).Forget();
        }

        public void DeferStateChange<TState, TPayload>(TPayload payload, CancellationToken cancellationToken = default)
            where TState : class, IPayloadState<TPayload>
        {
            Schedule(async ct =>
            {
                var next = await ExitCurrentAndResolveAsync<TState>(ct);
                await EnterAndActivateAsync(next, (state, token) => state.EnterAsync(payload, token), ct);
            }, cancellationToken, deferred: true).Forget();
        }

        public void StopAccepting()
        {
            if (_stopping) return;
            _stopping = true;
            _tickable = null;
            _lifetime.Cancel();
            while (_queue.Count > 0) _queue.Dequeue().Completion.TrySetCanceled();
        }

        public async UniTask DrainAsync()
        {
            StopAccepting();
            if (_processing) await UniTask.WaitUntil(() => !_processing);
            await WaitForPendingCleanupAsync();
            if (_cleanupOwner != null) await CleanupAsync(_cleanupOwner);
            if (Current != null)
            {
                var state = Current;
                Current = null;
                await CleanupAsync(state);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            StopAccepting();
            _disposed = true;
            _tickable = null;
            _lifetime.Dispose();
            while (_queue.Count > 0) _queue.Dequeue().Completion.TrySetCanceled();
        }

        private async UniTask<TState> ExitCurrentAndResolveAsync<TState>(CancellationToken ct) where TState : class, IExitableState
        {
            ct.ThrowIfCancellationRequested();
            var next = _registry.Resolve<TState>();
            if (Current != null)
            {
                // Detach Current and _tickable before awaiting ExitAsync so the outgoing state is never ticked while exiting.
                _tickable = null;
                var previous = Current;
                Current = null;
                try { await CleanupAsync(previous); }
                catch (Exception error) { _fault = error; throw; }
            }

            ct.ThrowIfCancellationRequested();
            return next;
        }

        private async UniTask EnterAndActivateAsync<TState>(
            TState next,
            Func<TState, CancellationToken, UniTask> enter,
            CancellationToken ct) where TState : class, IExitableState
        {
            _tickable = null;
            using var entryCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            UniTask entering = default;
            var started = false;
            try
            {
                _invokingLifecycle = true;
                try { entering = enter(next, entryCancellation.Token).Preserve(); started = true; }
                finally { _invokingLifecycle = false; }
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                using var timer = deadline.CancelAfterSlim(_entryTimeout, DelayType.Realtime);
                try { await entering.AttachExternalCancellation(deadline.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
                { throw new TimeoutException("State entry exceeded its deadline; possible indirect lifecycle self-wait. Late entry remains owned."); }
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception enterError)
            {
                _tickable = null; Current = null;
                entryCancellation.Cancel();
                if (started && !entering.Status.IsCompleted())
                {
                    // Do not run Exit concurrently with an uncooperative Enter. Fence navigation, cancel and retain ownership.
                    _fault = enterError;
                    var late = new UniTaskCompletionSource(); _lateEntry = late;
                    CleanupLateEntryAsync(next, entering, late).Forget();
                    throw;
                }
                try { await CleanupAsync(next); }
                catch (Exception cleanupError)
                {
                    _fault = new AggregateException(enterError, cleanupError);
                    throw _fault;
                }
                throw;
            }

            // Activate Current/_tickable only after EnterAsync succeeds to avoid ticking a half-initialized state.
            Current = next;
            _tickable = next as ITickableState;
            Log.Info("FSM", $"-> {typeof(TState).Name}");
            StateChanged?.Invoke(next);
        }

        private async UniTaskVoid CleanupLateEntryAsync(IExitableState state, UniTask entering, UniTaskCompletionSource completion)
        {
            try
            {
                try { await entering; } catch (Exception) { /* The original transition already reports failure. */ }
                await CleanupAsync(state);
                completion.TrySetResult();
            }
            catch (Exception error) { _fault = new AggregateException(_fault, error); completion.TrySetResult(); Log.Warning("FSM", "Late entry cleanup failed; ownership remains faulted for explicit shutdown recovery."); }
            finally { if (ReferenceEquals(_lateEntry, completion)) _lateEntry = null; }
        }

        private UniTask Schedule(Func<CancellationToken, UniTask> run, CancellationToken cancellationToken, bool deferred = false)
        {
            if (_disposed || _stopping) throw new ObjectDisposedException(nameof(GameStateMachine));
            if (_fault != null) throw new InvalidOperationException("State cleanup failed; recreate the game scope before navigating.", _fault);
            if (_invokingLifecycle && !deferred)
                throw new InvalidOperationException("Do not await navigation inside Enter/Exit. Use DeferStateChange instead.");
            cancellationToken.ThrowIfCancellationRequested();
            var transition = new Transition(run, cancellationToken);
            _queue.Enqueue(transition);
            if (!_processing) ProcessQueueAsync().Forget();
            return transition.Completion.Task;
        }

        private async UniTask CleanupAsync(IExitableState state)
        {
            var completion = new UniTaskCompletionSource();
            _cleanup = completion;
            _cleanupOwner = state;
            TrackCleanupAsync(state, completion).Forget();
            using var deadline = new CancellationTokenSource();
            using var timer = deadline.CancelAfterSlim(_cleanupTimeout, DelayType.Realtime);
            try { await completion.Task.AttachExternalCancellation(deadline.Token); }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                throw new TimeoutException("State cleanup exceeded its deadline; late cleanup remains owned and navigation is blocked.");
            }
        }

        private async UniTaskVoid TrackCleanupAsync(IExitableState state, UniTaskCompletionSource completion)
        {
            try
            {
                UniTask exiting;
                _invokingLifecycle = true;
                try { exiting = state.ExitAsync(CancellationToken.None); }
                finally { _invokingLifecycle = false; }
                await exiting;
                if (ReferenceEquals(_cleanupOwner, state)) _cleanupOwner = null;
                completion.TrySetResult();
            }
            catch (Exception error)
            {
                if (_fault != null) _fault = new AggregateException(_fault, error);
                completion.TrySetException(error);
            }
            finally { if (ReferenceEquals(_cleanup, completion)) _cleanup = null; }
        }

        private async UniTaskVoid ProcessQueueAsync()
        {
            _processing = true;
            try
            {
                while (_queue.Count > 0)
                {
                    var transition = _queue.Dequeue();
                    if (_disposed || _stopping || transition.Token.IsCancellationRequested)
                    {
                        transition.Completion.TrySetCanceled();
                        continue;
                    }
                    if (_fault != null)
                    {
                        transition.Completion.TrySetException(new InvalidOperationException("State cleanup failed; navigation is blocked.", _fault));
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
