using System;
using System.Reflection;
using Game.Core.Configs;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Reimports and validates the generated manifest. Source definitions and GUID bindings
    /// are owned by Sources/ConfigSource/export_configs.py, not this Editor helper.
    /// </summary>
    public static class ConfigManifestRefreshTool
    {
        private const string ManifestPath = "Assets/Game/Data/ConfigManifest.asset";

        [MenuItem("Game/Refresh Config Manifest")]
        public static void RefreshConfigManifest()
        {
            AssetDatabase.ImportAsset(ManifestPath, ImportAssetOptions.ForceUpdate);
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>(ManifestPath);
            if (manifest == null)
                throw new InvalidOperationException("Generated ConfigManifest is missing. Run python3 Sources/ConfigSource/export_configs.py.");
            foreach (var field in typeof(ConfigManifest).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (field.FieldType == typeof(TextAsset) && field.GetValue(manifest) == null)
                    throw new InvalidOperationException($"ConfigManifest.{field.Name} is missing. Regenerate configs and check the source binding/GUID.");
            Debug.Log($"[Game.Editor] Imported and validated generated manifest: {ManifestPath}");
        }
    }
}
