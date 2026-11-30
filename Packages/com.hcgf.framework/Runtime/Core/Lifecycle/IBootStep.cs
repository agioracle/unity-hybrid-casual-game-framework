using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core.Lifecycle
{
    /// <summary>
    /// One step of the boot pipeline (Pipeline / Chain-of-Responsibility).
    /// Each module contributes its own step (platform SDK init, asset init + patch, config load, save load ...).
    /// Steps run sequentially in ascending <see cref="Order"/>; use the <see cref="BootOrder"/> constants as anchors.
    /// </summary>
    public interface IBootStep
    {
        int Order { get; }
        string Description { get; }

        /// <summary>Weight of this step in the overall progress bar.</summary>
        float Weight { get; }

        /// <summary>Whether a failure may be retried (network bound steps should return true).</summary>
        bool Retryable { get; }

        UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken);
    }

    public static class BootOrder
    {
        public const int Platform = 0;
        public const int Assets = 100;
        public const int Config = 200;
        public const int Save = 300;
        public const int Services = 400;
        public const int Game = 1000;
    }

    /// <summary>
    /// The game's entry hook, invoked after every boot step succeeded. Every game must register exactly one,
    /// e.g. <c>builder.Register&lt;IGameEntry, MyGameEntry&gt;(Lifetime.Singleton)</c>.
    /// </summary>
    public interface IGameEntry
    {
        UniTask OnBootCompletedAsync(CancellationToken cancellationToken);
    }
}
