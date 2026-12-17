using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    public sealed class ManageModulesWindow : EditorWindow
    {
        [Serializable] private sealed class Module
        {
            public string id = "", title = "", group = "", description = "";
        }
        [Serializable] private sealed class Catalog { public Module[] modules = Array.Empty<Module>(); }
        [Serializable] private sealed class Profile
        {
            public string generatorVersion = "";
            public string[] resolvedModules = Array.Empty<string>();
        }
        [Serializable] private sealed class Request { public string[] modules; public string token; }
        [Serializable] private sealed class Report
        {
            public string token = "", backup = "";
            public string[] added = Array.Empty<string>(), created = Array.Empty<string>(),
                updated = Array.Empty<string>(), dependencies = Array.Empty<string>(), simulations = Array.Empty<string>();
        }

        private static readonly string Root = Path.GetDirectoryName(Application.dataPath);
        private static bool busy;
        private readonly List<string> additions = new List<string>();
        private Catalog catalog;
        private Profile profile;
        private Vector2 scroll;
        private bool showFramework;
        private Report preview;
        private string error;
        [SerializeField] private string message;

        [MenuItem("HCGF/Manage Modules", priority = 1)]
        private static void ShowWindow() => GetWindow<ManageModulesWindow>("Manage Modules");

        [MenuItem("HCGF/Manage Modules", true)]
        private static bool Available() => File.Exists(Path.Combine(Root, "game-profile.json"))
            && !File.Exists(Path.Combine(Root, ".hcgf-profile.json"));

        private void OnEnable()
        {
            minSize = new Vector2(440, 410);
            scroll = Vector2.zero;
            additions.Clear();
            preview = null;
            try
            {
                catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(Path.Combine(Root, "Tools/creation/game_modules.json")));
                profile = JsonUtility.FromJson<Profile>(File.ReadAllText(Path.Combine(Root, "game-profile.json")));
                error = null;
            }
            catch (Exception ex) { error = ex.Message; }
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox("Add modules to the main game. Installed modules are locked. Preview checks dependencies and file conflicts.", MessageType.Info);
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (profile?.resolvedModules == null || catalog?.modules == null) return;
            using (new EditorGUI.DisabledScope(busy || !Available() || EditorApplication.isPlayingOrWillChangePlaymode
                                               || EditorApplication.isCompiling || EditorApplication.isUpdating))
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                if (preview == null)
                {
                    bool Included(Module item) => item.group == "Required" ||
                        (item.group == "Included" && profile.resolvedModules.Contains(item.id));
                    showFramework = EditorGUILayout.Foldout(showFramework, "Included framework", true);
                    if (showFramework)
                        EditorGUILayout.LabelField(string.Join(" · ", catalog.modules.Where(Included).Select(m => m.title)),
                            EditorStyles.wordWrappedLabel);
                    bool legacyConfig = profile.generatorVersion == "2.0" || profile.generatorVersion == "2.1";
                    foreach (var group in catalog.modules.Where(m => m.group != "Internal" && !Included(m)
                                                               && !(legacyConfig && m.id == "remote"))
                                 .GroupBy(m => m.group == "Included" ? "Available framework additions" : m.group))
                    {
                        EditorGUILayout.Space(5);
                        EditorGUILayout.LabelField(group.Key, EditorStyles.boldLabel);
                        foreach (var item in group)
                        {
                            bool installed = profile.resolvedModules.Contains(item.id);
                            bool selected = installed || additions.Contains(item.id);
                            using (new EditorGUI.DisabledScope(installed))
                            {
                                var label = new GUIContent(item.title + (installed ? " (installed)" : ""), item.description);
                                if (EditorGUILayout.ToggleLeft(label, selected) == selected) continue;
                                if (selected) additions.Remove(item.id);
                                else additions.Add(item.id);
                                message = error = null;
                            }
                        }
                    }
                }
                else
                {
                    EditorGUILayout.Space(10);
                    EditorGUILayout.LabelField("Your selection", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(ModuleTitles(additions), EditorStyles.wordWrappedLabel);
                    if (preview.dependencies.Length > 0)
                    {
                        EditorGUILayout.Space(6);
                        EditorGUILayout.LabelField("Automatic dependencies", EditorStyles.boldLabel);
                        EditorGUILayout.LabelField(string.Join("\n", preview.dependencies), EditorStyles.wordWrappedLabel);
                    }
                    foreach (var warning in preview.simulations) EditorGUILayout.HelpBox(warning, MessageType.Warning);
                    ShowPaths("Update", preview.updated);
                    ShowPaths("Create", preview.created);
                }
                EditorGUILayout.EndScrollView();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (preview == null)
                    {
                        using (new EditorGUI.DisabledScope(additions.Count == 0))
                            if (GUILayout.Button("Preview Changes", GUILayout.Height(30))) Run(false);
                    }
                    else if (GUILayout.Button("Back", GUILayout.Height(30)))
                    {
                        preview = null;
                        scroll = Vector2.zero;
                    }
                    else if (GUILayout.Button("Apply", GUILayout.Height(30))) Run(true);
                }
            }
        }

        private string ModuleTitles(IEnumerable<string> ids) =>
            string.Join(", ", catalog.modules.Where(item => ids.Contains(item.id)).Select(item => item.title));

        private static void ShowPaths(string title, string[] paths)
        {
            EditorGUILayout.LabelField($"{title} ({paths.Length})", EditorStyles.boldLabel);
            foreach (var path in paths) EditorGUILayout.LabelField(path, EditorStyles.wordWrappedMiniLabel);
        }

        private async void Run(bool apply)
        {
            if (busy || !Available()) return;
            busy = true;
            error = message = null;
            EditorApplication.LockReloadAssemblies();
            if (apply) AssetDatabase.DisallowAutoRefresh();
            try
            {
                var python = Environment.GetEnvironmentVariable("HCGF_PYTHON") ??
                    (File.Exists("/opt/homebrew/bin/python3") ? "/opt/homebrew/bin/python3" : "python3");
                var start = new ProcessStartInfo(python, "Tools/manage_modules.py --editor")
                {
                    WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                start.EnvironmentVariables["HCGF_REQUEST"] = JsonUtility.ToJson(new Request
                    { modules = additions.ToArray(), token = apply ? preview.token : "" });
                using var child = Process.Start(start);
                var errors = child.StandardError.ReadToEndAsync();
                var output = await child.StandardOutput.ReadToEndAsync();
                var diagnostic = await errors;
                while (!child.HasExited) await UniTask.Yield();
                if (child.ExitCode != 0) throw new InvalidOperationException(diagnostic.Trim());
                var result = JsonUtility.FromJson<Report>(output);
                if (!this) return;
                if (apply)
                {
                    OnEnable();
                    message = "Added " + ModuleTitles(result.added) +
                        ". Verify Boot, then sync target platforms. Backup: " + result.backup;
                }
                else
                {
                    preview = result;
                    scroll = Vector2.zero;
                }
            }
            catch (Exception ex) { preview = null; error = ex.Message; }
            finally
            {
                busy = false;
                if (apply) AssetDatabase.AllowAutoRefresh();
                EditorApplication.UnlockReloadAssemblies();
                if (apply) AssetDatabase.Refresh();
                if (this) Repaint();
            }
        }
    }
}
