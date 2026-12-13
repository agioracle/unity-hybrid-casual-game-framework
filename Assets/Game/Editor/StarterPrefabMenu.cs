using System;
using System.Collections.Generic;
using Game.Bootstrap;
using HCGF.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.Editor
{
    internal sealed class StartupDiagnostics : EditorWindow
    {
        [MenuItem("HCGF/Starter/Startup Diagnostics")]
        private static void Open() => GetWindow<StartupDiagnostics>("Startup Diagnostics").Show();

        private void OnGUI()
        {
            var error = SessionState.GetString("HCGF.StartupFailure", "");
            EditorGUILayout.HelpBox(error.Length == 0 ? "No recorded boot failure in this editor session." : error,
                error.Length == 0 ? MessageType.Info : MessageType.Error);
            EditorGUILayout.LabelField("Check the asset address in RegisterWindow. Stop Play Mode and open Boot before changing bindings.", EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("Open window registrations"))
            {
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Game/Bootstrap/GameUIInstaller.cs");
                AssetDatabase.OpenAsset(script ? script : AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Game/Bootstrap/GameLifetimeScope.cs"));
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("Select Boot scene"))
                    Selection.activeObject = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Game/Scenes/Boot.unity");
                if (GUILayout.Button("Bind selected prefab")) StarterPrefabMenu.Bind();
                if (GUILayout.Button("Check prefabs")) StarterPrefabMenu.Check();
            }
        }
    }

    public static class StarterPrefabMenu
    {
        [MenuItem("HCGF/Starter/Bind Selected Prefab")]
        internal static void Bind()
        {
            var scope = GetScope();
            if (scope == null) return;
            var prefab = Selection.activeObject as GameObject;
            if (!prefab || !PrefabUtility.IsPartOfPrefabAsset(prefab))
            {
                Debug.LogError("Select the root prefab asset in the Project window.");
                return;
            }
            var address = "UI/" + prefab.name;
            var errors = new List<string>();
            Validate(prefab, address, errors);
            if (errors.Count > 0) { Debug.LogError(string.Join("\n", errors), prefab); return; }

            var serialized = new SerializedObject(scope);
            var entries = serialized.FindProperty("starterPrefabs");
            for (var i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("address").stringValue != address) continue;
                if (entry.FindPropertyRelative("prefab").objectReferenceValue != prefab)
                    Debug.LogError($"{address} already has a binding. Inspect Starter Prefabs on the Boot scope.", scope);
                else Debug.Log($"{address} is already bound.", scope);
                return;
            }
            var index = entries.arraySize;
            entries.arraySize++;
            var row = entries.GetArrayElementAtIndex(index);
            row.FindPropertyRelative("address").stringValue = address;
            row.FindPropertyRelative("prefab").objectReferenceValue = prefab;
            serialized.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(scope.gameObject.scene);
            Debug.Log($"Bound {address}. Register the same window address and save Boot.", scope);
            Selection.activeObject = scope;
        }

        private static GameLifetimeScope GetScope()
        {
            var scene = SceneManager.GetActiveScene();
            if (!EditorApplication.isPlayingOrWillChangePlaymode && scene.path == "Assets/Game/Scenes/Boot.unity")
                foreach (var root in scene.GetRootGameObjects())
                    if (root.TryGetComponent<GameLifetimeScope>(out var scope)) return scope;
            Debug.LogError("Stop Play Mode and open Assets/Game/Scenes/Boot.unity with GameLifetimeScope.");
            return null;
        }

        [MenuItem("HCGF/Starter/Check Prefabs")]
        internal static void Check()
        {
            var scope = GetScope();
            if (!scope) return;
            var entries = new SerializedObject(scope).FindProperty("starterPrefabs");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var errors = new List<string>();
            for (var i = 0; i < entries.arraySize; i++)
            {
                var row = entries.GetArrayElementAtIndex(i);
                var address = row.FindPropertyRelative("address").stringValue;
                if (string.IsNullOrWhiteSpace(address) || address.Trim() != address || !seen.Add(address))
                    errors.Add($"Starter Prefabs [{i}] has an invalid or duplicate address '{address}'.");
                Validate(row.FindPropertyRelative("prefab").objectReferenceValue as GameObject, address, errors);
            }
            if (errors.Count > 0) Debug.LogError(string.Join("\n", errors), scope);
            else Debug.Log($"Checked {entries.arraySize} explicit starter prefab bindings.", scope);
        }

        public static void Validate(GameObject prefab, string address, List<string> errors)
        {
            if (!prefab || !PrefabUtility.IsPartOfPrefabAsset(prefab))
            { errors.Add($"{address} needs a prefab asset."); return; }
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0)
                    errors.Add($"{address}/{t.name} has a missing script. Reattach the matching component and rebind its fields.");
            if (!address.StartsWith("UI/", StringComparison.Ordinal)) return;
            var view = prefab.GetComponent<ViewBase>();
            if (!view || !prefab.GetComponent<Canvas>() || !prefab.GetComponent<CanvasGroup>() ||
                !prefab.GetComponent<GraphicRaycaster>() || !prefab.GetComponentInChildren<SafeAreaFitter>(true))
                errors.Add($"{address} needs a root ViewBase, Canvas, CanvasGroup, GraphicRaycaster and a SafeAreaFitter child.");
            if (!view) return;
            var field = new SerializedObject(view).GetIterator();
            while (field.NextVisible(true))
                if (field.propertyType == SerializedPropertyType.ObjectReference && field.objectReferenceValue == null)
                    Debug.LogWarning($"{address} has an unassigned field {field.propertyPath}. Check whether this field is required.", prefab);
        }
    }
}
