using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    public sealed class CreateGameWindow : EditorWindow
    {
        [Serializable] private class Catalog { public Module[] modules = Array.Empty<Module>(); }
        [Serializable] private class Module
        {
            public string id = "", group = "", title = "", description = "";
        }

        [Serializable] private class Request
        {
            public string name, id, config, token;
            public string[] modules, targets;
        }

        [Serializable] private class Preview
        {
            public string token = "", output = "";
            public string[] dependencies = null, resolvedModules = null, kits = null, simulations = null, folders = null;
        }

        private enum Source { JSON, Excel, None }
        private enum LocalData { TablesAndLocalization, TablesOnly, LocalizationOnly }
        [SerializeField] private LocalData localData;
        [SerializeField] private Source config;
        [SerializeField] private string gameName, gameId = "com.studio.mygame";
        [SerializeField] private List<string> selected = new List<string>();
        [SerializeField] private List<string> targets = new List<string>();
        private Catalog catalog;
        private Preview preview, resolved;
        private Vector2 scroll;
        private int step;
        private bool running, showFramework, showFiles;
        private string error, created;
        private static string Root => Path.GetDirectoryName(Application.dataPath);

        [MenuItem("HCGF/Create Game", priority = 1)]
        private static void ShowWindow() => GetWindow<CreateGameWindow>("Create Game");

        private void OnEnable()
        {
            minSize = new Vector2(470, 530);
            gameName ??= new DirectoryInfo(Root).Name;
            if (File.Exists(Path.Combine(Root, "game-profile.json")) || File.Exists(Path.Combine(Root, ".hcgf-profile.json")))
            {
                created = Root;
                return;
            }
            try
            {
                catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(Path.Combine(Root, "Tools/creation/game_modules.json")));
                if (catalog?.modules == null || catalog.modules.Length == 0)
                    throw new InvalidDataException("Missing module definitions.");
            }
            catch (Exception ex) { catalog = null; error = ex.Message; }
        }

        private void OnGUI()
        {
            if (created != null)
            {
                EditorGUILayout.HelpBox("This project is already initialized or is a platform copy. Initialization is disabled to protect your work.", MessageType.Info);
                EditorGUILayout.LabelField(created, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
                if (!File.Exists(Path.Combine(Root, ".hcgf-profile.json")) && GUILayout.Button("Sync to Target Platforms"))
                    PlatformSyncWindow.ShowWindow();
                if (GUILayout.Button("Show Boot scene"))
                    EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath("Assets/Game/Scenes/Boot.unity"));
                return;
            }
            if (catalog == null)
            {
                EditorGUILayout.HelpBox(error, MessageType.Error);
                return;
            }

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField(new[] { "1 / 3    Project", "2 / 3    Features", "3 / 3    Review" }[step], EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(running || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                if (step == 0) ProjectFields();
                else if (step == 1) ModuleFields();
                else Review();
                EditorGUILayout.EndScrollView();
                if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (step > 0 && GUILayout.Button("Back", GUILayout.Height(30))) Navigate(step - 1);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(gameId) ||
                                                      string.IsNullOrWhiteSpace(gameName)))
                    {
                        var label = running ? "Working…" : new[] { "Next", "Preview", "Initialize project" }[step];
                        if (GUILayout.Button(label, GUILayout.Width(150), GUILayout.Height(30)))
                        {
                            if (step == 0) { Navigate(1); Run(false, true); }
                            else Run(step == 2);
                        }
                    }
                }
            }
        }

        private void Navigate(int page)
        {
            step = page;
            scroll = Vector2.zero;
            error = null;
            preview = null;
            GUI.FocusControl(null);
        }

        private void ProjectFields()
        {
            EditorGUILayout.HelpBox("Initialize this project once. Use a permanent lowercase save ID. Choose any number of platform copies now or add them later.", MessageType.Info);
            gameName = EditorGUILayout.TextField("Game Name", gameName);
            gameId = EditorGUILayout.TextField("Game ID", gameId);
            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("Target Platforms", EditorStyles.boldLabel);
            foreach (var target in PlatformSyncWindow.Targets)
            {
                var before = targets.Contains(target);
                var after = EditorGUILayout.ToggleLeft(target, before);
                if (before == after) continue;
                if (after) targets.Add(target);
                else targets.Remove(target);
            }
            EditorGUILayout.HelpBox("Each selection creates a separate Unity project under TargetPlatforms as {GameName}_{PlatformName}. Leave all unchecked for the main project only.", MessageType.Info);
            if (targets.Contains("iOS")) EditorGUILayout.LabelField("iOS deployment target: 15.0 or later.");
            if (targets.Contains("Douyin")) EditorGUILayout.LabelField("Douyin SDK tools: Newtonsoft Json 3.2.1.");
        }

        private void ModuleFields()
        {
            var previous = config;
            config = (Source)EditorGUILayout.EnumPopup("Configuration", config);
            var previousData = localData;
            if (config != Source.None)
                localData = (LocalData)EditorGUILayout.EnumPopup("Local services", localData);
            if (config != previous || previousData != localData) Run(false, true);
            if (config == Source.Excel)
                EditorGUILayout.HelpBox("Excel / Luban requires openpyxl 3.1.5 and .NET 10. Set HCGF_DOTNET if needed.", MessageType.Info);
            showFramework = EditorGUILayout.Foldout(showFramework, "Included framework", true);
            if (showFramework)
                EditorGUILayout.LabelField(string.Join(" · ", catalog.modules
                    .Where(m => m.group == "Required" || m.group == "Included").Select(m => m.title)), EditorStyles.wordWrappedLabel);
            foreach (var group in catalog.modules.Where(m => m.group != "Internal" && m.group != "Required"
                                                            && m.group != "Included"
                                                            && m.group != "Local data").GroupBy(m => m.group))
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField(group.Key, EditorStyles.boldLabel);
                foreach (var item in group)
                {
                    bool automatic = !selected.Contains(item.id) &&
                        resolved?.resolvedModules?.Contains(item.id) == true;
                    using (new EditorGUI.DisabledScope(automatic))
                    {
                        bool before = automatic || selected.Contains(item.id);
                        bool after = EditorGUILayout.ToggleLeft(new GUIContent(item.title + (automatic ? "  (dependency)" : ""), item.description), before);
                        if (after != before)
                        {
                            if (after) selected.Add(item.id);
                            else selected.Remove(item.id);
                            Run(false, true);
                        }
                    }
                }
            }
            DrawDependencies(resolved);
            EditorGUILayout.HelpBox("Select capabilities you want to keep. Preview adds dependencies automatically and shows their reasons.", MessageType.Info);
        }

        private static void DrawDependencies(Preview plan)
        {
            if (plan?.dependencies?.Length > 0) DrawList("Automatic dependencies", plan.dependencies);
        }

        private static void DrawList(string title, string[] values)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(values.Length == 0 ? "—" : string.Join("\n", values), EditorStyles.wordWrappedLabel);
        }

        private void Review()
        {
            EditorGUILayout.LabelField(gameName + "  ·  " + gameId + "  ·  " + config, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(preview.output, EditorStyles.wordWrappedLabel);
            EditorGUILayout.HelpBox("This updates the current project. Unselected starter kits are removed from Assets. Original files are backed up under .hcgf. Unity will recompile.", MessageType.Warning);
            if (config != Source.None)
                EditorGUILayout.LabelField("Local services", ObjectNames.NicifyVariableName(localData.ToString()));
            DrawList("Platform copies", targets.Select(t => PlatformSyncWindow.ProjectPath(gameName.Trim(), t)).ToArray());
            DrawList("Your selection", catalog.modules.Where(m => selected.Contains(m.id)).Select(m => m.title).ToArray());
            DrawDependencies(preview);
            DrawList("Shared template folders", preview.kits);
            foreach (var message in preview.simulations) EditorGUILayout.HelpBox(message, MessageType.Warning);
            EditorGUILayout.HelpBox("The framework is included. Optional features bring their own dependencies. Use HCGF → Sync to Target Platforms to update all copies later.", MessageType.Info);
            showFiles = EditorGUILayout.Foldout(showFiles, "Project folders", true);
            if (showFiles) DrawList("Generated and copied", preview.folders);
        }

        private async void Run(bool create, bool resolveOnly = false)
        {
            if (running || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (create)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                for (var i = 0; i < EditorSceneManager.sceneCount; ++i)
                    if (EditorSceneManager.GetSceneAt(i).isDirty) { error = "Save modified scenes first."; return; }
                AssetDatabase.SaveAssets();
                AssetDatabase.DisallowAutoRefresh();
                EditorApplication.LockReloadAssemblies();
            }
            running = true;
            if (resolveOnly) resolved = null;
            error = null;
            try
            {
                var modules = new List<string>(selected);
                if (config != Source.None && localData != LocalData.TablesAndLocalization)
                    modules.Add(localData == LocalData.TablesOnly ? "tables" : "localization");
                var request = new Request
                {
                    name = gameName.Trim(), id = gameId, config = config.ToString().ToLowerInvariant(),
                    modules = modules.ToArray(), targets = targets.ToArray(), token = preview?.token
                };
                var python = Environment.GetEnvironmentVariable("HCGF_PYTHON") ??
                    (File.Exists("/opt/homebrew/bin/python3") ? "/opt/homebrew/bin/python3" : "python3");
                var start = new ProcessStartInfo(python, "Tools/create_game.py --editor" + (resolveOnly ? " --resolve" : create ? "" : " --preview"))
                {
                    WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardError = true, RedirectStandardOutput = true
                };
                start.EnvironmentVariables["HCGF_REQUEST"] = JsonUtility.ToJson(request);
                using var child = Process.Start(start);
                var errors = child.StandardError.ReadToEndAsync();
                var output = await child.StandardOutput.ReadToEndAsync();
                var diagnostic = await errors;
                while (!child.HasExited) await UniTask.Yield();
                if (!this && !create) return;
                if (child.ExitCode != 0) throw new InvalidOperationException(diagnostic.Trim());
                if (resolveOnly)
                {
                    resolved = JsonUtility.FromJson<Preview>(output);
                    return;
                }
                if (create)
                {
                    if (!File.Exists(Path.Combine(Root, "game-profile.json")))
                        throw new IOException("Creation did not produce a profile.");
                    created = Root;
                    PlayerSettings.productName = request.name;
                    AssetDatabase.SaveAssets();
                    if (request.targets.Length != 0)
                        await PlatformSyncWindow.Synchronize(Array.Empty<string>());
                }
                else
                {
                    var result = JsonUtility.FromJson<Preview>(output);
                    if (string.IsNullOrEmpty(result?.token)) throw new InvalidDataException("Invalid creation plan.");
                    Navigate(2);
                    preview = result;
                }
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                running = false;
                if (create)
                {
                    // The successfully initialized project no longer contains the host wizard.
                    try
                    {
                        if (File.Exists(Path.Combine(Root, "game-profile.json")))
                        {
                            if (!string.IsNullOrEmpty(error))
                                UnityEngine.Debug.LogError($"[Create Game] Main project initialized. {error} Check HCGF → Sync to Target Platforms.");
                            if (this && !Application.isBatchMode) Close();
                        }
                    }
                    finally
                    {
                        AssetDatabase.AllowAutoRefresh();
                        EditorApplication.UnlockReloadAssemblies();
                        AssetDatabase.Refresh();
                    }
                }
                if (this) Repaint();
            }
        }
    }
}
