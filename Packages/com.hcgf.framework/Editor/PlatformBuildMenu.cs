using System.Collections.Generic;
using System.IO;
using System.Linq;
using HCGF.Assets;
using HCGF.Bootstrap;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace HCGF.Editor
{
    /// <summary>
    /// One-click multi-platform target switcher, SDK define synchronizer, and preset generator under <c>HCGF/</c>.
    /// Automatically detects WeChat (<c>Wx.asmdef</c>) and Douyin (<c>TTSDK.asmdef</c>) installations across both
    /// UPM and <c>.unitypackage</c> workflows so <c>HCGF.Bootstrap</c> and platform adapters stay in sync.
    /// </summary>
    [InitializeOnLoad]
    public static class PlatformBuildMenu
    {
        private const string DefineWeChat = "HCGF_WECHAT_MINIGAME";
        private const string DefineDouyin = "HCGF_DOUYIN_MINIGAME";
        private const string DefineWeChatSdk = "HCGF_WECHAT_SDK_INSTALLED";
        private const string DefineDouyinSdk = "HCGF_DOUYIN_SDK_INSTALLED";

        static PlatformBuildMenu()
        {
            EditorApplication.delayCall += SyncInstalledSdkDefines;
        }

        [MenuItem("HCGF/Switch Profile/Native App (Android)", priority = 10)]
        public static void SwitchToAndroidApp()
        {
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            SetMiniGameDefines(NamedBuildTarget.Android, wechat: false, douyin: false, hasWeChatSdk: false, hasDouyinSdk: false);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Medium);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            Debug.Log("[HCGF] Switched profile -> Android Native App (IL2CPP + ARM64).");
        }

        [MenuItem("HCGF/Switch Profile/Native App (iOS)", priority = 11)]
        public static void SwitchToIosApp()
        {
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.iOS, BuildTarget.iOS);
            SetMiniGameDefines(NamedBuildTarget.iOS, wechat: false, douyin: false, hasWeChatSdk: false, hasDouyinSdk: false);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.iOS, ManagedStrippingLevel.Medium);
            Debug.Log("[HCGF] Switched profile -> iOS Native App.");
        }

        [MenuItem("HCGF/Switch Profile/WeChat Mini Game (WebGL)", priority = 20)]
        public static void SwitchToWeChatMiniGame()
        {
            DetectInstalledMiniGameSdks(out var hasWeChatSdk, out var hasDouyinSdk);
            WarnIfConflictingMiniGameSdk(targetIsWeChat: true, hasWeChatSdk, hasDouyinSdk);
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);
            ConfigureMiniGameWebGL();
            SetMiniGameDefines(NamedBuildTarget.WebGL, wechat: true, douyin: false, hasWeChatSdk, hasDouyinSdk);
            Debug.Log($"[HCGF] Switched profile -> WeChat Mini Game (SDK detected={hasWeChatSdk}).");
        }

        [MenuItem("HCGF/Switch Profile/Douyin Mini Game (WebGL)", priority = 21)]
        public static void SwitchToDouyinMiniGame()
        {
            DetectInstalledMiniGameSdks(out var hasWeChatSdk, out var hasDouyinSdk);
            WarnIfConflictingMiniGameSdk(targetIsWeChat: false, hasWeChatSdk, hasDouyinSdk);
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);
            ConfigureMiniGameWebGL();
            SetMiniGameDefines(NamedBuildTarget.WebGL, wechat: false, douyin: true, hasWeChatSdk, hasDouyinSdk);
            Debug.Log($"[HCGF] Switched profile -> Douyin Mini Game (SDK detected={hasDouyinSdk}).");
        }

        [MenuItem("HCGF/Create Preset FrameworkSettings Assets", priority = 50)]
        public static void CreatePresetSettings()
        {
            const string dir = "Assets/Settings";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets", "Settings");

            CreateIfMissing($"{dir}/FrameworkSettings_App.asset", s =>
            {
                s.platform.targetFrameRate = 60;
                s.assets.appPlayMode = AssetPlayMode.Host;
                s.assets.downloadAllOnBootForApp = true;
                s.assets.bootDownloadTags = new[] { "boot" };
            });

            CreateIfMissing($"{dir}/FrameworkSettings_MiniGame.asset", s =>
            {
                s.platform.targetFrameRate = 60;
                s.assets.webPlayMode = AssetPlayMode.Web;
                // Mini games must enter first screen in <3s: stream assets on demand instead of blocking boot.
                s.assets.downloadAllOnBootForApp = false;
                s.assets.bootDownloadTags = System.Array.Empty<string>();
                s.assets.maxConcurrentDownloads = 6;
            });

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[HCGF] Created FrameworkSettings presets under {dir}/.");
        }

        /// <summary>
        /// Synchronizes <c>HCGF_WECHAT_SDK_INSTALLED</c> and <c>HCGF_DOUYIN_SDK_INSTALLED</c> on WebGL whenever
        /// <c>Wx.asmdef</c> or <c>TTSDK.asmdef</c> is imported via <c>.unitypackage</c> or UPM.
        /// </summary>
        public static void SyncInstalledSdkDefines()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            DetectInstalledMiniGameSdks(out var hasWeChatSdk, out var hasDouyinSdk);

            if (hasWeChatSdk && hasDouyinSdk)
            {
                Debug.LogError("[HCGF] SDK Conflict Detected: Both WeChat (Wx.asmdef) and Douyin (TTSDK.asmdef) SDKs exist in this project. " +
                               "They conflict and MUST be imported into separate isolated Unity projects / git worktrees.");
            }

            PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.WebGL, out var current);
            var updated = new HashSet<string>(current);
            var changed = false;

            if (hasWeChatSdk) changed |= updated.Add(DefineWeChatSdk);
            else changed |= updated.Remove(DefineWeChatSdk);

            if (hasDouyinSdk) changed |= updated.Add(DefineDouyinSdk);
            else changed |= updated.Remove(DefineDouyinSdk);

            if (changed) PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.WebGL, updated.ToArray());
        }

        private static void DetectInstalledMiniGameSdks(out bool hasWeChatSdk, out bool hasDouyinSdk)
        {
            hasWeChatSdk = false;
            hasDouyinSdk = false;

            // 1. Check compiled assembly definitions (covers both Assets/ .unitypackage and Packages/ UPM installs,
            //    where WeChat uses WxWasmSDKRuntime.asmdef -> assembly name "Wx", and Douyin TTSDK 6.x uses
            //    com.bytedance.ttsdk.ref / TTLitJson / TTWebGL + precompiled ttsdk.dll).
            foreach (var asm in UnityEditor.Compilation.CompilationPipeline.GetAssemblies())
            {
                if (asm.name == "Wx" || asm.name == "WxEditor")
                    hasWeChatSdk = true;
                else if (asm.name == "com.bytedance.ttsdk.ref" || asm.name == "TTWebGL" || asm.name == "TTLitJson" || asm.name == "TTSDK" || asm.name == "StarkSDK")
                    hasDouyinSdk = true;
            }

            foreach (var precompiled in UnityEditor.Compilation.CompilationPipeline.GetPrecompiledAssemblyNames())
            {
                if (precompiled == "wx-runtime.dll")
                    hasWeChatSdk = true;
                else if (precompiled == "ttsdk.dll")
                    hasDouyinSdk = true;
            }
        }

        private static void WarnIfConflictingMiniGameSdk(bool targetIsWeChat, bool hasWeChatSdk, bool hasDouyinSdk)
        {
            if (hasWeChatSdk && hasDouyinSdk)
            {
                const string msg = "[HCGF] SDK Conflict Detected: Both WeChat and Douyin Mini-Game SDKs are present in this Unity project. " +
                                   "They conflict (WebGL templates, .jslib plugins, exporters) and MUST be installed in separate isolated projects/worktrees.";
                Debug.LogError(msg);
                EditorUtility.DisplayDialog("HCGF Mini-Game SDK Conflict", msg, "OK");
                return;
            }

            if (targetIsWeChat && hasDouyinSdk)
                Debug.LogWarning("[HCGF] Switching to WeChat profile, but Douyin SDK is installed in this project. Use an isolated WeChat project/worktree.");
            else if (!targetIsWeChat && hasWeChatSdk)
                Debug.LogWarning("[HCGF] Switching to Douyin profile, but WeChat SDK is installed in this project. Use an isolated Douyin project/worktree.");
            else if (targetIsWeChat && !hasWeChatSdk)
                Debug.LogWarning("[HCGF] Switched to WeChat profile (fallback services active until WeChat SDK Wx.asmdef is installed).");
            else if (!targetIsWeChat && !hasDouyinSdk)
                Debug.LogWarning("[HCGF] Switched to Douyin profile (fallback services active until Douyin SDK TTSDK.asmdef is installed).");
        }

        // Mini-game WebGL baseline: High stripping for <4 MB first package, ExplicitlyThrownExceptionsOnly so UniTask/try-catch
        // don't Emscripten-abort, and uncompressed output because WeChat/Douyin export tools apply their own compression.
        private static void ConfigureMiniGameWebGL()
        {
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.High);
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.memorySize = 256;
            PlayerSettings.WebGL.dataCaching = false;
            PlayerSettings.WebGL.threadsSupport = false;
        }

        private static void SetMiniGameDefines(NamedBuildTarget target, bool wechat, bool douyin, bool hasWeChatSdk, bool hasDouyinSdk)
        {
            PlayerSettings.GetScriptingDefineSymbols(target, out var defines);
            var set = new HashSet<string>(defines);
            set.Remove(DefineWeChat);
            set.Remove(DefineDouyin);
            set.Remove(DefineWeChatSdk);
            set.Remove(DefineDouyinSdk);
            if (wechat) set.Add(DefineWeChat);
            if (douyin) set.Add(DefineDouyin);
            if (hasWeChatSdk) set.Add(DefineWeChatSdk);
            if (hasDouyinSdk) set.Add(DefineDouyinSdk);
            PlayerSettings.SetScriptingDefineSymbols(target, set.ToArray());
        }

        private static void CreateIfMissing(string path, System.Action<FrameworkSettings> configure)
        {
            if (AssetDatabase.LoadAssetAtPath<FrameworkSettings>(path) != null) return;
            var asset = ScriptableObject.CreateInstance<FrameworkSettings>();
            configure(asset);
            AssetDatabase.CreateAsset(asset, path);
        }
    }
}
