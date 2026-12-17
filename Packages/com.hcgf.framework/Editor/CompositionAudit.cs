using System;
using System.Collections.Generic;
using HCGF.Bootstrap;
using HCGF.Assets;
using HCGF.Session;
using HCGF.Core;
using HCGF.Platform;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using VContainer;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Tests")]

namespace HCGF.Editor
{
    /// <summary>Read the selected registration from the actual boot scope; merely having a production type in an assembly proves nothing.</summary>
    internal static class CompositionAudit
    {
        internal static List<object> SelectedSettings(IReadOnlyList<Registration> registrations, List<string> errors)
        {
            var result = new List<object>();
            foreach (var type in new[] { typeof(HCGF.Save.SaveSettings), typeof(PlatformSettings), typeof(AssetSettings), typeof(SessionSettings) })
            {
                Registration selected = null;
                foreach (var registration in registrations)
                {
                    if (registration.Key != null) continue;
                    if (registration.InterfaceTypes == null || registration.InterfaceTypes.Count == 0)
                    { if (registration.ImplementationType == type) selected = registration; }
                    else foreach (var contract in registration.InterfaceTypes)
                        if (contract == type) selected = registration;
                }
                if (selected == null) continue;
                // Only inspect the effective instance. Never execute arbitrary factories in a build audit.
                if (selected.Provider.GetType().FullName != "VContainer.Internal.ExistingInstanceProvider")
                {
                    // Custom backends and platform-dependent session factories cannot be run here.
                    if (type == typeof(SessionSettings) || type == typeof(AssetSettings)) continue;
                    errors.Add("[Composition] Register " + type.Name + " with RegisterInstance so release configuration can be inspected.");
                }
                else result.Add(selected.Provider.SpawnInstance(null));
            }
            return result;
        }
        internal static Dictionary<Type, Type> SelectedProviders(IReadOnlyList<Registration> registrations)
        {
            var selected = new Dictionary<Type, Type>();
            foreach (var registration in registrations)
            {
                if (registration.Key != null) continue;
                if (registration.InterfaceTypes == null || registration.InterfaceTypes.Count == 0)
                    selected[registration.ImplementationType] = registration.ImplementationType;
                else foreach (var contract in registration.InterfaceTypes) selected[contract] = registration.ImplementationType;
            }
            return selected;
        }
        internal static Dictionary<Type, Type> InspectBoot(List<string> errors, out List<object> settings,
            Action<FrameworkLifetimeScope> inspectPreset = null)
        {
            var selected = new Dictionary<Type, Type>(); var count = 0; settings = new List<object>();
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (!scene.enabled) continue;
                var active = SceneManager.GetActiveScene();
                var preview = SceneManager.GetSceneByPath(scene.path);
                var openedHere = !preview.IsValid() || !preview.isLoaded;
                if (openedHere) preview = EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Additive);
                try
                {
                    foreach (var root in preview.GetRootGameObjects())
                    foreach (var scope in root.GetComponentsInChildren<MinimalFrameworkLifetimeScope>(true))
                    {
                        count++;
                        var preset = scope as FrameworkLifetimeScope;
                        try
                        {
                            if (preset != null) inspectPreset?.Invoke(preset);
                            var registrations = scope.InspectBuildRegistrations();
                            foreach (var pair in SelectedProviders(registrations)) selected[pair.Key] = pair.Value;
                            var instances = SelectedSettings(registrations, errors);
                            settings.AddRange(instances);
                            if (selected.ContainsKey(typeof(HCGF.Core.Identity.IPlayerSession)))
                            {
                                var session = instances.Find(value => value is SessionSettings) as SessionSettings;
                                if (session != null || preset != null)
                                    SettingsChecks.Identity(session?.GameId ?? preset.InspectedGameId, errors);
                            }
                        }
                        finally { preset?.ReleaseInspectionSettings(); }
                    }
                }
                catch (Exception e) { errors.Add("[Composition] Boot registration validation failed: " + e.Message); }
                finally
                {
                    if (openedHere) EditorSceneManager.CloseScene(preview, true);
                    if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
                }
            }
            if (count != 1) errors.Add("[Composition] Exactly one framework boot scope is required; found " + count + ".");
            return selected;
        }
        internal static bool Production(Dictionary<Type, Type> selected, Type contract)
        {
            if (!selected.TryGetValue(contract, out var type) || type.IsInterface || type.IsAbstract) return false;
            var metadata = Attribute.GetCustomAttribute(type, typeof(HCGF.Core.Modules.ProductionAdapterAttribute)) as HCGF.Core.Modules.ProductionAdapterAttribute;
            if (metadata == null) return false;
#if HCGF_WECHAT_MINIGAME
            const string platform = "WeChatMiniGame";
#elif HCGF_DOUYIN_MINIGAME
            const string platform = "DouyinMiniGame";
#else
            var platform = EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS ? "iOS" :
                EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ? "Android" : "WebGL";
#endif
            foreach (var supported in metadata.Platforms) if (supported == platform) return true;
            return false;
        }
    }
}
