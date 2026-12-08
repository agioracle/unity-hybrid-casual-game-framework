using HCGF.Assets;
using HCGF.Network;
using HCGF.Platform;
using HCGF.Save;
using HCGF.UI;
using UnityEngine;

namespace HCGF.Bootstrap
{
    /// <summary>
    /// Single ScriptableObject holding every framework module's configuration for a target profile
    /// (e.g., <c>FrameworkSettings_App.asset</c>, <c>FrameworkSettings_MiniGame.asset</c>).
    /// Game-specific economy/progression settings live in the Game Template layer.
    /// </summary>
    [CreateAssetMenu(menuName = "HCGF/Framework Settings", fileName = "FrameworkSettings")]
    public sealed class FrameworkSettings : ScriptableObject
    {
        [Tooltip("Stable save namespace. Set once per game before launch; changing it creates a different player namespace.")]
        public string gameId = "hcgf.sample";
        public PlatformSettings platform = new PlatformSettings();
        public NetworkSettings network = new NetworkSettings();
        public AssetSettings assets = new AssetSettings();
        public UISettings ui = new UISettings();
        public SaveSettings save = new SaveSettings();

        [Header("Boot Pipeline")]
        [Range(0, 5)] public int maxStepRetries = 2;
        [Min(0.2f)] public float retryDelaySeconds = 1.0f;
    }
}
