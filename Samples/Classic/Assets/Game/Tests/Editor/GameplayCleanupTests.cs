using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Features.Progression;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Platform;
using HCGF.UI;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public sealed class GameplayCleanupTests
    {
        // Each seam can fail after acquiring its resource, matching SDK partial-initialization failures.
        private sealed class Resources : IGameObjectPool, IAudioService, IPreloadService, IGameRecorderService, IUIService
        {
            public string FailEnter;
            public bool FailCleanup;
            public readonly HashSet<string> Owned = new HashSet<string>();
            public readonly List<string> Attempts = new List<string>();
            private void Acquire(string key) { Owned.Add(key); if (FailEnter == key) throw new InvalidOperationException(key); }
            private void Release(string key) { Attempts.Add(key); if (FailCleanup) throw new InvalidOperationException(key); Owned.Remove(key); }
            public bool MusicEnabled { get; set; }
            public bool SfxEnabled { get; set; }
            public UniTask PreloadSfxAsync(string path, CancellationToken ct = default) { Acquire("sfx"); return UniTask.CompletedTask; }
            public UniTask PlayMusicAsync(string path, float fade = .5f, CancellationToken ct = default) { Acquire("music"); return UniTask.CompletedTask; }
            public void StopMusic(float fade = .3f) => Release("music");
            public void PlaySfx(string path, float volume = 1, float pitch = 1) { }
            public void ReleaseSfxCache() => Release("sfx");
            public bool IsPaused => Owned.Contains("preload");
            public bool IsDownloading => false;
            public void EnqueueTags(params string[] tags) { }
            public void Pause() => Acquire("preload");
            public void Resume() => Release("preload");
            public bool IsSupported => true;
            public bool IsRecording => Owned.Contains("recording");
            public bool HasRecordedClip => false;
            public void StartRecording(int seconds = 120) => Acquire("recording");
            public void StopRecording() => Release("recording");
            public UniTask<bool> ShareRecordingAsync(string title, string[] topics = null, CancellationToken ct = default) => UniTask.FromResult(false);
            public UniTask PrewarmAsync(string path, int count, CancellationToken ct = default) { Acquire("pool"); return UniTask.CompletedTask; }
            public UniTask<GameObject> SpawnAsync(string p, Vector3 v, Quaternion q, Transform parent = null, CancellationToken ct = default) => throw new NotSupportedException();
            public bool TrySpawn(string p, Vector3 v, Quaternion q, Transform parent, out GameObject value) { value = null; return false; }
            public bool TryRent(string p, Vector3 v, Quaternion q, Transform parent, out GameObjectRental value) { value = default; return false; }
            public UniTask<GameObjectRental> RentAsync(string p, Vector3 v, Quaternion q, Transform parent = null, CancellationToken ct = default) => throw new NotSupportedException();
            public void Despawn(GameObject value) { }
            public void Clear(string p) { }
            public void ClearAll() { }
            public void TrimInactive() => Release("pool");
            public UniTask<T> OpenAsync<T>(CancellationToken ct = default) where T : class, IPresenter { Acquire("hud"); return UniTask.FromResult<T>(null); }
            public UniTask<T> OpenAsync<T,A>(A args, CancellationToken ct = default) where T : class, IPresenter<A> => throw new NotSupportedException();
            public UniTask CloseAsync<T>(CancellationToken ct = default) where T : class, IPresenter
            { Assert.IsFalse(ct.IsCancellationRequested); Release("hud"); return UniTask.CompletedTask; }
            public UniTask CloseAsync(IPresenter p, CancellationToken ct = default) => throw new NotSupportedException();
            public UniTask PreloadAsync<T>(CancellationToken ct = default) where T : class, IPresenter => UniTask.CompletedTask;
            public bool IsOpen<T>() where T : class, IPresenter => false;
            public bool HandleBack() => false;
            public void CloseAll() { }
        }
        [TestCase("preload")] [TestCase("pool")] [TestCase("sfx")] [TestCase("recording")] [TestCase("hud")]
        public void FailedEntryCompensatesOnlyAcquiredResources(string boundary)
        {
            using var progress = new ProgressionModel(); var resources = new Resources { FailEnter = boundary };
            var session = new CombatSession(); var state = new GameplayState(session, progress, new ConfigService(null), resources, resources, resources, resources, resources, null);
            Assert.Throws<InvalidOperationException>(() => state.EnterAsync(default).GetAwaiter().GetResult());
            state.ExitAsync(new CancellationToken(true)).GetAwaiter().GetResult();
            Assert.IsEmpty(resources.Owned); Assert.IsFalse(session.IsPaused.CurrentValue);
            var attempts = resources.Attempts.Count; state.ExitAsync(default).GetAwaiter().GetResult();
            Assert.AreEqual(attempts, resources.Attempts.Count, "Successful cleanup must not repeat");
        }
        [Test]
        public void CleanupAttemptsEveryResourceAndRetainsFailuresForRetry()
        {
            using var progress = new ProgressionModel(); var resources = new Resources();
            var state = new GameplayState(new CombatSession(), progress, new ConfigService(null), resources, resources, resources, resources, resources, null);
            state.EnterAsync(default).GetAwaiter().GetResult(); resources.FailCleanup = true;
            var error = Assert.Throws<AggregateException>(() => state.ExitAsync(default).GetAwaiter().GetResult());
            Assert.AreEqual(6, error.InnerExceptions.Count); Assert.AreEqual(6, resources.Attempts.Count); Assert.AreEqual(6, resources.Owned.Count);
            resources.FailCleanup = false; state.ExitAsync(default).GetAwaiter().GetResult(); Assert.IsEmpty(resources.Owned);
        }
    }
}
