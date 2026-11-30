using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using VContainer;
using VContainer.Unity;

namespace HCGF.Save
{
    [Serializable]
    public sealed class SaveSettings
    {
        public const string DefaultIntegritySalt = "hcgf-change-me-per-game";

        [UnityEngine.Tooltip("Seconds between automatic saves of dirty models. 0 disables autosave.")]
        public float autoSaveInterval = 10f;

        [UnityEngine.Tooltip("Sign & obfuscate saves in non-Editor builds using HMAC-SHA256.")]
        public bool enableIntegrityInRelease = true;

        [UnityEngine.Tooltip("Project-specific HMAC salt. Override per game in FrameworkSettings.")]
        public string integritySalt = DefaultIntegritySalt;
    }

    public interface ISaveService
    {
        bool IsLoaded { get; }
        void Register(ISaveable saveable);
        void LoadAll();

        /// <summary>Writes only models that changed since the last save.</summary>
        void SaveDirty();

        void SaveAll();

        /// <summary>Deletes every registered key (GDPR "delete my data", debug menu).</summary>
        void DeleteAll();
    }

    /// <summary>
    /// Coordinates persistence of all <see cref="ISaveable"/> models: loads them during boot, autosaves dirty
    /// models periodically and on pause/quit (mini games are frequently killed in background without a quit callback).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class SaveService : ISaveService, IDisposable
    {
        private readonly IKeyValueStorage _storage;
        private readonly ISerializer _serializer;
        private readonly SaveSettings _settings;
        private readonly ICloudSaveSync _cloudSync;
        private readonly List<ISaveable> _saveables = new List<ISaveable>(16);
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly IDisposable _pauseSubscription;
        private readonly IDisposable _quitSubscription;
        private bool _pushInFlight;
        private bool _pushQueued;

        [Inject]
        public SaveService(
            IKeyValueStorage storage,
            ISerializer serializer,
            IEventBus bus,
            SaveSettings settings,
            ICloudSaveSync cloudSync = null)
        {
            _storage = storage;
            _serializer = serializer;
            _settings = settings;
            _cloudSync = cloudSync;
            _pauseSubscription = bus.Subscribe<AppPauseEvent>(e => { if (e.IsPaused) SaveDirty(); });
            _quitSubscription = bus.Subscribe<AppQuitEvent>(_ => SaveDirty());
        }

        public bool IsLoaded { get; private set; }

        public void Register(ISaveable saveable)
        {
            if (saveable == null) throw new ArgumentNullException(nameof(saveable));
            if (_saveables.Contains(saveable)) return;

            var key = saveable.SaveKey;
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException(
                    $"[HCGF.Save] Saveable model '{saveable.GetType().FullName}' has a null or empty SaveKey.",
                    nameof(saveable));
            }

            for (var i = 0; i < _saveables.Count; i++)
            {
                if (string.Equals(_saveables[i].SaveKey, key, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"[HCGF.Save] Duplicate SaveKey '{key}' detected between '{_saveables[i].GetType().FullName}' and '{saveable.GetType().FullName}'. " +
                        "Every SaveableModel must declare a unique SaveKey to prevent silent save data overwrite.");
                }
            }

            _saveables.Add(saveable);
            if (IsLoaded) saveable.Load(_storage, _serializer); // late registration (e.g. scene-scoped models)
        }

        public void LoadAll()
        {
            for (var i = 0; i < _saveables.Count; i++) _saveables[i].Load(_storage, _serializer);
            if (!IsLoaded && _settings.autoSaveInterval > 0) AutoSaveLoopAsync(_cts.Token).Forget();
            IsLoaded = true;
            Log.Info("Save", $"Loaded {_saveables.Count} saveables");
        }

        public void SaveDirty()
        {
            if (!IsLoaded) return; // never overwrite real data with defaults before load
            var any = false;
            for (var i = 0; i < _saveables.Count; i++)
            {
                if (!_saveables[i].IsDirty) continue;
                _saveables[i].Save(_storage, _serializer);
                any = true;
            }
            if (any)
            {
                _storage.Flush();
                ScheduleCloudPush();
            }
        }

        public void SaveAll()
        {
            if (!IsLoaded) return;
            for (var i = 0; i < _saveables.Count; i++) _saveables[i].Save(_storage, _serializer);
            _storage.Flush();
            ScheduleCloudPush();
        }

        public void DeleteAll()
        {
            for (var i = 0; i < _saveables.Count; i++)
            {
                var key = _saveables[i].SaveKey;
                _storage.Delete(key);
                _storage.Delete($"{key}.bak");
            }
            _storage.Flush();
            for (var i = 0; i < _saveables.Count; i++) _saveables[i].Load(_storage, _serializer);
        }

        public void Dispose()
        {
            SaveDirty();
            _cts.Cancel();
            _cts.Dispose();
            _pauseSubscription.Dispose();
            _quitSubscription.Dispose();
        }

        private void ScheduleCloudPush()
        {
            if (_cloudSync == null || !_cloudSync.IsAvailable || _cts.IsCancellationRequested) return;
            _pushQueued = true;
            if (!_pushInFlight) PushCloudLoopAsync(_cts.Token).Forget();
        }

        private async UniTaskVoid PushCloudLoopAsync(CancellationToken ct)
        {
            _pushInFlight = true;
            try
            {
                while (_pushQueued && !ct.IsCancellationRequested)
                {
                    _pushQueued = false;
                    try
                    {
                        await _cloudSync.PushAsync(_storage, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("Save", $"Cloud save push failed: {ex.Message}");
                    }
                }
            }
            finally
            {
                _pushInFlight = false;
            }
        }

        private async UniTaskVoid AutoSaveLoopAsync(CancellationToken ct)
        {
            var interval = TimeSpan.FromSeconds(_settings.autoSaveInterval);
            while (!ct.IsCancellationRequested)
            {
                var cancelled = await UniTask.Delay(interval, ignoreTimeScale: true, cancellationToken: ct).SuppressCancellationThrow();
                if (cancelled) return;
                SaveDirty();
            }
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SaveBootStep : IBootStep
    {
        private readonly ISaveService _save;
        private readonly IKeyValueStorage _storage;
        private readonly ICloudSaveSync _cloudSync;

        [Inject]
        public SaveBootStep(ISaveService save, IKeyValueStorage storage, ICloudSaveSync cloudSync = null)
        {
            _save = save;
            _storage = storage;
            _cloudSync = cloudSync;
        }

        public int Order => BootOrder.Save;
        public string Description => "Loading progress";
        public float Weight => 0.5f;
        public bool Retryable => false;

        public async UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            if (_cloudSync != null && _cloudSync.IsAvailable)
            {
                try
                {
                    await _cloudSync.PullAsync(_storage, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Warning("Save", $"Cloud save pull skipped (continuing offline): {ex.Message}");
                }
            }

            _save.LoadAll();
        }
    }

    public sealed class SaveInstaller : IInstaller
    {
        private readonly SaveSettings _settings;

        public SaveInstaller(SaveSettings settings) => _settings = settings;

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.Register<ISerializer>(_ =>
            {
                var json = new JsonUtilitySerializer();
#if !UNITY_EDITOR
                if (_settings.enableIntegrityInRelease)
                    return new IntegritySerializer(json, _settings.integritySalt);
#endif
                return json;
            }, Lifetime.Singleton);
            builder.Register<SaveService>(Lifetime.Singleton).As<ISaveService>();
            builder.Register<NullCloudSaveSync>(Lifetime.Singleton).As<ICloudSaveSync>();
            builder.Register<SaveBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    public static class SaveContainerBuilderExtensions
    {
        /// <summary>
        /// Registers a persistent model as a singleton (resolvable as itself and its interfaces) and enrolls it
        /// in the save service so it is loaded during boot and autosaved.
        /// </summary>
        public static void RegisterSaveable<TModel>(this IContainerBuilder builder) where TModel : class, ISaveable
        {
            builder.Register<TModel>(Lifetime.Singleton).AsSelf().AsImplementedInterfaces();
            builder.RegisterBuildCallback(r => r.Resolve<ISaveService>().Register(r.Resolve<TModel>()));
        }
    }
}
