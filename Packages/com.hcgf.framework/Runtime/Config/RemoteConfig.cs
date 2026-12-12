using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;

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
}
