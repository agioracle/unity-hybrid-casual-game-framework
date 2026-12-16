using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests
{
    public sealed class CreationWindowTests
    {
        [Test]
        public void ManifestChecksSerializedNamesTypesAndAssetPaths()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Game/Data/ConfigManifest.asset");
            using var manifest = new SerializedObject(asset);
            var validate = typeof(ConfigManifestRefreshTool).GetMethod("ValidateBinding",
                BindingFlags.Static | BindingFlags.NonPublic);
            const string path = "Assets/Game/Data/Configs/Tables/settings.json";
            void Check(string name, string expected) => validate.Invoke(null, new object[] { manifest, name, expected });
            void Reject(string name, string expected) =>
                Assert.IsInstanceOf<InvalidDataException>(Assert.Throws<TargetInvocationException>(
                    () => Check(name, expected)).InnerException);
            Check("settingsJson", path);
            Reject("missing", path);
            Reject("m_Name", path);
            Reject("m_Script", path);
            Reject("locEnJson", path);
            using var field = manifest.FindProperty("settingsJson");
            field.objectReferenceValue = null;
            Reject("settingsJson", path);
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
                StringAssert.Contains("account", JsonUtility.ToJson(Field("resolved").GetValue(window)));
                choices.Clear();
                choices.Add("quests");
                yield return Run(false, false);
                Assert.AreEqual(2, Field("step").GetValue(window));
                var preview = JsonUtility.ToJson(Field("preview").GetValue(window));
                StringAssert.Contains("quests", preview);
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
