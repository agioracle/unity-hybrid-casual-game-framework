using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using UnityEngine;

namespace HCGF.UI
{
    /// <summary>Optional UI/platform bridge, installed explicitly by the composition root.</summary>
    public sealed class SafeAreaBootStep : IBootStep, IDisposable
    {
        private readonly Func<Rect> _provider;
        public int Order => BootOrder.Platform + 1;
        public string Description => "Binding UI safe area";
        public float Weight => 0.01f;
        public bool Retryable => false;

        [UnityEngine.Scripting.Preserve]
        public SafeAreaBootStep(Func<Rect> provider) => _provider = provider ?? throw new ArgumentNullException(nameof(provider));

        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SafeAreaFitter.SafeAreaProvider = _provider;
            SafeAreaFitter.InvalidateAll();
            progress?.Report(1f);
            return UniTask.CompletedTask;
        }

        public void Dispose()
        {
            if (SafeAreaFitter.SafeAreaProvider != _provider) return;
            SafeAreaFitter.SafeAreaProvider = null;
            SafeAreaFitter.InvalidateAll();
        }
    }
}
