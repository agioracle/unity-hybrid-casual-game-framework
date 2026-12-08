using System;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;

namespace HCGF.Platform
{
    /// <summary>Bypasses SDK write-behind caches. Never substitutes a memory cache for host persistence.</summary>
    public static class MiniGameSyncStorage
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern string HcgfStorageCall(int hostKind, int operation, string key, string value);
#endif
        [Serializable]
        private sealed class Response { public int status; public string value; }

        private static Response Call(int operation, string key, string value = "")
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Storage key is required.", nameof(key));
#if UNITY_WEBGL && !UNITY_EDITOR
            #if HCGF_WECHAT_MINIGAME
            const int hostKind = 0;
#elif HCGF_DOUYIN_MINIGAME
            const int hostKind = 1;
#else
            const int hostKind = -1;
#endif
            var response = JsonUtility.FromJson<Response>(HcgfStorageCall(hostKind, operation, key, value));
            var read = operation == 0 || operation == 3 || operation == 4;
            if (response == null || (response.status != 0 && !(read && response.status == 1)) ||
                ((operation == 0 || operation == 3) && response.status == 0 && response.value == null))
                throw new InvalidOperationException("Mini-game storage operation " + operation + " failed for '" + key + "'; persistence is uncertain.");
            return response;
#else
            throw new PlatformNotSupportedException("Host synchronous storage requires a mini-game WebGL runtime.");
#endif
        }

        public static bool HasKey(string key) => Call(4, key).status == 0;
        public static string GetString(string key, string fallback = null)
        {
            var response = Call(0, key);
            return response.status == 1 ? fallback : response.value;
        }
        public static void SetString(string key, string value) => Call(1, key, value ?? string.Empty);
        public static int GetInt(string key, int fallback = 0)
        {
            var response = Call(3, key);
            if (response.status == 1) return fallback;
            if (int.TryParse(response.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
            throw new InvalidOperationException("Invalid integer preference: " + key);
        }
        public static void SetInt(string key, int value) => SetString(key, value.ToString(CultureInfo.InvariantCulture));
        public static void Delete(string key) => Call(2, key);
    }
}
