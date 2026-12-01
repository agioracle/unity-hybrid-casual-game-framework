using Game.Core.Configs;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Project-specific Editor utility demonstrating the <c>Assets/Game/Editor/</c> workflow:
    /// auto-binds exported JSON configs &amp; localization tables into <c>Assets/Game/Data/ConfigManifest.asset</c>.
    /// </summary>
    public static class ConfigManifestRefreshTool
    {
        private const string ManifestPath = "Assets/Game/Data/ConfigManifest.asset";
        private const string LevelsPath = "Assets/Game/Data/Configs/Tables/levels.json";
        private const string ShopPath = "Assets/Game/Data/Configs/Tables/shop.json";
        private const string LocEnPath = "Assets/Game/Data/Configs/Localization/loc_en.json";
        private const string LocZhPath = "Assets/Game/Data/Configs/Localization/loc_zh.json";

        [MenuItem("Game/Refresh Config Manifest")]
        public static void RefreshConfigManifest()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>(ManifestPath);
            if (manifest == null)
            {
                manifest = ScriptableObject.CreateInstance<ConfigManifest>();
                AssetDatabase.CreateAsset(manifest, ManifestPath);
            }

            manifest.levelsJson = AssetDatabase.LoadAssetAtPath<TextAsset>(LevelsPath);
            manifest.shopJson = AssetDatabase.LoadAssetAtPath<TextAsset>(ShopPath);
            manifest.locEnJson = AssetDatabase.LoadAssetAtPath<TextAsset>(LocEnPath);
            manifest.locZhJson = AssetDatabase.LoadAssetAtPath<TextAsset>(LocZhPath);

            EditorUtility.SetDirty(manifest);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Game.Editor] Refreshed {ManifestPath} (levels={manifest.levelsJson != null}, shop={manifest.shopJson != null}, en={manifest.locEnJson != null}, zh={manifest.locZhJson != null}).");
        }
    }
}
