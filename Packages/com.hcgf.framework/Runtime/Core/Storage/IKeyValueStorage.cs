using UnityEngine;

namespace HCGF.Core.Storage
{
    /// <summary>
    /// Platform-neutral key/value persistence (Strategy/Adapter). Implementations:
    /// PlayerPrefs (native app / editor / browser WebGL), WeChat <c>wx.setStorageSync</c>, Douyin storage, cloud saves...
    /// Defined in Core so both the Save module and Platform adapters can depend on it without depending on each other.
    /// </summary>
    public interface IKeyValueStorage
    {
        bool HasKey(string key);
        string GetString(string key, string defaultValue = null);
        void SetString(string key, string value);
        int GetInt(string key, int defaultValue = 0);
        void SetInt(string key, int value);
        void Delete(string key);

        /// <summary>Force pending writes to disk (no-op where writes are synchronous).</summary>
        void Flush();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class PlayerPrefsStorage : IKeyValueStorage
    {
        public bool HasKey(string key) => PlayerPrefs.HasKey(key);
        public string GetString(string key, string defaultValue = null) => PlayerPrefs.GetString(key, defaultValue);
        public void SetString(string key, string value) => PlayerPrefs.SetString(key, value);
        public int GetInt(string key, int defaultValue = 0) => PlayerPrefs.GetInt(key, defaultValue);
        public void SetInt(string key, int value) => PlayerPrefs.SetInt(key, value);
        public void Delete(string key) => PlayerPrefs.DeleteKey(key);
        public void Flush() => PlayerPrefs.Save();
    }
}
