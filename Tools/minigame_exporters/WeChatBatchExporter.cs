using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HCGF.Editor;
using Game.Bootstrap;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using WeChatWASM;

namespace HCGF.Verification.WeChat
{
    public static class WeChatBatchExporter
    {
        public static void ExportMiniGame()
        {
            const string appId = "wx4a4d257bc28799a0";
            var exportRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Builds/WeChatMiniGame"));
            Directory.CreateDirectory(exportRoot);

            // 1. Ensure WebGL profile + HCGF_LOG define so boot/FSM/analytics probes print to DevTools console
            PlatformBuildMenu.SwitchToWeChatMiniGame();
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
                    saltProp.stringValue = "hcgf-wechat-verify-salt-2026";
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(fw);
                }
            }
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;

            PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.WebGL, out var currentDefines);
            var defineSet = new HashSet<string>(currentDefines)
            {
                "HCGF_WECHAT_MINIGAME",
                "HCGF_WECHAT_SDK_INSTALLED",
                "HCGF_LOG",
            };
            PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.WebGL, defineSet.ToArray());

            // 2. Register standard Assets/Game/Scenes/Boot.unity (with GameLifetimeScope + ConfigManifest)
            const string scenePath = "Assets/Game/Scenes/Boot.unity";
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
            AssetDatabase.SaveAssets();

            // 3. Configure WeChat Mini Game Exporter (assetLoadType = 1 -> subpackage in-package loading, zero CDN required)
            var cfg = WXConvertCore.config;
            cfg.ProjectConf.projectName = "HCGF_WeChat_MiniGame";
            cfg.ProjectConf.Appid = appId;
            cfg.ProjectConf.DST = exportRoot;
            cfg.ProjectConf.relativeDST = exportRoot;
            cfg.ProjectConf.assetLoadType = 1;
            cfg.ProjectConf.compressDataPackage = true;
            cfg.ProjectConf.Orientation = WXScreenOritation.Portrait;
            cfg.ProjectConf.MemorySize = 256;

            cfg.CompileOptions.DevelopBuild = false;
            cfg.CompileOptions.Webgl2 = true;
            cfg.CompileOptions.fbslim = false;
            cfg.CompileOptions.Il2CppOptimizeSize = true;
            cfg.CompileOptions.enablePerfAnalysis = false;
            cfg.CompileOptions.showMonitorSuggestModal = false;
            if (File.Exists("/opt/homebrew/bin/node"))
                cfg.CompileOptions.CustomNodePath = "/opt/homebrew/bin";

            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();

            Debug.Log($"[HCGF.Export] Starting WeChat Mini Game export (AppID={appId}) -> {exportRoot}");
            var result = WXConvertCore.DoExport(true);
            Debug.Log($"[HCGF.Export] WeChat DoExport finished with result: {result}");

            if (result != WXConvertCore.WXExportError.SUCCEED)
            {
                throw new InvalidOperationException($"WeChat Mini Game export failed: {result}");
            }
        }
    }
}
