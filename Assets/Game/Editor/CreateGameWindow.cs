using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    public sealed class CreateGameWindow : EditorWindow
    {
        private enum GameType { Merge, Runner, Idle, Counter, Blank, Levels }
        private enum Target { Android, iOS, WeChat, Douyin }
        private Target _platform;
        private enum Revenue { None, Ads, Purchases, Hybrid }
        private GameType _game;
        private Revenue _revenue;
        private string _id = "com.example.orchard";
        private string _parent;
        private bool _economy, _checkIn, _quests, _cloud, _wheel;
        private string _message;
        private MessageType _kind;
        private Process _process;
        private string _output;
        private Vector2 _scroll;

        [MenuItem("HCGF/Create Game", priority = 1)]
        private static void ShowWindow() => GetWindow<CreateGameWindow>("Create Game");

        private void OnEnable()
        {
            minSize = new Vector2(410, 440);
            _parent ??= Directory.GetParent(Application.dataPath)?.Parent?.FullName;
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.LabelField("Create a separate Unity project", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("The source project stays open. Choose a new folder and a permanent save ID. Python 3.9+ is required.", MessageType.Info);
            using (new EditorGUI.DisabledScope(_process != null))
            {
                _game = (GameType)EditorGUILayout.EnumPopup("Starting game", _game);
                _platform = (Target)EditorGUILayout.EnumPopup("Build profile", _platform);
                _id = EditorGUILayout.TextField("Game ID", _id);
                using (new EditorGUILayout.HorizontalScope())
                {
                    _parent = EditorGUILayout.TextField("Parent folder", _parent);
                    if (GUILayout.Button("Browse", GUILayout.Width(72)))
                    {
                        var chosen = EditorUtility.OpenFolderPanel("Parent folder", _parent, "");
                        if (chosen.Length != 0) _parent = chosen;
                    }
                }

                EditorGUILayout.Space();
                _revenue = (Revenue)EditorGUILayout.EnumPopup("Monetization", _revenue);
                bool levels = _game == GameType.Levels;
                bool forcedAds = _game == GameType.Runner || _game == GameType.Idle || levels;
                var purchase = _revenue == Revenue.Purchases || _revenue == Revenue.Hybrid;
                var ads = _revenue == Revenue.Ads || _revenue == Revenue.Hybrid;
                if (forcedAds && !ads)
                    EditorGUILayout.HelpBox("This game includes rewarded ads. Choose Ads or Hybrid to create this game.", MessageType.Warning);
                using (new EditorGUI.DisabledScope(_game == GameType.Idle || levels))
                {
                    var value = EditorGUILayout.Toggle("Inventory", levels || _game == GameType.Idle || _economy);
                    if (!levels && _game != GameType.Idle) _economy = value;
                }
                using (new EditorGUI.DisabledScope(levels))
                {
                    var daily = EditorGUILayout.Toggle("Daily check-in", levels || _checkIn);
                    var tasks = EditorGUILayout.Toggle("Quests", levels || _quests);
                    if (!levels) { _checkIn = daily; _quests = tasks; }
                }
                if (levels)
                {
                    _wheel = EditorGUILayout.Toggle("Spin Wheel tutorial", _wheel);
                    if (_wheel)
                        EditorGUILayout.HelpBox("Adds a lobby button, scripts, registration and test. In the new Boot scene choose HCGF → Starter → Create Spin Wheel Prefab, then save.", MessageType.Info);
                }
                _cloud = EditorGUILayout.Toggle("Test account + cloud", _cloud);
                if (purchase || _cloud)
                    EditorGUILayout.HelpBox("Local simulation only. A development account imports this project's guest progress. Use the GM menu to test. Replace adapters before release.", MessageType.Warning);

                var modules = new List<string>();
                if (levels && _wheel) modules.Add("wheel");
                if (ads) modules.Add("ads");
                if (purchase) modules.Add("iap");
                if (purchase || _cloud) modules.Add("account");
                if (_cloud) modules.Add("cloud");
                if (levels || _economy || _game == GameType.Idle) modules.Add("economy");
                if (levels || _checkIn) modules.Add("checkin");
                if (levels || _quests) modules.Add("quests");

                var valid = _id.Length <= 96 && Regex.IsMatch(_id, @"\A[a-z][a-z0-9]*(?:[.-][a-z0-9]+)+\z");
                string dest = valid && Directory.Exists(_parent) ? Path.Combine(_parent, _id) : null;
                var exists = dest != null && (Directory.Exists(dest) || File.Exists(dest));
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Included in Boot", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Player, save, assets, UI" + (modules.Count == 0 ? "" : ", " + string.Join(", ", modules)), EditorStyles.wordWrappedLabel);
                EditorGUILayout.HelpBox(dest == null ? "Choose an existing parent and a lowercase ID such as com.example.game."
                    : exists ? "Already exists. Choose a new ID or parent folder." : dest,
                    dest == null || exists ? MessageType.Warning : MessageType.Info);
                using (new EditorGUI.DisabledScope(dest == null || exists || forcedAds && !ads || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(_process == null ? "Create Game" : "Creating…", GUILayout.Height(32)))
                        CreateProject(dest, modules);
            }
            if (!string.IsNullOrEmpty(_message)) EditorGUILayout.HelpBox(_message, _kind);
            EditorGUILayout.EndScrollView();
        }

        private void CreateProject(string destination, List<string> modules)
        {
            _message = null;
            var python = File.Exists("/opt/homebrew/bin/python3") ? "/opt/homebrew/bin/python3" : "python3";
            var start = new ProcessStartInfo(python)
            {
                WorkingDirectory = Path.GetDirectoryName(Application.dataPath),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                Arguments = "Tools/create_game.py " + _game.ToString().ToLowerInvariant() + " " + _id +
                    " --platform " + _platform + " --editor-output" + (modules.Count == 0 ? "" : " --module " + string.Join(" --module ", modules))
            };
            start.EnvironmentVariables["HCGF_NEW_GAME"] = destination;
            _output = destination;
            try
            {
                _process = Process.Start(start);
                EditorApplication.update += Poll;
            }
            catch (Exception error) { _kind = MessageType.Error; _message = "Cannot start Python 3. " + error.Message; }
        }

        private void Poll()
        {
            if (_process == null || !_process.HasExited) return;
            EditorApplication.update -= Poll;
            bool success = _process.ExitCode == 0 && File.Exists(Path.Combine(_output, "game-profile.json"));
            _kind = success ? MessageType.Info : MessageType.Error;
            _message = success ? $"Open {_output} in Unity Hub, then open Assets/Game/Scenes/Boot.unity and press Play."
                : _process.StandardError.ReadToEnd();
            _process.Dispose();
            _process = null;
            if (this) Repaint();
        }
    }
}
