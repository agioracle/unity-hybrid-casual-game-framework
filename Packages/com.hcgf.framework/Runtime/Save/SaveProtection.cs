using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Storage;

namespace HCGF.Save
{
    /// <summary>
    /// Decorator over <see cref="ISerializer"/> that signs serialized save payloads with HMAC-SHA256
    /// (and optionally Base64/XOR obfuscates them) to deter casual save tampering on mobile and mini games.
    /// Legacy/plaintext JSON is still accepted when <c>acceptLegacyPlaintext</c> is enabled.
    /// </summary>
    public sealed class IntegritySerializer : ISerializer
    {
        private const string Prefix = "HCGF1|";

        private readonly ISerializer _inner;
        private readonly byte[] _keyBytes;
        private readonly bool _obfuscate;
        private readonly bool _acceptLegacyPlaintext;

        public IntegritySerializer(ISerializer inner, string secretKey, bool obfuscate = true, bool acceptLegacyPlaintext = true)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _keyBytes = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(secretKey) ? "hcgf-default-save-key" : secretKey);
            _obfuscate = obfuscate;
            _acceptLegacyPlaintext = acceptLegacyPlaintext;
        }

        public string Serialize<T>(T value)
        {
            var plain = _inner.Serialize(value) ?? string.Empty;
            var payload = _obfuscate ? EncodePayload(plain) : plain;
            var mac = ComputeMac(payload);
            return $"{Prefix}{mac}|{payload}";
        }

        public T Deserialize<T>(string data)
        {
            if (string.IsNullOrEmpty(data)) return default;

            if (!data.StartsWith(Prefix, StringComparison.Ordinal))
            {
                if (_acceptLegacyPlaintext) return _inner.Deserialize<T>(data);
                throw new InvalidOperationException("Unsigned save payload rejected by IntegritySerializer.");
            }

            var sep = data.IndexOf('|', Prefix.Length);
            if (sep <= Prefix.Length) throw new InvalidOperationException("Malformed signed save payload.");

            var mac = data.Substring(Prefix.Length, sep - Prefix.Length);
            var payload = data.Substring(sep + 1);
            var expected = ComputeMac(payload);
            if (!ConstantTimeEquals(mac, expected))
            {
                throw new InvalidOperationException("Save integrity check failed (HMAC mismatch).");
            }

            var plain = _obfuscate ? DecodePayload(payload) : payload;
            return _inner.Deserialize<T>(plain);
        }

        private string ComputeMac(string payload)
        {
            using var hmac = new HMACSHA256(_keyBytes);
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return Convert.ToBase64String(hash);
        }

        private string EncodePayload(string plain)
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            XorInPlace(bytes, _keyBytes);
            return Convert.ToBase64String(bytes);
        }

        private string DecodePayload(string encoded)
        {
            var bytes = Convert.FromBase64String(encoded);
            XorInPlace(bytes, _keyBytes);
            return Encoding.UTF8.GetString(bytes);
        }

        private static void XorInPlace(byte[] data, byte[] key)
        {
            for (var i = 0; i < data.Length; i++) data[i] ^= key[i % key.Length];
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            var diff = 0;
            for (var i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }

    /// <summary>
    /// Optional cloud-save synchronization hook (WeChat Cloud / Douyin Cloud / PlayFab / custom backend).
    /// Pulled automatically during <see cref="SaveBootStep"/> before local models hydrate, and pushed asynchronously after dirty flushes.
    /// </summary>
    public interface ICloudSaveSync
    {
        bool IsAvailable { get; }
        UniTask<bool> PullAsync(IKeyValueStorage localStorage, CancellationToken cancellationToken = default);
        UniTask<bool> PushAsync(IKeyValueStorage localStorage, CancellationToken cancellationToken = default);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class NullCloudSaveSync : ICloudSaveSync
    {
        public bool IsAvailable => false;
        public UniTask<bool> PullAsync(IKeyValueStorage localStorage, CancellationToken cancellationToken = default) => UniTask.FromResult(false);
        public UniTask<bool> PushAsync(IKeyValueStorage localStorage, CancellationToken cancellationToken = default) => UniTask.FromResult(false);
    }
}
