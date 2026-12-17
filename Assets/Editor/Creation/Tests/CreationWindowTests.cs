using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests
{
    public sealed class CreationWindowTests
    {
        [Test]
        public void HostHasOnlyCameraAndNoConfigAuthoring()
        {
            const string path = "Assets/Game/Scenes/Boot.unity";
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                Assert.AreEqual(1, roots.Length);
                Assert.IsNotNull(roots[0].GetComponent<Camera>());
                Assert.AreEqual(0, roots[0].transform.childCount);
                Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(roots[0]));
                Assert.IsFalse(Directory.Exists("Assets/Game/Data"));
                var available = typeof(ConfigManifestRefreshTool).GetMethod("Available",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.IsFalse((bool)available.Invoke(null, null));
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }

        [UnityTest]
        public IEnumerator ResolvesAndPreviewsCurrentProjectWithoutWriting()
        {
            var window = ScriptableObject.CreateInstance<CreateGameWindow>();
            var root = Path.GetDirectoryName(Application.dataPath);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var type = typeof(CreateGameWindow);
            FieldInfo Field(string name) => type.GetField(name, flags);
            IEnumerator Run(bool create, bool resolve)
            {
                type.GetMethod("Run", flags).Invoke(window, new object[] { create, resolve });
                var deadline = Time.realtimeSinceStartup + 60f;
                while ((bool)Field("running").GetValue(window) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.IsFalse((bool)Field("running").GetValue(window));
                Assert.IsNull(Field("error").GetValue(window));
            }

            try
            {
                if (File.Exists(Path.Combine(root, "game-profile.json")) || File.Exists(Path.Combine(root, ".hcgf-profile.json")))
                {
                    Assert.AreEqual(root, Field("created").GetValue(window));
                    yield break;
                }
                Assert.AreEqual(new DirectoryInfo(root).Name, Field("gameName").GetValue(window));
                Assert.IsNull(Field("parent"));
                Assert.IsNull(Field("platform"));
                Field("gameId").SetValue(window, "com.hcgf.wizard");
                var choices = (List<string>)Field("selected").GetValue(window);
                choices.Add("iap");
                yield return Run(false, true);
                string[] Dependencies(string field)
                {
                    var plan = Field(field).GetValue(window);
                    return (string[])plan.GetType().GetField("dependencies").GetValue(plan);
                }
                CollectionAssert.AreEquivalent(new[]
                {
                    "Account\n    Required by In-app purchases"
                }, Dependencies("resolved"));
                StringAssert.DoesNotContain("\"remote\"", JsonUtility.ToJson(Field("resolved").GetValue(window)));
                choices.Clear();
                var local = Field("localData");
                local.SetValue(window, Enum.Parse(local.FieldType, "LocalizationOnly"));
                choices.Add("remote");
                choices.Add("quests");
                yield return Run(false, false);
                Assert.AreEqual(2, Field("step").GetValue(window));
                var preview = JsonUtility.ToJson(Field("preview").GetValue(window));
                CollectionAssert.IsEmpty(Dependencies("preview"));
                StringAssert.Contains("\"remote\"", preview);
                StringAssert.Contains("quests", preview);
                StringAssert.Contains("\"localization\"", preview);
                StringAssert.DoesNotContain("\"tables\"", preview);
                StringAssert.DoesNotContain("account", preview);
                Assert.IsFalse(File.Exists(Path.Combine(root, "game-profile.json")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }
    }
}
