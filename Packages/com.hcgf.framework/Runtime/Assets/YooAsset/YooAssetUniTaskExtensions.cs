using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using YooAsset;

namespace HCGF.Assets
{
    /// <summary>Bridges YooAsset operations/handles to UniTask with progress and cancellation.</summary>
    internal static class YooAssetUniTaskExtensions
    {
        public static async UniTask ToUniTask(this AsyncOperationBase operation, IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            while (!operation.IsDone)
            {
                progress?.Report(operation.Progress);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
            progress?.Report(1f);
        }

        public static async UniTask ToUniTask(this HandleBase handle, CancellationToken cancellationToken = default)
        {
            while (!handle.IsDone)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }

        public static void EnsureSucceeded(this AsyncOperationBase operation, string what)
        {
            if (operation.Status != EOperationStatus.Succeed)
            {
                throw new InvalidOperationException($"[YooAsset] {what} failed: {operation.Error}");
            }
        }
    }

    /// <summary>Releases a YooAsset handle; used as the owner of an <see cref="AssetLease{T}"/>.</summary>
    internal sealed class HandleReleaser : IDisposable
    {
        private AssetHandle _handle;

        public HandleReleaser(AssetHandle handle) => _handle = handle;

        public void Dispose()
        {
            _handle?.Release();
            _handle = null;
        }
    }
}
