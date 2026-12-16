#if UNITY_IOS && UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEngine;

namespace HCGF.Editor
{
    internal static class IosPackageBuildProcessor
    {
        [System.Serializable]
        private sealed class PackageManifest { public string name = ""; }

        // Unity 2022 treats the embedded UPM directory's .framework suffix as a native plugin.
        // Only unlink the exported managed package. Never remove a real framework or user files.
        [PostProcessBuild(100)]
        public static void OnExport(BuildTarget target, string outputPath)
        {
            if (target != BuildTarget.iOS) return;
            const string relative = "Frameworks/com.hcgf.framework";
            var folder = Path.Combine(outputPath, relative);
            var manifest = Path.Combine(folder, "package.json");
            if (!File.Exists(manifest) || File.Exists(Path.Combine(folder, "com.hcgf")) ||
                File.Exists(Path.Combine(folder, "Info.plist")) ||
                JsonUtility.FromJson<PackageManifest>(File.ReadAllText(manifest))?.name != "com.hcgf.framework")
                return;

            var path = PBXProject.GetPBXProjectPath(outputPath);
            var project = new PBXProject();
            project.ReadFromFile(path);
            var guid = project.FindFileGuidByProjectPath(relative);
            if (string.IsNullOrEmpty(guid)) return;
            project.RemoveFileFromBuild(project.GetUnityFrameworkTargetGuid(), guid);
            project.RemoveFile(guid);
            project.WriteToFile(path);
        }
    }
}
#endif
