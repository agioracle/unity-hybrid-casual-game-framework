using System;
using System.Collections.Generic;
using System.Globalization;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;

namespace HCGF.Config
{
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
