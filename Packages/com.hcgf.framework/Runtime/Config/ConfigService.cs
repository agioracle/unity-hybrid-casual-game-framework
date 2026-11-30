using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Config
{
    /// <summary>
    /// Read-only game design data (levels, economy, shop, ads policy overrides).
    /// Designed to wrap a table generator such as <b>Luban</b>: register one entry per generated Tables class
    /// with a parser that builds it from a TextAsset (JSON) or bytes (binary).
    /// </summary>
    public interface IConfigService
    {
        bool IsLoaded { get; }
        void Register<T>(string location, Func<TextAsset, T> parser) where T : class;
        UniTask LoadAllAsync(IProgress<float> progress, CancellationToken cancellationToken);
        T Get<T>() where T : class;
        bool TryGet<T>(out T value) where T : class;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ConfigService : IConfigService
    {
        private readonly IAssetService _assets;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Dictionary<Type, object> _tables = new Dictionary<Type, object>();

        [UnityEngine.Scripting.Preserve]
        public ConfigService(IAssetService assets) => _assets = assets;

        public bool IsLoaded { get; private set; }

        public void Register<T>(string location, Func<TextAsset, T> parser) where T : class
        {
            _entries.Add(new Entry(typeof(T), location, asset => parser(asset)));
        }

        public async UniTask LoadAllAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            if (_entries.Count == 0)
            {
                IsLoaded = true;
                return;
            }

            var completed = 0;
            var tasks = new UniTask[_entries.Count];
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                tasks[i] = LoadEntryAsync(entry, cancellationToken).ContinueWith(() =>
                {
                    completed++;
                    progress?.Report((float)completed / _entries.Count);
                });
            }

            await UniTask.WhenAll(tasks);
            IsLoaded = true;
        }

        public T Get<T>() where T : class
        {
            if (_tables.TryGetValue(typeof(T), out var table)) return (T)table;
            throw new KeyNotFoundException($"Config '{typeof(T).Name}' is not registered or not loaded.");
        }

        public bool TryGet<T>(out T value) where T : class
        {
            var found = _tables.TryGetValue(typeof(T), out var table);
            value = found ? (T)table : null;
            return found;
        }

        private async UniTask LoadEntryAsync(Entry entry, CancellationToken ct)
        {
            // Parse, then release the TextAsset immediately: only the parsed tables stay in memory.
            using var lease = await _assets.LoadAsync<TextAsset>(entry.Location, ct);
            _tables[entry.Type] = entry.Parse(lease.Asset);
            Log.Verbose("Config", $"Loaded {entry.Type.Name} from {entry.Location}");
        }

        private readonly struct Entry
        {
            public readonly Type Type;
            public readonly string Location;
            public readonly Func<TextAsset, object> Parse;

            public Entry(Type type, string location, Func<TextAsset, object> parse)
            {
                Type = type;
                Location = location;
                Parse = parse;
            }
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ConfigBootStep : IBootStep
    {
        private readonly IConfigService _config;
        private readonly IRemoteConfigService _remoteConfig;

        [UnityEngine.Scripting.Preserve]
        public ConfigBootStep(IConfigService config, IRemoteConfigService remoteConfig)
        {
            _config = config;
            _remoteConfig = remoteConfig;
        }

        public int Order => BootOrder.Config;
        public string Description => "Loading configs";
        public float Weight => 1f;
        public bool Retryable => true;

        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
            => UniTask.WhenAll(_config.LoadAllAsync(progress, cancellationToken), _remoteConfig.FetchAsync(cancellationToken));
    }

    public sealed class ConfigInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.Register<ConfigService>(Lifetime.Singleton).As<IConfigService>();
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.Register<LocalizationService>(Lifetime.Singleton).As<ILocalizationService>();
            builder.Register<ConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    public static class ConfigContainerBuilderExtensions
    {
        /// <summary>
        /// Declares a config table loaded during boot and resolvable via <see cref="IConfigService.Get{T}"/>.
        /// Example (JSON): <c>builder.RegisterConfig("Config/levels", a =&gt; JsonUtility.FromJson&lt;LevelTable&gt;(a.text));</c>
        /// Example (Luban binary): <c>builder.RegisterConfig("Config/tables", a =&gt; new Tables(file =&gt; new ByteBuf(a.bytes)));</c>
        /// </summary>
        public static void RegisterConfig<T>(this IContainerBuilder builder, string location, Func<TextAsset, T> parser) where T : class
        {
            builder.RegisterBuildCallback(r => r.Resolve<IConfigService>().Register(location, parser));
        }
    }
}
