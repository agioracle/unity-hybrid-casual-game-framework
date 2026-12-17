using System;
using System.Collections.Generic;
using System.Globalization;

namespace HCGF.Config.Remote
{
    public sealed class RemoteValues
    {
        private Dictionary<string, string> _values = new Dictionary<string, string>(32, StringComparer.Ordinal);

        public void ApplyOverrides(IReadOnlyDictionary<string, string> overrides)
        {
            if (overrides == null) return;
            var staged = new Dictionary<string, string>(_values, StringComparer.Ordinal);
            foreach (var kv in overrides)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) throw new ArgumentException("Remote config key required.");
                staged[kv.Key] = kv.Value ?? string.Empty;
            }
            _values = staged;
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
}
