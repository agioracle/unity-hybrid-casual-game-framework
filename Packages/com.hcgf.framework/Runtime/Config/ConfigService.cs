using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using UnityEngine;

namespace HCGF.Config
{
    /// <summary>Optional, synchronous checks against the complete unpublished batch. Do not retain the resolver.</summary>
    public interface IConfigReferenceValidator
    {
        void ValidateReferences(Func<Type, object> resolve);
    }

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
        private Dictionary<Type, object> _tables = new Dictionary<Type, object>();
        private bool _frozen, _loading;

        [UnityEngine.Scripting.Preserve]
        public ConfigService(IAssetService assets) => _assets = assets;

        public bool IsLoaded { get; private set; }

        public void Register<T>(string location, Func<TextAsset, T> parser) where T : class
        {
            CheckRegistration<T>(location, parser);
            foreach (var entry in _entries)
                if (entry.Type == typeof(T)) throw new InvalidOperationException($"Config {typeof(T).Name} already registered at {entry.Location}; attempted {location}. Use Replace before loading.");
            _entries.Add(new Entry(typeof(T), location, asset => parser(asset)));
        }

        public void Replace<T>(string location, Func<TextAsset, T> parser) where T : class
        {
            CheckRegistration<T>(location, parser);
            var index = _entries.FindIndex(entry => entry.Type == typeof(T));
            if (index < 0) throw new InvalidOperationException($"Config {typeof(T).Name} has no registration to replace.");
            _entries[index] = new Entry(typeof(T), location, asset => parser(asset));
        }
        private void CheckRegistration<T>(string location, Func<TextAsset, T> parser) where T : class
        {
            MainThreadGuard.Require();
            if (_frozen) throw new InvalidOperationException("Config registrations are frozen after loading starts.");
            if (string.IsNullOrWhiteSpace(location)) throw new ArgumentException("Config location required.", nameof(location));
            if (parser == null) throw new ArgumentNullException(nameof(parser));
        }

        public async UniTask LoadAllAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            MainThreadGuard.Require();
            if (_loading) throw new InvalidOperationException("A configuration load is already in progress.");
            _frozen = true; _loading = true;
            try
            {
                var staged = new Dictionary<Type, object>();
                // One owned batch: a failure or cancellation leaves the complete previous generation visible.
                for (var i = 0; i < _entries.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = _entries[i];
                    using var lease = await _assets.LoadAsync<TextAsset>(entry.Location, cancellationToken);
                    staged.Add(entry.Type, entry.Parse(lease.Asset) ?? throw new InvalidOperationException($"Config parser {entry.Type.Name} returned null."));
                    progress?.Report((i + 1f) / _entries.Count);
                }
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var table in staged.Values)
                    if (table is IConfigReferenceValidator validator)
                        validator.ValidateReferences(type => staged[type]);
                cancellationToken.ThrowIfCancellationRequested();
                _tables = staged; IsLoaded = true;
            }
            finally { _loading = false; }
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
    public sealed class LocalConfigBootStep : IBootStep
    {
        private readonly IConfigService _config;

        [UnityEngine.Scripting.Preserve]
        public LocalConfigBootStep(IConfigService config) => _config = config;

        public int Order => BootOrder.Config;
        public string Description => "Loading local tables";
        public float Weight => 1f;
        public bool Retryable => true;
        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
            => _config.LoadAllAsync(progress, cancellationToken);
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
}
