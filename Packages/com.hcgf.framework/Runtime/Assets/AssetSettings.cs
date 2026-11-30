using System;
using UnityEngine;

namespace HCGF.Assets
{
    public enum AssetPlayMode
    {
        /// <summary>Editor only: AssetDatabase simulation of bundles, no build needed.</summary>
        EditorSimulate,
        /// <summary>All bundles shipped in the package (StreamingAssets). Small single-player apps.</summary>
        Offline,
        /// <summary>Built-in + CDN hot update with local cache. Native Android/iOS apps.</summary>
        Host,
        /// <summary>WebGL / WeChat / Douyin mini games: bundles streamed from CDN, cached by the browser / mini-game FS.</summary>
        Web,
    }

    [Serializable]
    public sealed class AssetSettings
    {
        public string packageName = "DefaultPackage";

        [Header("Play mode per environment")]
        public AssetPlayMode editorPlayMode = AssetPlayMode.EditorSimulate;
        public AssetPlayMode appPlayMode = AssetPlayMode.Offline;
        public AssetPlayMode webPlayMode = AssetPlayMode.Web;

        [Header("CDN (Host / Web modes)")]
        [Tooltip("e.g. https://cdn.example.com/game/WebGL/v1.0")]
        public string hostServer = "http://127.0.0.1/CDN";
        public string fallbackHostServer = "http://127.0.0.1/CDN";

        [Header("Boot download")]
        [Tooltip("Native apps (Host mode): download every bundle that changed before entering the game.")]
        public bool downloadAllOnBootForApp = true;

        [Tooltip("Tags downloaded during boot. Mini games should keep this minimal (first-screen assets only) and stream the rest on demand.")]
        public string[] bootDownloadTags = Array.Empty<string>();

        public int maxConcurrentDownloads = 8;
        public int downloadRetryCount = 3;

        public AssetPlayMode ResolvePlayMode()
        {
#if UNITY_EDITOR
            return editorPlayMode;
#elif UNITY_WEBGL
            return webPlayMode;
#else
            return appPlayMode;
#endif
        }
    }
}
