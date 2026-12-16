using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Game.Editor
{
    public static class ConfigManifestRefreshTool
    {
        private const string ManifestPath = "Assets/Game/Data/ConfigManifest.asset";
        private const string ExportMenu = "HCGF/Config/Export Configs";
        private const string ValidateMenu = "HCGF/Config/Validate Configs";
        private const string SourceMenu = "HCGF/Config/Open Config Source";
        private const string Pending = "HCGF.Config.PendingValidation";
        private const string Script = "Sources/ConfigSource/export_configs.py";
        private static bool busy;
        private static string Root => Path.GetDirectoryName(Application.dataPath);

        [Serializable] private sealed class Binding { public string field = "", path = ""; }
        [Serializable] private sealed class Report { public Binding[] bindings = null; }

        [MenuItem(ExportMenu, false, 20)]
        private static void Export() => Run(ExportMenu);

        [MenuItem(ValidateMenu, false, 21)]
        private static void Validate() => Run(ValidateMenu);

        [MenuItem(SourceMenu, false, 22)]
        private static void OpenSource() => Run(SourceMenu);

        [MenuItem(ExportMenu, true), MenuItem(SourceMenu, true)]
        private static bool CanAuthor() => Available() && !File.Exists(Path.Combine(Root, ".hcgf-profile.json"));

        [MenuItem(ValidateMenu, true)]
        private static bool Available() => File.Exists(Path.Combine(Root, "game-profile.json")) &&
            !busy && SessionState.GetString(Pending, "").Length == 0 &&
            !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
            !EditorApplication.isPlayingOrWillChangePlaymode && File.Exists(Path.Combine(Root, Script));

        private static async void Run(string command)
        {
            if (!(command == ValidateMenu ? Available() : CanAuthor())) return;
            busy = true;
            bool export = command == ExportMenu;
            EditorApplication.LockReloadAssemblies();
            if (export) AssetDatabase.DisallowAutoRefresh();
            try
            {
                if (command == SourceMenu)
                {
                    string source = await InvokePython("--source-dir");
                    if (source != "JSON" && source != "Luban/Excels")
                        throw new InvalidDataException("Unknown configuration source.");
                    var folder = Path.Combine(Root, "Sources/ConfigSource", source);
                    if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
                    if (Application.isBatchMode) Debug.Log("[HCGF/Config] Source " + folder);
                    else Application.OpenURL(new Uri(folder + Path.DirectorySeparatorChar).AbsoluteUri);
                    return;
                }
                if (export) await InvokePython("");
                string report = await InvokePython("--check --bindings");
                // A schema change recompiles Game.Core. Validate the newly loaded type after refresh.
                SessionState.SetString(Pending, report);
            }
            catch (Exception error)
            {
                Debug.LogError($"[{command}] {error.Message}");
            }
            finally
            {
                if (export) AssetDatabase.AllowAutoRefresh();
                EditorApplication.UnlockReloadAssemblies();
                busy = false;
                if (command != SourceMenu && SessionState.GetString(Pending, "").Length != 0)
                {
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    ScheduleValidation();
                }
            }
        }

        private static async UniTask<string> InvokePython(string args)
        {
            var python = Environment.GetEnvironmentVariable("HCGF_PYTHON") ??
                (File.Exists("/opt/homebrew/bin/python3") ? "/opt/homebrew/bin/python3" : "python3");
            var start = new ProcessStartInfo(python, "-B " + Script + " " + args)
            {
                WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using var child = Process.Start(start);
            var errors = child.StandardError.ReadToEndAsync();
            var output = (await child.StandardOutput.ReadToEndAsync()).Trim();
            var diagnostic = (await errors).Trim();
            while (!child.HasExited) await UniTask.Yield();
            if (child.ExitCode != 0)
                throw new InvalidOperationException(diagnostic.Length == 0 ? output + " Run Export Configs." : diagnostic);
            return output;
        }

        [InitializeOnLoadMethod]
        private static void ScheduleValidation()
        {
            EditorApplication.delayCall -= ValidateAfterImport;
            if (SessionState.GetString(Pending, "").Length != 0)
                EditorApplication.delayCall += ValidateAfterImport;
        }

        private static void ValidateAfterImport()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                ScheduleValidation();
                return;
            }
            var json = SessionState.GetString(Pending, "");
            if (json.Length == 0) return;
            SessionState.EraseString(Pending);
            try
            {
                var report = JsonUtility.FromJson<Report>(json);
                if (report?.bindings == null) throw new InvalidDataException("Missing exporter binding report.");
                using var manifest = ImportManifest();
                foreach (var binding in report.bindings)
                    ValidateBinding(manifest, binding.field, binding.path);
                Debug.Log($"[HCGF/Config] Validated {report.bindings.Length} bindings in {ManifestPath}.");
            }
            catch (Exception error) { Debug.LogError("[HCGF/Config] " + error.Message); }
        }

        internal static void ValidateBinding(SerializedObject manifest, string name, string path)
        {
            using var field = manifest.FindProperty(name);
            if (field == null || field.propertyType != SerializedPropertyType.ObjectReference ||
                !(field.objectReferenceValue is TextAsset asset) || AssetDatabase.GetAssetPath(asset) != path)
                throw new InvalidDataException($"ConfigManifest.{name} must reference {path}.");
        }

        private static SerializedObject ImportManifest()
        {
            AssetDatabase.ImportAsset(ManifestPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var manifest = AssetDatabase.LoadAssetAtPath<ScriptableObject>(ManifestPath);
            if (manifest == null) throw new InvalidDataException("Missing ConfigManifest. Run Export Configs.");
            return new SerializedObject(manifest);
        }

        // Preserve explicit calls from existing editor scripts without registering another menu.
        public static void RefreshConfigManifest()
        {
            using var manifest = ImportManifest();
            using var field = manifest.GetIterator();
            for (bool more = field.NextVisible(true); more; more = field.NextVisible(false))
                if (field.name != "m_Script" && field.propertyType == SerializedPropertyType.ObjectReference &&
                    !(field.objectReferenceValue is TextAsset))
                    throw new InvalidDataException($"Missing ConfigManifest.{field.name}. Run Export Configs.");
        }
    }
}
