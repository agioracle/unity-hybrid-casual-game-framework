using System.Collections.Generic;
using System.Linq;
using Game.Bootstrap;
using HCGF.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Tests
{
    public sealed class ShowcasePrefabTests
    {
        [Test]
        public void BootReferencesCompletePrefabSet()
        {
            const string path = "Assets/Game/Scenes/Boot.unity";
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
            var openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var scope = scene.GetRootGameObjects().Select(go => go.GetComponent<GameLifetimeScope>()).Single(s => s);
                var bindings = new SerializedObject(scope).FindProperty("starterPrefabs");
                var addresses = new HashSet<string>();
                for (var i = 0; i < bindings.arraySize; i++)
                {
                    var entry = bindings.GetArrayElementAtIndex(i);
                    var key = entry.FindPropertyRelative("address").stringValue;
                    var prefab = entry.FindPropertyRelative("prefab").objectReferenceValue as GameObject;
                    Assert.IsTrue(addresses.Add(key), key);
                    Assert.IsTrue(prefab && PrefabUtility.IsPartOfPrefabAsset(prefab), key);
                    foreach (var child in prefab.GetComponentsInChildren<Transform>(true))
                        Assert.Zero(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject), key);
                    if (!key.StartsWith("UI/")) continue;
                    Assert.AreEqual("UI/" + prefab.GetComponent<ViewBase>().GetType().Name, key);
                    Assert.IsNotNull(prefab.GetComponent<CanvasGroup>(), key);
                    Assert.IsNotNull(prefab.GetComponent<GraphicRaycaster>(), key);
                    Assert.IsNotNull(prefab.GetComponentInChildren<SafeAreaFitter>(true), key);
                }
                CollectionAssert.IsSubsetOf(new[] { "UI/HomeView", "UI/GameplayHudView", "UI/GameplayPausePopupView",
                    "UI/ResultPopupView", "UI/ShopPopupView", "UI/SettingsPopupView", "UI/CheckInPopupView",
                    "UI/QuestPopupView", "VFX/FloatingDamage" }, addresses);
            }
            finally { if (openedHere) EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
