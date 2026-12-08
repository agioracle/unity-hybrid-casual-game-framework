using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using YooAsset;
using YooAsset.Editor;

namespace HCGF.Tests
{
    // Real YooAsset 2.3.x scene handles, not a mocked SceneManager. No Build Settings change.
    public sealed class YooSceneLifecycleTests
    {
        private const string ScenePath = "Packages/com.hcgf.framework/Tests/Fixtures/SceneLifecycle.unity";

        [UnityTest]
        public IEnumerator ActualScene_CanceledLoadUnloads_ThenCanReloadAndShutdown()
            => ExerciseSceneAsync().ToCoroutine();

        private static async UniTask ExerciseSceneAsync()
        {
            var packageName = "HcgfSceneTest" + Guid.NewGuid().ToString("N");
            var collector = new AssetBundleCollectorPackage { PackageName = packageName };
            var group = new AssetBundleCollectorGroup { GroupName = "Lifecycle" };
            group.Collectors.Add(new AssetBundleCollector
            {
                CollectPath = ScenePath,
                CollectorGUID = AssetDatabase.AssetPathToGUID(ScenePath),
                PackRuleName = nameof(PackSeparately),
                FilterRuleName = nameof(CollectScene)
            });
            collector.Groups.Add(group);
            var settings = AssetBundleCollectorSettingData.Setting;
            settings.Packages.Add(collector); // In-memory only; never save over the project's collector config.
            var assets = new YooAssetService(new AssetSettings { packageName = packageName }, new DefaultYooInitParametersFactory());
            var scenes = new YooSceneService(assets);
            try
            {
                await assets.InitializeAsync(null, CancellationToken.None);
                using var canceled = new CancellationTokenSource();
                var loading = scenes.LoadSceneAsync(ScenePath, LoadSceneMode.Additive, cancellationToken: canceled.Token);
                canceled.Cancel();
                var wasCanceled = false;
                try { await loading; } catch (OperationCanceledException) { wasCanceled = true; }
                Assert.IsTrue(wasCanceled);
                Assert.IsFalse(SceneManager.GetSceneByPath(ScenePath).isLoaded, "Canceled additive scene must be unloaded before completion.");

                await scenes.LoadSceneAsync(ScenePath, LoadSceneMode.Additive);
                Assert.IsTrue(SceneManager.GetSceneByPath(ScenePath).isLoaded);
                await scenes.UnloadSceneAsync(ScenePath);
                using var singleCancelled = new CancellationTokenSource();
                var single = scenes.LoadSceneAsync(ScenePath, LoadSceneMode.Single, cancellationToken: singleCancelled.Token);
                singleCancelled.Cancel();
                await single; // The engine has already accepted the topology change; report actual completion.
                Assert.IsTrue(SceneManager.GetSceneByPath(ScenePath).isLoaded);
                // Unity cannot unload its last scene. Keep a temporary empty scene during final owner cleanup.
                var lifeboat = SceneManager.CreateScene("HcgfSceneCleanup" + Guid.NewGuid().ToString("N"));
                await scenes.ShutdownAsync();
                Assert.IsTrue(lifeboat.isLoaded);
                Assert.IsFalse(SceneManager.GetSceneByPath(ScenePath).isLoaded);
                Assert.Throws<ObjectDisposedException>(() => scenes.LoadSceneAsync(ScenePath));
            }
            finally
            {
                try { await scenes.ShutdownAsync(); }
                finally
                {
                    assets.Dispose();
                    settings.Packages.Remove(collector);
                    var package = YooAssets.TryGetPackage(packageName);
                    if (package != null)
                    {
                        var destroy = package.DestroyAsync();
                        while (!destroy.IsDone) await UniTask.Yield();
                        YooAssets.RemovePackage(package);
                    }
                }
            }
        }
    }
}
