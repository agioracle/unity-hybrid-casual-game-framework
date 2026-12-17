using System;
using System.Collections.Generic;
using System.IO;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Platform;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HCGF.Editor
{
    [CustomEditor(typeof(FrameworkSettings))]
    internal sealed class FrameworkSettingsInspector : UnityEditor.Editor
    {
        [Serializable] private sealed class Marker { public string target = ""; }

        internal enum Workspace { Host, Main, Sample, Target, Standalone }

        internal Workspace Project { get; private set; }
        internal string ProjectLabel { get; private set; }
        internal string Backend { get; private set; }
        internal string Error { get; private set; }
        internal bool? Ads { get; private set; }
        internal bool? Purchases { get; private set; }
        internal bool HasRegistrations => Backend != null;
        internal bool CanRefresh => Project != Workspace.Host;
        private bool showAll, unlockIdentity, assetsOpen, adsOpen, iapOpen;
        private string status;
        private FrameworkSettings bootPreset, effective;
        private PlatformSettingsOverride overlay;
        private SerializedObject preview;

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += PlayModeChanged;
            EditorBuildSettings.sceneListChanged += RequestRefresh;
            EditorSceneManager.sceneSaved += SceneSaved;
            RequestRefresh();
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            EditorBuildSettings.sceneListChanged -= RequestRefresh;
            EditorSceneManager.sceneSaved -= SceneSaved;
            EditorApplication.update -= Refresh;
            ClearPreview();
        }

        private void ClearPreview()
        {
            preview?.Dispose();
            preview = null;
            if (effective != null) DestroyImmediate(effective);
            effective = null;
            bootPreset = null;
            overlay = null;
        }

        private void PlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode || state == PlayModeStateChange.ExitingEditMode)
                RequestRefresh();
        }

        private void SceneSaved(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var entry in EditorBuildSettings.scenes)
                if (entry.enabled && entry.path == scene.path) { RequestRefresh(); break; }
        }

        internal static Workspace Detect(string root)
        {
            bool Exists(string file) => File.Exists(Path.Combine(root, file));
            if (Exists(".hcgf-profile.json")) return Workspace.Target;
            if (Exists("game-profile.json")) return Workspace.Main;
            if (Exists("Tools/creation/host-seed.json") && Exists("Assets/Editor/Creation/CreateGameWindow.cs"))
                return Workspace.Host;
            if (Exists("Packages/manifest.json"))
            {
                var manifest = File.ReadAllText(Path.Combine(root, "Packages/manifest.json"));
                if (manifest.Contains("file:../../Packages/com.hcgf.framework") &&
                    manifest.Contains("file:../../Assets/Template")) return Workspace.Sample;
            }
            return Workspace.Standalone;
        }

        // Coalesce requests and keep scene loading out of OnInspectorGUI and asset import.
        internal void RequestRefresh()
        {
            EditorApplication.update -= Refresh;
            ClearPreview();
            Backend = Error = null;
            Ads = Purchases = null;
            status = null;
            try
            {
                Project = Detect(".");
                switch (Project)
                {
                    case Workspace.Host:
                        ProjectLabel = "Framework host";
                        status = "Waiting for game creation. Use HCGF → Create Game in a fresh project copy.";
                        return;
                    case Workspace.Target:
                        ProjectLabel = "Platform copy";
                        var marker = JsonUtility.FromJson<Marker>(File.ReadAllText(".hcgf-profile.json"));
                        if (string.IsNullOrWhiteSpace(marker?.target))
                            throw new InvalidDataException("Missing target in .hcgf-profile.json. Sync again from the main project.");
                        ProjectLabel += " · " + marker.target;
                        break;
                    case Workspace.Main: ProjectLabel = "Main game"; break;
                    case Workspace.Sample: ProjectLabel = "Samples"; break;
                    default: ProjectLabel = "Unity project"; break;
                }
                var modules = SettingsChecks.ProjectModules?.Invoke();
                if (modules != null)
                {
                    Ads = Array.IndexOf(modules, "ads") >= 0;
                    Purchases = Array.IndexOf(modules, "iap") >= 0;
                }
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    status = "Boot inspection resumes in Edit Mode.";
                    return;
                }
                status = "Checking Boot registrations…";
                EditorApplication.update += Refresh;
            }
            catch (Exception e) { Error = e.Message; }
        }

        private void Refresh()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= Refresh;
            if (this == null || target == null) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                RequestRefresh();
                return;
            }
            status = null;
            try
            {
                var scenes = Array.FindAll(EditorBuildSettings.scenes, s => s.enabled);
                if (scenes.Length != 1 || !File.Exists(scenes[0].path))
                    throw new InvalidOperationException("Enable only the Boot scene in Build Settings.");
                var errors = new List<string>();
                var selected = CompositionAudit.InspectBoot(errors, out _, scope =>
                {
                    using var data = new SerializedObject(scope);
                    bootPreset = data.FindProperty("settings").objectReferenceValue as FrameworkSettings;
                    overlay = data.FindProperty("platformOverride").objectReferenceValue as PlatformSettingsOverride;
                    // Stop before the runtime fallback can assign a transient object to the open scene.
                    if (bootPreset == null) throw new InvalidOperationException("Assign Framework Settings on the Boot scope.");
                });
                if (errors.Count != 0) throw new InvalidOperationException(string.Join("\n", errors));
                if (!selected.TryGetValue(typeof(IAssetService), out var type))
                    throw new InvalidOperationException("Register IAssetService in the Boot scope.");
                if (Project == Workspace.Target && bootPreset == target && overlay != null)
                {
                    effective = overlay.CreateEffective(bootPreset);
                    preview = new SerializedObject(effective);
                }
                Backend = type.IsInterface ? "Custom provider" : type.Name;
                Ads = selected.ContainsKey(typeof(IAdsService));
                Purchases = selected.ContainsKey(typeof(IPurchaseService));
                assetsOpen = type == typeof(YooAssetService);
            }
            catch (Exception e)
            {
                ClearPreview();
                Error = e.Message;
            }
            Repaint();
        }

        private void DrawStatus()
        {
            EditorGUILayout.LabelField(ProjectLabel, EditorStyles.boldLabel);
            if (CanRefresh)
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button("Refresh Boot status")) RequestRefresh();
            }
            if (status != null) EditorGUILayout.HelpBox(status, MessageType.Info);
            if (Error != null)
                EditorGUILayout.HelpBox(Error + "\nFix the project or Boot configuration, then refresh.", MessageType.Warning);
            if (Project == Workspace.Target)
                EditorGUILayout.HelpBox("Read-only. Edit settings in the main game and sync again.", MessageType.Info);
            if (HasRegistrations)
            {
                EditorGUILayout.LabelField("Boot asset backend", Backend);
                if (bootPreset != null && bootPreset != target)
                    EditorGUILayout.HelpBox($"Boot uses {bootPreset.name}. These fields belong to the selected preset.", MessageType.Info);
                if (overlay != null)
                    EditorGUILayout.LabelField(preview == null ? "Boot override" : "Applied override", overlay.name);
            }
            else if (Ads.HasValue)
                EditorGUILayout.LabelField("Module selection from game-profile.json", EditorStyles.miniBoldLabel);
        }

        private SerializedObject Fields => preview ?? serializedObject;

        public override void OnInspectorGUI()
        {
            DrawStatus();
            Fields.Update();
            showAll = EditorGUILayout.ToggleLeft("Show all modules", showAll);
            Field("platform.targetFrameRate");
            Field("platform.keepScreenOnInGameplay");
            Field("maxStepRetries");
            Field("retryDelaySeconds");
            Field("ui");
            Field("save.autoSaveInterval");
            unlockIdentity = EditorGUILayout.Foldout(unlockIdentity, "Save identity (migration required to change)", true);
            if (unlockIdentity)
            {
                EditorGUILayout.HelpBox("Changing the ID or salt can make existing saves unreadable.", MessageType.Warning);
                Field("gameId");
                Field("save.integritySalt");
            }
            Field("network");
            var api = Fields.FindProperty("network.baseUrl").stringValue;
            if (!string.IsNullOrEmpty(api) && !SettingsChecks.ProductionUrl(api))
                EditorGUILayout.HelpBox("Use a non-local HTTPS base URL for production.", MessageType.Warning);
            assetsOpen = EditorGUILayout.Foldout(assetsOpen, "YooAsset download settings", true);
            if (showAll || assetsOpen)
            {
                EditorGUILayout.HelpBox("Download settings only apply with YooAsset. Local backends ignore them.", MessageType.Info);
                Field("assets");
            }
            if (Section(ref adsOpen, "Ads", Ads))
            {
                Field("platform.releaseAdsPolicy");
                Field("platform.interstitialCooldownSeconds");
                Field("platform.rewardedAdUnitId");
                Field("platform.rewardedPlacements");
                Field("platform.interstitialAdUnitId");
                Field("platform.interstitialPlacements");
                Field("platform.requiredRewardedPlacements");
                Field("platform.requiredInterstitialPlacements");
                EditorGUILayout.LabelField("Editor / development simulation", EditorStyles.miniBoldLabel);
                Field("platform.mockAdDelaySeconds");
                Field("platform.mockRewardedResult");
            }
            if (Section(ref iapOpen, "In-app purchases", Purchases)) Field("platform.releaseIapPolicy");
            if (preview == null) serializedObject.ApplyModifiedProperties();
            if (Project == Workspace.Main && File.Exists("game-platforms.json")) DrawTargets();
        }

        private bool Section(ref bool open, string name, bool? enabled)
        {
            var suffix = !enabled.HasValue ? "" : HasRegistrations
                ? (enabled.Value ? " · registered" : " · not registered")
                : (enabled.Value ? " · selected" : " · not selected");
            open = EditorGUILayout.Foldout(open, name + suffix, true);
            if (open && enabled == false && Project == Workspace.Main)
                EditorGUILayout.HelpBox("Check the Boot installer or add the module with HCGF → Manage Modules.", MessageType.Info);
            return showAll || (open && enabled != false);
        }

        private void Field(string path)
        {
            var field = Fields.FindProperty(path);
            if (Project == Workspace.Host || Project == Workspace.Target) DrawReadOnly(field);
            else EditorGUILayout.PropertyField(field, true);
        }

        // Keep foldouts usable without exposing array edits, reordering or value changes.
        private static void DrawReadOnly(SerializedProperty field)
        {
            if (field.propertyType != SerializedPropertyType.Generic)
            {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(field, true);
                return;
            }
            field.isExpanded = EditorGUILayout.Foldout(field.isExpanded, field.displayName, true);
            if (!field.isExpanded) return;
            using var child = field.Copy();
            using var end = child.GetEndProperty();
            using var indent = new EditorGUI.IndentLevelScope();
            if (!child.NextVisible(true)) return;
            do
            {
                if (SerializedProperty.EqualContents(child, end) || child.depth <= field.depth) break;
                DrawReadOnly(child);
            } while (child.NextVisible(false));
        }

        private void DrawTargets()
        {
            var path = AssetDatabase.GetAssetPath(target);
            if (path == "Assets/Settings/FrameworkSettings_App.asset") { DrawTarget("Android"); DrawTarget("iOS"); }
            if (path == "Assets/Settings/FrameworkSettings_MiniGame.asset") { DrawTarget("WeChat"); DrawTarget("Douyin"); }
        }

        private static void DrawTarget(string name)
        {
            const string folder = "Assets/Settings/Platforms";
            var path = folder + "/" + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<PlatformSettingsOverride>(path);
            if (!GUILayout.Button((asset == null ? "Create " : "Select ") + name + " overrides")) return;
            if (asset == null)
            {
                if (File.Exists(path) || File.Exists(path + ".meta"))
                {
                    Debug.LogError("Review conflicting asset or metadata at " + path);
                    return;
                }
                if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Settings", "Platforms");
                asset = CreateInstance<PlatformSettingsOverride>();
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssets();
            }
            Selection.activeObject = asset;
        }
    }

    [CustomEditor(typeof(PlatformSettingsOverride))]
    internal sealed class PlatformOverrideInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            bool copy = File.Exists(".hcgf-profile.json");
            EditorGUILayout.HelpBox(copy ? "Edit overrides in the main project." :
                "Unchecked groups inherit the preset. Checked groups replace it, including empty values. Save and sync to apply.", MessageType.Info);
            using (new EditorGUI.DisabledScope(copy))
            {
                serializedObject.Update();
                EditorGUILayout.PropertyField(serializedObject.FindProperty("targetFrameRate"));
                Group("overrideApi", "baseUrl");
                Group("overrideCdn", "hostServer", "fallbackHostServer");
                Group("overrideRewarded", "rewardedAdUnitId", "rewardedPlacements");
                Group("overrideInterstitial", "interstitialAdUnitId", "interstitialPlacements");
                serializedObject.ApplyModifiedProperties();
            }
        }

        private void Group(string toggle, params string[] fields)
        {
            var enabled = serializedObject.FindProperty(toggle);
            EditorGUILayout.PropertyField(enabled);
            if (enabled.boolValue)
                foreach (var field in fields) EditorGUILayout.PropertyField(serializedObject.FindProperty(field), true);
        }
    }
}
