using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using Cysharp.Threading.Tasks;
using HCGF.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Editor
{
    [InitializeOnLoad]
    public sealed class PlatformSyncWindow : EditorWindow
    {
        [Serializable] private sealed class Marker { public string target = ""; }
        [Serializable] private sealed class Profile { public string displayName = ""; }
        [Serializable] private sealed class Selection { public string[] targets = Array.Empty<string>(); }
        [Serializable] private sealed class Report { public Result[] results = Array.Empty<Result>(); }
        [Serializable] private sealed class Result
        {
            public string target = "", action = "", output = "", backup = "", error = "";
            public int verified = 0, updated = 0, removed = 0;
            public bool sdk = false;
        }

        internal static readonly string[] Targets = { "Android", "iOS", "WeChat", "Douyin" };
        private static readonly string Root = Path.GetDirectoryName(Application.dataPath);
        private static readonly string MarkerFile = Path.Combine(Root, ".hcgf-profile.json");
        private static bool busy;
        private readonly List<string> additions = new List<string>();
        private string gameName;
        private Selection selection = new Selection();
        private Report report = new Report();
        private string error;
        private Vector2 scroll;

        static PlatformSyncWindow()
        {
            if (File.Exists(MarkerFile) && !Application.isBatchMode)
                EditorApplication.delayCall += ApplyOnOpen;
        }

        [MenuItem("HCGF/Sync to Target Platforms", priority = 2)]
        public static void ShowWindow() => GetWindow<PlatformSyncWindow>("Sync to Target Platforms");

        [MenuItem("HCGF/Sync to Target Platforms", true)]
        private static bool CanSync() => !File.Exists(MarkerFile) && File.Exists(Path.Combine(Root, "game-profile.json"));

        internal static string ProjectPath(string name, string target) => $"TargetPlatforms/{name}_{target}";

        private static string ReadGameName()
        {
            var file = Path.Combine(Root, "game-profile.json");
            return File.Exists(file) ? JsonUtility.FromJson<Profile>(File.ReadAllText(file)).displayName : "";
        }

        public static void ApplyOnOpen()
        {
            if (!File.Exists(MarkerFile)) return;
            if (!Application.isBatchMode && (EditorApplication.isCompiling || EditorApplication.isUpdating))
            {
                EditorApplication.delayCall += ApplyOnOpen;
                return;
            }
            var target = JsonUtility.FromJson<Marker>(File.ReadAllText(MarkerFile)).target;
            if (!Targets.Contains(target) || new DirectoryInfo(Root).Name.Normalize() != Path.GetFileName(ProjectPath(ReadGameName(), target)).Normalize())
                throw new InvalidDataException("Platform marker does not match this workspace.");
            var key = "HCGF.ProfileApplied." + target;
            if (SessionState.GetBool(key, false)) return;
            SessionState.SetBool(key, true);
            Apply(target);
        }

        private static void Apply(string target)
        {
            var group = target == "Android" ? BuildTargetGroup.Android :
                target == "iOS" ? BuildTargetGroup.iOS : BuildTargetGroup.WebGL;
            var build = group == BuildTargetGroup.Android ? BuildTarget.Android :
                group == BuildTargetGroup.iOS ? BuildTarget.iOS : BuildTarget.WebGL;
            if (!BuildPipeline.IsBuildTargetSupported(group, build))
            {
                if (Application.isBatchMode) throw new InvalidOperationException("Missing Build Support: " + build);
                EditorUtility.DisplayDialog("Platform setup", "Install Unity " + build + " Build Support, then reopen this project.", "OK");
                return;
            }
            switch (target)
            {
                case "Android": PlatformBuildMenu.SwitchToAndroidApp(); break;
                case "iOS": PlatformBuildMenu.SwitchToIosApp(); break;
                case "WeChat": PlatformBuildMenu.SwitchToWeChatMiniGame(); break;
                case "Douyin": PlatformBuildMenu.SwitchToDouyinMiniGame(); break;
                default: throw new InvalidDataException("Unknown profile " + target);
            }
        }

        private void OnEnable()
        {
            minSize = new Vector2(490, 370);
            Reload();
        }

        private void Reload()
        {
            var path = Path.Combine(Root, "game-platforms.json");
            var last = Path.Combine(Root, ".hcgf/last-sync.json");
            gameName = ReadGameName();
            selection = File.Exists(path) ? JsonUtility.FromJson<Selection>(File.ReadAllText(path)) : new Selection();
            report = File.Exists(last) ? JsonUtility.FromJson<Report>(File.ReadAllText(last)) : new Report();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Platform projects", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Edit shared files in the main project. Sync All refreshes every platform, backs up replaced files and preserves platform-only files. Close target Editors first.", MessageType.Info);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new EditorGUI.DisabledScope(busy || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
            {
                foreach (string target in Targets)
                {
                    bool selected = selection.targets.Contains(target);
                    var result = report.results.FirstOrDefault(r => r.target == target);
                    var path = Path.Combine(Root, ProjectPath(gameName, target));
                    bool ready = File.Exists(Path.Combine(path, ".hcgf-profile.json"));
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(selected || ready))
                        {
                            bool before = selected || ready || additions.Contains(target);
                            bool after = EditorGUILayout.ToggleLeft(target, before);
                            if (before != after)
                            {
                                if (after) additions.Add(target);
                                else additions.Remove(target);
                            }
                        }
                        if (ready && GUILayout.Button("Reveal", GUILayout.Width(72))) EditorUtility.RevealInFinder(path);
                        if (ready && GUILayout.Button("Open", GUILayout.Width(65)) && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                            EditorApplication.OpenProject(path);
                    }
                    if (result != null && result.action == "Failed")
                        EditorGUILayout.HelpBox(result.error, MessageType.Error);
                    else if (result != null && ready)
                    {
                        EditorGUILayout.LabelField($"Last sync: {result.verified} verified · {result.updated} updated · {result.removed} removed", EditorStyles.miniLabel);
                        if (!string.IsNullOrEmpty(result.backup) && GUILayout.Button("Show backup", EditorStyles.linkLabel))
                            EditorUtility.RevealInFinder(result.backup);
                        if (!result.sdk && (target == "WeChat" || target == "Douyin"))
                            EditorGUILayout.HelpBox("Install the SDK in this platform project only.", MessageType.Warning);
                    }
                    EditorGUILayout.Space(5);
                }
                if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
                using (new EditorGUI.DisabledScope(selection.targets.Length == 0 && additions.Count == 0))
                    if (GUILayout.Button("Sync All", GUILayout.Height(32))) SyncAll();
            }
            EditorGUILayout.EndScrollView();
        }

        private async void SyncAll()
        {
            if (busy || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                if (EditorSceneManager.GetSceneAt(i).isDirty) { error = "Save modified scenes first."; return; }
            AssetDatabase.SaveAssets();
            EditorApplication.LockReloadAssemblies();
            try
            {
                error = null;
                await Synchronize(additions.ToArray());
                if (!this) return;
                additions.Clear();
                Reload();
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                EditorApplication.UnlockReloadAssemblies();
                if (this) Repaint();
            }
        }

        internal static async UniTask Synchronize(string[] add)
        {
            if (busy || !CanSync()) throw new InvalidOperationException("Sync requires an initialized main project.");
            busy = true;
            try
            {
                EditorUtility.DisplayProgressBar("Sync to Target Platforms", "Verifying shared project files…", .4f);
                var python = Environment.GetEnvironmentVariable("HCGF_PYTHON") ??
                    (File.Exists("/opt/homebrew/bin/python3") ? "/opt/homebrew/bin/python3" : "python3");
                var args = "Tools/sync_profiles.py" + string.Concat(Targets.Where(t => add.Contains(t)).Select(t => " --add " + t));
                var start = new ProcessStartInfo(python, args)
                {
                    WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using var child = Process.Start(start);
                var errors = child.StandardError.ReadToEndAsync();
                var output = await child.StandardOutput.ReadToEndAsync();
                var diagnostic = await errors;
                while (!child.HasExited) await UniTask.Yield();
                if (child.ExitCode != 0 && (child.ExitCode != 1 || !output.Contains("\"results\"")))
                    throw new InvalidOperationException(diagnostic.Trim());
                if (child.ExitCode == 1 && !Application.isBatchMode)
                    EditorUtility.DisplayDialog("Platform sync incomplete", "See HCGF → Sync to Target Platforms for individual errors. Retry Sync All after resolving them.", "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                busy = false;
            }
        }
    }
}
