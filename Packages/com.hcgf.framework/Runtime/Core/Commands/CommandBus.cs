using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core.Commands
{
    /// <summary>
    /// Default <see cref="ICommandBus"/>. Handlers are resolved lazily via a supplied delegate once and cached,
    /// so steady-state dispatch is a dictionary lookup + interface call (no allocations).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class CommandBus : ICommandBus
    {
        private readonly Func<Type, object> _resolveHandler;
        private readonly Dictionary<Type, object> _handlerCache = new Dictionary<Type, object>(64);
        private readonly List<ICommandInterceptor> _interceptors = new List<ICommandInterceptor>(4);

        [UnityEngine.Scripting.Preserve]
        public CommandBus(Func<Type, object> resolveHandler, IEnumerable<ICommandInterceptor> interceptors = null)
        {
            _resolveHandler = resolveHandler ?? throw new ArgumentNullException(nameof(resolveHandler));
            if (interceptors != null)
            {
                foreach (var interceptor in interceptors) AddInterceptor(interceptor);
            }
        }

        public void AddInterceptor(ICommandInterceptor interceptor)
        {
            if (interceptor != null && !_interceptors.Contains(interceptor)) _interceptors.Add(interceptor);
        }

        public void Send<TCommand>(in TCommand command)
        {
            var handler = GetHandler<ICommandHandler<TCommand>>();
            Before(command);
            try
            {
                handler.Handle(command);
                After(command, null);
            }
            catch (Exception e)
            {
                After(command, e);
                throw;
            }
        }

        public TResult Send<TCommand, TResult>(in TCommand command)
        {
            var handler = GetHandler<ICommandHandler<TCommand, TResult>>();
            Before(command);
            try
            {
                var result = handler.Handle(command);
                After(command, null);
                return result;
            }
            catch (Exception e)
            {
                After(command, e);
                throw;
            }
        }

        public async UniTask SendAsync<TCommand>(TCommand command, CancellationToken cancellationToken = default)
        {
            var handler = GetHandler<IAsyncCommandHandler<TCommand>>();
            Before(command);
            try
            {
                await handler.HandleAsync(command, cancellationToken);
                After(command, null);
            }
            catch (Exception e)
            {
                After(command, e);
                throw;
            }
        }

        public async UniTask<TResult> SendAsync<TCommand, TResult>(TCommand command, CancellationToken cancellationToken = default)
        {
            var handler = GetHandler<IAsyncCommandHandler<TCommand, TResult>>();
            Before(command);
            try
            {
                var result = await handler.HandleAsync(command, cancellationToken);
                After(command, null);
                return result;
            }
            catch (Exception e)
            {
                After(command, e);
                throw;
            }
        }

        private THandler GetHandler<THandler>() where THandler : class
        {
            if (_handlerCache.TryGetValue(typeof(THandler), out var cached)) return (THandler)cached;

            var resolved = _resolveHandler(typeof(THandler));
            if (!(resolved is THandler handler))
            {
                throw new InvalidOperationException(
                    $"No handler registered for {typeof(THandler)}. Use builder.RegisterCommandHandlers<THandler>().");
            }

            _handlerCache[typeof(THandler)] = handler;
            return handler;
        }

        private void Before<TCommand>(in TCommand command)
        {
            for (var i = 0; i < _interceptors.Count; i++) _interceptors[i].OnBefore(command);
        }

        private void After<TCommand>(in TCommand command, Exception error)
        {
            for (var i = 0; i < _interceptors.Count; i++) _interceptors[i].OnAfter(command, error);
        }
    }

    /// <summary>Development-only interceptor that logs every command.</summary>
    public sealed class LoggingCommandInterceptor : ICommandInterceptor
    {
        public void OnBefore<TCommand>(in TCommand command) => Log.Verbose("Command", $"-> {typeof(TCommand).Name}");

        public void OnAfter<TCommand>(in TCommand command, Exception error)
        {
            if (error != null) Log.Error("Command", $"{typeof(TCommand).Name} failed: {error.Message}");
        }
    }
}
