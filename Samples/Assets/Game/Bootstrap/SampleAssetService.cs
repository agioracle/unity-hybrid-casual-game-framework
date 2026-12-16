using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using HCGF.Assets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Bootstrap
{
    [UnityEngine.Scripting.Preserve]
    public sealed class SampleAssetService : IAssetService, IDisposable
    {
        private readonly ConfigManifest _manifest;
        private readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);

        public void BindPrefab(string location, GameObject prefab)
        {
            RequireActive(default);
            if (IsInitialized) throw new InvalidOperationException("Bind starter prefabs before initialization.");
            if (prefab == null || prefab.scene.IsValid())
                throw new ArgumentException($"Starter prefab '{location}' must reference a prefab asset.");
            if (string.IsNullOrWhiteSpace(location) || location.Trim() != location || _prefabs.ContainsKey(location))
                throw new ArgumentException($"Invalid or duplicate starter prefab address '{location}'.");
            _prefabs.Add(location, prefab);
        }

        private readonly Dictionary<string, AudioClip> _audioClips = new Dictionary<string, AudioClip>();
        [UnityEngine.Scripting.Preserve]
        public SampleAssetService(ConfigManifest manifest)
        {
            _manifest = manifest;
        }

        private bool _disposed;
        public bool IsInitialized { get; private set; }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            IsInitialized = false;
            foreach (var clip in _audioClips.Values)
                if (clip != null) Object.Destroy(clip);
            _audioClips.Clear();
        }

        private void RequireActive(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(SampleAssetService));
        }

        public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            RequireActive(cancellationToken);
            IsInitialized = true;
            progress?.Report(1f);
            return UniTask.CompletedTask;
        }

        public long GetDownloadBytes(params string[] tags) => 0;

        public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            RequireActive(cancellationToken);
            progress?.Report(1f);
            return UniTask.FromResult(true);
        }

        public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : Object
        {
            RequireActive(cancellationToken);
            if (string.IsNullOrWhiteSpace(location)) throw new AssetLoadException(location, "Missing sample asset location.");
            if (typeof(T) == typeof(TextAsset) && _manifest != null)
            {
                var textAsset = _manifest.ResolveByLocation(location);
                if (textAsset != null)
                    return UniTask.FromResult(new AssetLease<T>(textAsset as T, EmptyDisposable.Instance));
            }

            // Boot owns the serialized prefab for the scope lifetime.
            if (typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var prefab))
                return UniTask.FromResult(new AssetLease<T>(prefab as T, EmptyDisposable.Instance));

            if (typeof(T) == typeof(AudioClip) && location.StartsWith("Audio/Sfx/", StringComparison.Ordinal))
            {
                if (!_audioClips.TryGetValue(location, out var clip) || clip == null)
                {
                    var freq = location.EndsWith("reward", StringComparison.Ordinal) ? 740f
                        : location.EndsWith("hit", StringComparison.Ordinal) ? 280f
                        : 520f;
                    clip = CreateSynthTone(location, freq, 0.08f);
                    _audioClips[location] = clip;
                }
                return UniTask.FromResult(new AssetLease<T>(clip as T, EmptyDisposable.Instance));
            }

            if (typeof(T) == typeof(AudioClip) && location.StartsWith("Audio/Music/", StringComparison.Ordinal))
            {
                if (!_audioClips.TryGetValue(location, out var clip) || clip == null)
                {
                    var isBattle = location.EndsWith("battle", StringComparison.Ordinal);
                    clip = CreateSynthBgm(location, isBattle ? 220f : 196f, 2.0f);
                    _audioClips[location] = clip;
                }
                return UniTask.FromResult(new AssetLease<T>(clip as T, EmptyDisposable.Instance));
            }

            throw new AssetLoadException(location, "No starter asset at this address. Select the prefab and use HCGF > Starter > Bind Selected Prefab in Boot, or configure the production backend.");
        }

        public async UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
        {
            var lease = await LoadAsync<GameObject>(location, cancellationToken);
            GameObject instance = null;
            try
            {
                RequireActive(cancellationToken);
                instance = Object.Instantiate(lease.Asset, parent, false);
                instance.AddComponent<AssetReleaseOnDestroy>().Bind(lease);
                instance.SetActive(true);
                return instance;
            }
            catch
            {
                if (instance != null) Object.Destroy(instance);
                lease.Dispose();
                throw;
            }
        }

        public bool IsLocationValid(string location) =>
            !_disposed && !string.IsNullOrWhiteSpace(location) &&
            (_prefabs.ContainsKey(location) ||
             (_manifest != null && _manifest.ResolveByLocation(location) != null) ||
             location.StartsWith("Audio/Sfx/", StringComparison.Ordinal) ||
             location.StartsWith("Audio/Music/", StringComparison.Ordinal));

        public UniTask UnloadUnusedAsync() => Resources.UnloadUnusedAssets().ToUniTask();

        private static AudioClip CreateSynthTone(string name, float frequencyHz, float durationSec)
        {
            const int sampleRate = 22050;
            var samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSec));
            var data = new float[samples];
            for (var i = 0; i < samples; i++)
            {
                var t = (float)i / sampleRate;
                var env = 1f - (float)i / samples;
                data[i] = Mathf.Sin(2f * Mathf.PI * frequencyHz * t) * env * 0.25f;
            }

            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSynthBgm(string name, float rootHz, float durationSec)
        {
            const int sampleRate = 22050;
            var samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSec));
            var data = new float[samples];
            float[] ratios = { 1f, 1.25f, 1.5f, 1.25f };
            var segLen = samples / ratios.Length;
            for (var i = 0; i < samples; i++)
            {
                var seg = Mathf.Min(ratios.Length - 1, i / Mathf.Max(1, segLen));
                var t = (float)i / sampleRate;
                var freq = rootHz * ratios[seg];
                data[i] = (Mathf.Sin(2f * Mathf.PI * freq * t) * 0.06f) + (Mathf.Sin(2f * Mathf.PI * (freq * 0.5f) * t) * 0.04f);
            }

            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private sealed class EmptyDisposable : IDisposable
        {
            public static readonly EmptyDisposable Instance = new EmptyDisposable();
            public void Dispose() { }
        }
    }
}
