using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HCGF.Editor;
using Game.Bootstrap;
using TTSDK.Tool;
using TTSDK.Tool.API;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HCGF.Verification.Douyin
{
    public static class DouyinBatchExporter
    {
        public static async void ExportMiniGame()
        {
            const string appId = "tt0c217a9c9246818107";
            var exportRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Builds/DouyinMiniGame"));
            Directory.CreateDirectory(exportRoot);

            try
            {
                // 1. Ensure WebGL profile + HCGF_LOG define so boot/FSM/analytics probes print to Douyin DevTools console
                PlatformBuildMenu.SwitchToDouyinMiniGame();
                PlatformBuildMenu.CreatePresetSettings();
                foreach (var guid in AssetDatabase.FindAssets("t:FrameworkSettings", new[] { "Assets/Settings" }))
                {
                    var fwPath = AssetDatabase.GUIDToAssetPath(guid);
                    var fw = AssetDatabase.LoadAssetAtPath<ScriptableObject>(fwPath);
                    if (fw == null) continue;
                    var so = new SerializedObject(fw);
                    var saltProp = so.FindProperty("save.integritySalt");
                    if (saltProp != null && saltProp.stringValue == "hcgf-change-me-per-game")
                    {
                        saltProp.stringValue = "hcgf-douyin-verify-salt-2026";
                        so.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(fw);
                    }
                }
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;

                PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.WebGL, out var currentDefines);
                var defineSet = new HashSet<string>(currentDefines)
                {
                    "HCGF_DOUYIN_MINIGAME",
                    "HCGF_DOUYIN_SDK_INSTALLED",
                    "HCGF_LOG",
                };
                PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.WebGL, defineSet.ToArray());

                // 2. Register standard Assets/Game/Scenes/Boot.unity (with GameLifetimeScope + ConfigManifest)
                const string scenePath = "Assets/Game/Scenes/Boot.unity";
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
                AssetDatabase.SaveAssets();

                // 3. Configure Douyin StarkBuilderSettings (DataLoadType.Package -> in-package data, zero external CDN needed)
                var settings = StarkBuilderSettings.LoadSettings(false);
                settings.appId = appId;
                settings.framework = Framework.Wasm;
                settings.wasmSubFramework = WasmSubFramework.MiniGame;
                settings.OutputDir = exportRoot;
                settings.webglPackagePath = exportRoot;
                settings.orientation = StarkBuilderSettings.Orientation.Portrait;
                settings.wasmMemorySize = 256;
                settings.isWebGL2 = true;
                settings.isDevBuild = false;
                settings.stripEngineCode = true;
                settings.needCompress = false;
                settings.isOldBuildFormat = false;
                settings.dataLoadType = DataLoadType.Package;
                settings.CDN = string.Empty;
                settings.Save();

                Debug.Log($"[HCGF.Export] Starting Douyin Mini Game export (AppID={appId}) -> {exportRoot}");
                var outputPath = await BuildManager.Build(Framework.Wasm, false);
                Debug.Log($"[HCGF.Export] Douyin BuildManager.Build finished -> '{outputPath}'");

                if (string.IsNullOrEmpty(outputPath))
                {
                    Debug.LogError("[HCGF.Export] Douyin BuildManager.Build returned empty outputPath.");
                    EditorApplication.Exit(1);
                    return;
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
        }
    }
}
