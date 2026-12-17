using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using UnityEngine;
using VContainer.Unity;
using Object = UnityEngine.Object;

namespace HCGF.Audio
{
    public interface IAudioService
    {
        bool MusicEnabled { get; set; }
        bool SfxEnabled { get; set; }

        UniTask PlayMusicAsync(string location, float fadeSeconds = 0.5f, CancellationToken cancellationToken = default);
        void StopMusic(float fadeSeconds = 0.3f);

        UniTask PreloadSfxAsync(string location, CancellationToken cancellationToken = default);

        /// <summary>Fire-and-forget SFX. Plays immediately if preloaded, otherwise after loading.</summary>
        void PlaySfx(string location, float volume = 1f, float pitch = 1f);

        /// <summary>Releases cached SFX clips (e.g. on leaving gameplay).</summary>
        void ReleaseSfxCache();
    }

    /// <summary>
    /// AudioSource-based implementation: one music source + a fixed round-robin pool of SFX sources
    /// (allocated together on first playback), per-clip rate limiting to avoid "coin spam" clipping/CPU spikes,
    /// automatic muting on app pause and ad playback.
    /// <para>Mini games: WeChat/Douyin can provide an InnerAudioContext-based implementation of this interface
    /// for lower latency and memory; register it from the platform installer.</para>
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class AudioService : IAudioService, IInitializable, IDisposable
    {
        private const string MusicKey = "hcgf.audio.music";
        private const string SfxKey = "hcgf.audio.sfx";
        private const int SfxVoices = 8;
        private const float MinSameClipInterval = 0.05f;

        private readonly IAssetService _assets;
        private readonly IKeyValueStorage _storage;
        private readonly Dictionary<string, AssetLease<AudioClip>> _sfxCache = new Dictionary<string, AssetLease<AudioClip>>();
        private readonly Dictionary<string, float> _lastPlayed = new Dictionary<string, float>();
        private readonly HashSet<string> _sfxLoading = new HashSet<string>();
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>(2);
        private readonly IEventBus _bus;

        private GameObject _root;
        private AudioSource _music;
        private AudioSource[] _sfx;
        private int _nextVoice;
        private AssetLease<AudioClip> _musicLease;
        private CancellationTokenSource _musicCts;
        private bool _musicEnabled = true;
        private bool _sfxEnabled = true;
        private bool _isAppPaused;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private bool _stopping;
        private bool _disposed;
        private int _operations;
        private long _cacheGeneration;
        private bool _isAdInterrupted;

        [UnityEngine.Scripting.Preserve]
        public AudioService(IAssetService assets, IKeyValueStorage storage, IEventBus bus)
        {
            _assets = assets;
            _storage = storage;
            _bus = bus;
        }

        public bool MusicEnabled
        {
            get => _musicEnabled;
            set
            {
                _musicEnabled = value;
                if (_music != null) _music.mute = !value;
                _storage.SetInt(MusicKey, value ? 1 : 0);
            }
        }

        public bool SfxEnabled
        {
            get => _sfxEnabled;
            set
            {
                _sfxEnabled = value;
                _storage.SetInt(SfxKey, value ? 1 : 0);
            }
        }

        private void EnsureSources()
        {
            if (_root != null) return;
            _root = new GameObject("[HCGF.Audio]");
            if (Application.isPlaying) Object.DontDestroyOnLoad(_root);

            _music = _root.AddComponent<AudioSource>();
            _music.loop = true;
            _music.playOnAwake = false;

            _sfx = new AudioSource[SfxVoices];
            for (var i = 0; i < SfxVoices; i++)
            {
                _sfx[i] = _root.AddComponent<AudioSource>();
                _sfx[i].playOnAwake = false;
            }

            _music.mute = !_musicEnabled;
        }

        public void Initialize()
        {
            _musicEnabled = _storage.GetInt(MusicKey, 1) == 1;
            _sfxEnabled = _storage.GetInt(SfxKey, 1) == 1;

            _subscriptions.Add(_bus.Subscribe<AudioInterruptEvent>(e =>
            {
                _isAdInterrupted = e.Interrupted;
                ApplyListenerPause();
            }));
            _subscriptions.Add(_bus.Subscribe<AppPauseEvent>(e =>
            {
                _isAppPaused = e.IsPaused;
                ApplyListenerPause();
            }));
        }

        // Track app pause and ad interruption independently so clearing one never unpauses while the other is active.
        private void ApplyListenerPause() => AudioListener.pause = _isAppPaused || _isAdInterrupted;

        public async UniTask PlayMusicAsync(string location, float fadeSeconds = 0.5f, CancellationToken cancellationToken = default)
        {
            ThrowIfStopping();
            _musicCts?.Cancel();
            _musicCts?.Dispose();
            _musicCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            var ct = _musicCts.Token;
            AssetLease<AudioClip> lease = null;
            _operations++;
            try
            {
                lease = await _assets.LoadAsync<AudioClip>(location, ct);
                ct.ThrowIfCancellationRequested();
                EnsureSources();
                if (_music.isPlaying) await FadeAsync(_music, _music.volume, 0f, fadeSeconds, ct);
                ct.ThrowIfCancellationRequested();
                _music.Stop();
                _music.clip = null;
                _musicLease?.Dispose();
                _musicLease = lease;
                lease = null;
                _music.clip = _musicLease.Asset;
                _music.volume = 0f;
                _music.Play();
                await FadeAsync(_music, 0f, 1f, fadeSeconds, ct);
            }
            finally { lease?.Dispose(); _operations--; }
        }

        public void StopMusic(float fadeSeconds = 0.3f)
        {
            if (_stopping) return;
            _musicCts?.Cancel();
            _musicCts?.Dispose();
            _musicCts = new CancellationTokenSource();
            StopMusicAsync(fadeSeconds, _musicCts.Token).Forget();
        }

        public async UniTask PreloadSfxAsync(string location, CancellationToken cancellationToken = default)
        {
            ThrowIfStopping();
            if (_sfxCache.ContainsKey(location) || !_sfxLoading.Add(location)) return;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            var generation = _cacheGeneration;
            AssetLease<AudioClip> lease = null;
            _operations++;
            try
            {
                lease = await _assets.LoadAsync<AudioClip>(location, linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                if (generation != _cacheGeneration) return;
                _sfxCache[location] = lease;
                lease = null;
            }
            finally
            {
                lease?.Dispose();
                _sfxLoading.Remove(location);
                _operations--;
            }
        }

        public void PlaySfx(string location, float volume = 1f, float pitch = 1f)
        {
            if (_stopping || !_sfxEnabled) return;

            var now = Time.unscaledTime;
            if (_lastPlayed.TryGetValue(location, out var last) && now - last < MinSameClipInterval) return;
            _lastPlayed[location] = now;

            if (_sfxCache.TryGetValue(location, out var lease))
            {
                PlayOnVoice(lease.Asset, volume, pitch);
            }
            else
            {
                LoadAndPlayAsync(location, volume, pitch).Forget();
            }
        }

        public void ReleaseSfxCache()
        {
            _cacheGeneration++;
            if (_sfx != null) foreach (var voice in _sfx) if (voice != null) voice.Stop();
            foreach (var lease in _sfxCache.Values) lease.Dispose();
            _sfxCache.Clear();
            _lastPlayed.Clear();
        }

        public void StopAccepting()
        {
            if (_stopping) return;
            _stopping = true;
            _lifetime.Cancel();
            _musicCts?.Cancel();
        }

        public async UniTask DrainAsync()
        {
            StopAccepting();
            if (_operations != 0) await UniTask.WaitUntil(() => _operations == 0);
            Dispose();
            if (_root != null && Application.isPlaying) await UniTask.WaitUntil(() => _root == null);
        }

        private void ThrowIfStopping()
        {
            if (_stopping) throw new ObjectDisposedException(nameof(AudioService));
        }

        public void Dispose()
        {
            if (_disposed) return;
            StopAccepting();
            _disposed = true;
            _lifetime.Dispose();
            foreach (var s in _subscriptions) s.Dispose();
            _subscriptions.Clear();
            _musicCts?.Cancel();
            _musicCts?.Dispose();
            if (_music != null) { _music.Stop(); _music.clip = null; }
            _musicLease?.Dispose();
            _musicLease = null;
            ReleaseSfxCache();
            if (_root != null)
            {
                if (Application.isPlaying) Object.Destroy(_root);
                else Object.DestroyImmediate(_root);
            }
            AudioListener.pause = false;
        }

        private async UniTaskVoid LoadAndPlayAsync(string location, float volume, float pitch)
        {
            try
            {
                await PreloadSfxAsync(location);
                if (!_stopping && _sfxCache.TryGetValue(location, out var lease)) PlayOnVoice(lease.Asset, volume, pitch);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Log.Warning("Audio", $"SFX '{location}' failed: {e.Message}");
            }
        }

        private void PlayOnVoice(AudioClip clip, float volume, float pitch)
        {
            EnsureSources();
            // Prefer an idle AudioSource first so pitch changes on a new SFX never warp a playing one;
            // fall back to round-robin voice stealing only when all voices are busy.
            AudioSource selected = null;
            for (var i = 0; i < _sfx.Length; i++)
            {
                var idx = (_nextVoice + i) % _sfx.Length;
                if (_sfx[idx].isPlaying) continue;
                selected = _sfx[idx];
                _nextVoice = (idx + 1) % _sfx.Length;
                break;
            }

            if (selected == null)
            {
                selected = _sfx[_nextVoice];
                _nextVoice = (_nextVoice + 1) % _sfx.Length;
                selected.Stop();
            }

            selected.pitch = pitch;
            selected.PlayOneShot(clip, volume);
        }

        private async UniTaskVoid StopMusicAsync(float fadeSeconds, CancellationToken ct)
        {
            _operations++;
            try
            {
                if (_music == null || !_music.isPlaying) return;
                var cancelled = await FadeAsync(_music, _music.volume, 0f, fadeSeconds, ct).SuppressCancellationThrow();
                if (cancelled || _stopping) return;
                _music.Stop();
                _music.clip = null;
                _musicLease?.Dispose();
                _musicLease = null;
            }
            finally { _operations--; }
        }

        private static async UniTask FadeAsync(AudioSource source, float from, float to, float duration, CancellationToken ct)
        {
            if (duration <= 0f)
            {
                source.volume = to;
                return;
            }

            var t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                source.volume = Mathf.Lerp(from, to, t / duration);
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
            }
            source.volume = to;
        }
    }
}
