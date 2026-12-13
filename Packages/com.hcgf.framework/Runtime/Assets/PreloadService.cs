using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;

namespace HCGF.Assets
{
    /// <summary>
    /// Background subpackage/tag pre-downloader for mini games and CDN apps.
    /// Allows warming upcoming level bundles while idle in Lobby and pausing downloads during active gameplay.
    /// </summary>
    public interface IPreloadService
    {
        bool IsPaused { get; }
        bool IsDownloading { get; }
        void EnqueueTags(params string[] tags);
        void Pause();
        void Resume();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class PreloadService : IPreloadService, IDisposable
    {
        private readonly IAssetService _assets;
        private readonly Queue<string> _pendingTags = new Queue<string>();
        private readonly HashSet<string> _queued = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _completed = new HashSet<string>(StringComparer.Ordinal);
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private bool _running;
        private bool _stopping;
        private bool _disposed;
        private bool _resumeRequested;

        [UnityEngine.Scripting.Preserve]
        public PreloadService(IAssetService assets) => _assets = assets;

        public bool IsPaused { get; private set; }
        public bool IsDownloading => _running && !IsPaused;

        public void EnqueueTags(params string[] tags)
        {
            ThrowIfStopping();
            if (tags == null || tags.Length == 0) return;
            for (var i = 0; i < tags.Length; i++)
            {
                var tag = tags[i];
                if (string.IsNullOrEmpty(tag) || _completed.Contains(tag) || !_queued.Add(tag)) continue;
                _pendingTags.Enqueue(tag);
            }

            if (!_running && !IsPaused && _pendingTags.Count > 0) ProcessAsync().Forget();
        }

        public void Pause()
        {
            ThrowIfStopping();
            if (IsPaused) return;
            IsPaused = true;
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
        }

        public void Resume()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PreloadService));
            if (_stopping) return; // State cleanup cannot restart background work.
            if (!IsPaused) return;
            IsPaused = false;
            _resumeRequested = _running;
            if (!_running && _pendingTags.Count > 0) ProcessAsync().Forget();
        }

        public void StopAccepting()
        {
            if (_stopping) return;
            _stopping = true;
            _cts.Cancel();
        }

        public async UniTask DrainAsync()
        {
            StopAccepting();
            if (_running) await UniTask.WaitUntil(() => !_running);
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            StopAccepting();
            _disposed = true;
            _cts.Dispose();
            if (!_running) { _pendingTags.Clear(); _queued.Clear(); }
        }

        private void ThrowIfStopping()
        {
            if (_stopping) throw new ObjectDisposedException(nameof(PreloadService));
        }

        private async UniTaskVoid ProcessAsync()
        {
            _running = true;
            try
            {
                while (!_stopping && !IsPaused && _pendingTags.Count > 0)
                {
                    var tag = _pendingTags.Peek();
                    var token = _cts.Token;
                    try
                    {
                        if (!_assets.IsInitialized)
                        {
                            // Asset backend not initialized yet: leave queued tags intact until resumed/re-triggered after boot.
                            return;
                        }

                        if (_assets.GetDownloadBytes(tag) <= 0)
                        {
                            _pendingTags.Dequeue();
                            _queued.Remove(tag);
                            _completed.Add(tag);
                            continue;
                        }

                        var ok = await _assets.DownloadAsync(new[] { tag }, null, token);
                        token.ThrowIfCancellationRequested();
                        _pendingTags.Dequeue();
                        _queued.Remove(tag);
                        if (ok)
                        {
                            _completed.Add(tag);
                        }
                        else
                        {
                            Log.Warning("Preload", $"Background preload tag '{tag}' did not complete (eligible for retry).");
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // Paused mid-tag; leave tag at head of queue (and in _queued) for Resume().
                        return;
                    }
                    catch (Exception e)
                    {
                        Log.Warning("Preload", $"Background preload '{tag}' failed (eligible for retry): {e.Message}");
                        _pendingTags.Dequeue();
                        _queued.Remove(tag);
                    }
                }
            }
            finally
            {
                _running = false;
                if (_stopping) { _pendingTags.Clear(); _queued.Clear(); }
                else if (_resumeRequested && !IsPaused && _pendingTags.Count > 0)
                {
                    _resumeRequested = false;
                    ProcessAsync().Forget();
                }
            }
        }
    }
}
