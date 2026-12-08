using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;

namespace HCGF.Config
{
    // ============================================================================================
    // Remote Config / A/B Testing Contract
    // ============================================================================================

    /// <summary>
    /// Remote configuration &amp; A/B experiment lookup (e.g., interstitial cooldown tuning, difficulty curves, feature flags).
    /// Backends (HTTP JSON endpoint, Firebase Remote Config, WeChat Cloud, ByteDance Rangers) push string overrides via
    /// <see cref="ApplyOverrides"/> or by replacing <see cref="IRemoteConfigService"/>.
    /// </summary>
    public interface IRemoteConfigService
    {
        bool IsFetched { get; }
        UniTask FetchAsync(CancellationToken cancellationToken = default);
        void ApplyOverrides(IReadOnlyDictionary<string, string> overrides);

        string GetString(string key, string defaultValue = "");
        int GetInt(string key, int defaultValue = 0);
        float GetFloat(string key, float defaultValue = 0f);
        bool GetBool(string key, bool defaultValue = false);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class RemoteConfigService : IRemoteConfigService
    {
        private Dictionary<string, string> _values = new Dictionary<string, string>(32, StringComparer.Ordinal);

        public bool IsFetched { get; private set; }

        public UniTask FetchAsync(CancellationToken cancellationToken = default)
        {
            IsFetched = true;
            return UniTask.CompletedTask;
        }

        public void ApplyOverrides(IReadOnlyDictionary<string, string> overrides)
        {
            if (overrides == null) return;
            var staged = new Dictionary<string, string>(_values, StringComparer.Ordinal);
            foreach (var kv in overrides)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) throw new ArgumentException("Remote config key required.");
                staged[kv.Key] = kv.Value ?? string.Empty;
            }
            _values = staged; IsFetched = true;
        }

        public string GetString(string key, string defaultValue = "")
            => !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out var v) ? v : defaultValue;

        public int GetInt(string key, int defaultValue = 0)
            => !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out var v) &&
               int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : defaultValue;

        public float GetFloat(string key, float defaultValue = 0f)
            => !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out var v) &&
               float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && !float.IsNaN(parsed) && !float.IsInfinity(parsed)
                ? parsed
                : defaultValue;

        public bool GetBool(string key, bool defaultValue = false)
        {
            if (string.IsNullOrEmpty(key) || !_values.TryGetValue(key, out var v)) return defaultValue;
            if (bool.TryParse(v, out var b)) return b;
            return v == "1" || string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase);
        }
    }

    // ============================================================================================
    // Lightweight Key-Based Localization Contract
    // ============================================================================================

    /// <summary>
    /// Lightweight dictionary-backed localization service. Pure string lookup in the framework layer;
    /// TMP font switching and UI component binders live in the Game Template layer.
    /// </summary>
    public interface ILocalizationService
    {
        string CurrentLanguage { get; }
        void LoadLanguageTable(string languageCode, IReadOnlyDictionary<string, string> entries);
        void SetLanguage(string languageCode);
        string Get(string key);
        string Format(string key, params object[] args);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class LocalizationService : ILocalizationService
    {
        private const string PrefKeyLanguage = "hcgf.loc.lang";

        private readonly IEventBus _bus;
        private readonly IKeyValueStorage _storage;
        private readonly Dictionary<string, Dictionary<string, string>> _tables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        [UnityEngine.Scripting.Preserve]
        public LocalizationService(IEventBus bus, IKeyValueStorage storage)
        {
            _bus = bus;
            _storage = storage;
            CurrentLanguage = _storage.GetString(PrefKeyLanguage, "en");
        }

        public string CurrentLanguage { get; private set; }

        public void LoadLanguageTable(string languageCode, IReadOnlyDictionary<string, string> entries)
        {
            if (string.IsNullOrEmpty(languageCode) || entries == null) return;
            if (!_tables.TryGetValue(languageCode, out var table))
            {
                table = new Dictionary<string, string>(entries.Count, StringComparer.Ordinal);
                _tables[languageCode] = table;
            }

            foreach (var kv in entries) table[kv.Key] = kv.Value;
        }

        public void SetLanguage(string languageCode)
        {
            if (string.IsNullOrEmpty(languageCode) ||
                string.Equals(CurrentLanguage, languageCode, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            CurrentLanguage = languageCode;
            _storage.SetString(PrefKeyLanguage, languageCode);
            _bus.Publish(new LanguageChangedEvent(languageCode));
        }

        /// <summary>Looks up <paramref name="key"/> in <see cref="CurrentLanguage"/>, falling back to <c>"en"</c> and finally the raw key.</summary>
        public string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            if (_tables.TryGetValue(CurrentLanguage, out var active) && active.TryGetValue(key, out var val)) return val;
            if (_tables.TryGetValue("en", out var fallback) && fallback.TryGetValue(key, out var enVal)) return enVal;
            return key;
        }

        public string Format(string key, params object[] args)
        {
            var template = Get(key);
            if (args == null || args.Length == 0) return template;
            try
            {
                return string.Format(CultureInfo.InvariantCulture, template, args);
            }
            catch (FormatException)
            {
                return template;
            }
        }
    }
}
