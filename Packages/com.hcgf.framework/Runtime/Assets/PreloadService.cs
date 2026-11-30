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
        private readonly HashSet<string> _queuedOrDone = new HashSet<string>();
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private bool _running;

        [UnityEngine.Scripting.Preserve]
        public PreloadService(IAssetService assets) => _assets = assets;

        public bool IsPaused { get; private set; }
        public bool IsDownloading => _running && !IsPaused;

        public void EnqueueTags(params string[] tags)
        {
            if (tags == null || tags.Length == 0) return;
            for (var i = 0; i < tags.Length; i++)
            {
                var tag = tags[i];
                if (string.IsNullOrEmpty(tag) || !_queuedOrDone.Add(tag)) continue;
                _pendingTags.Enqueue(tag);
            }

            if (!_running && !IsPaused) ProcessAsync().Forget();
        }

        public void Pause()
        {
            if (IsPaused) return;
            IsPaused = true;
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
        }

        public void Resume()
        {
            if (!IsPaused) return;
            IsPaused = false;
            if (!_running && _pendingTags.Count > 0) ProcessAsync().Forget();
        }

        public void Dispose()
        {
            _pendingTags.Clear();
            _cts.Cancel();
            _cts.Dispose();
        }

        private async UniTaskVoid ProcessAsync()
        {
            _running = true;
            try
            {
                while (!IsPaused && _pendingTags.Count > 0)
                {
                    var tag = _pendingTags.Peek();
                    var token = _cts.Token;
                    try
                    {
                        if (_assets.GetDownloadBytes(tag) > 0)
                        {
                            var ok = await _assets.DownloadAsync(new[] { tag }, null, token);
                            if (!ok) Log.Warning("Preload", $"Background preload tag '{tag}' did not complete.");
                        }
                        _pendingTags.Dequeue();
                    }
                    catch (OperationCanceledException)
                    {
                        // Paused mid-tag; leave tag at head of queue for Resume().
                        return;
                    }
                    catch (Exception e)
                    {
                        Log.Warning("Preload", $"Background preload '{tag}' failed: {e.Message}");
                        _pendingTags.Dequeue();
                    }
                }
            }
            finally
            {
                _running = false;
            }
        }
    }
}
