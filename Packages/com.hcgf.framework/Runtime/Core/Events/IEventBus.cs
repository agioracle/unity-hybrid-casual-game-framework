using System;

namespace HCGF.Core.Events
{
    /// <summary>
    /// Typed publish/subscribe bus (Observer pattern) for decoupled, cross-module notifications.
    /// <para>
    /// Events are constrained to <c>struct</c> so publishing never allocates. Use events for "something happened"
    /// notifications (fan-out, fire-and-forget). Use <see cref="Commands.ICommandBus"/> for "do something" intents.
    /// </para>
    /// <para>
    /// A custom bus is used instead of MessagePipe because it needs no per-message-type registration under IL2CPP and
    /// keeps WebGL code size small. MessagePipe can be swapped in behind this interface if filters/async handlers are needed.
    /// </para>
    /// </summary>
    public interface IEventBus
    {
        /// <summary>Subscribe to <typeparamref name="T"/>. Dispose the returned token to unsubscribe.</summary>
        IDisposable Subscribe<T>(Action<T> handler) where T : struct;

        /// <summary>Synchronously dispatch <paramref name="evt"/> to all current subscribers.</summary>
        void Publish<T>(T evt) where T : struct;
    }
}
