using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core.Commands
{
    // ---------------------------------------------------------------------------------------------
    // Command pattern, CQRS-lite flavour:
    //   * A command is a small immutable *struct* describing an intent (AddCurrencyCommand, CompleteLevelCommand).
    //   * A handler owns the business logic and is resolved from the DI container.
    //   * Presenters / gameplay code never mutate models directly; they send commands through ICommandBus.
    // This gives a single, testable, interceptable choke-point for every state mutation
    // (analytics, logging, validation, replay, anti-cheat ...), without allocations per command.
    // ---------------------------------------------------------------------------------------------

    /// <summary>Synchronous handler for <typeparamref name="TCommand"/>.</summary>
    public interface ICommandHandler<TCommand>
    {
        void Handle(in TCommand command);
    }

    /// <summary>Synchronous handler that returns a result (e.g. "spend currency" -> success).</summary>
    public interface ICommandHandler<TCommand, out TResult>
    {
        TResult Handle(in TCommand command);
    }

    /// <summary>Asynchronous handler (e.g. "claim reward with ad").</summary>
    public interface IAsyncCommandHandler<TCommand>
    {
        UniTask HandleAsync(TCommand command, CancellationToken cancellationToken);
    }

    /// <summary>Asynchronous handler with a result.</summary>
    public interface IAsyncCommandHandler<TCommand, TResult>
    {
        UniTask<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Self-contained command object for the classic GoF form: used by <see cref="CommandHistory"/> (undo/redo)
    /// for puzzle / merge / sort style games.
    /// </summary>
    public interface IUndoableCommand
    {
        void Execute();
        void Undo();
    }

    /// <summary>Self-contained asynchronous command used by <see cref="AsyncCommandQueue"/>.</summary>
    public interface IAsyncCommand
    {
        UniTask ExecuteAsync(CancellationToken cancellationToken);
    }

    /// <summary>Cross-cutting hook around every command sent through the bus (logging, analytics, profiling).</summary>
    public interface ICommandInterceptor
    {
        void OnBefore<TCommand>(in TCommand command);
        void OnAfter<TCommand>(in TCommand command, System.Exception error);
    }

    /// <summary>Dispatches commands to their DI-registered handlers.</summary>
    public interface ICommandBus
    {
        void Send<TCommand>(in TCommand command);
        TResult Send<TCommand, TResult>(in TCommand command);
        UniTask SendAsync<TCommand>(TCommand command, CancellationToken cancellationToken = default);
        UniTask<TResult> SendAsync<TCommand, TResult>(TCommand command, CancellationToken cancellationToken = default);
        void AddInterceptor(ICommandInterceptor interceptor);
    }
}
