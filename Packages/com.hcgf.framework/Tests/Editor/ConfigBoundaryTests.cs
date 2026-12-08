using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Config;
using HCGF.Core.FSM;
using HCGF.UI;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace HCGF.Tests
{
    public sealed partial class FrameworkEditModeTests
    {
        private sealed class TableA { public int Value; }
        private sealed class TableB { public int Value; }
        private sealed class ConfigAssets : IAssetService
        {
            public int Loads, Releases;
            public UniTaskCompletionSource Gate;
            public bool IsInitialized => true;
            public UniTask InitializeAsync(IProgress<float> p, CancellationToken ct) => UniTask.CompletedTask;
            public long GetDownloadBytes(params string[] tags) => 0;
            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> p = null, CancellationToken ct = default) => UniTask.FromResult(true);
            public async UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken ct = default) where T : UnityEngine.Object
            {
                Loads++; if (Gate != null) await Gate.Task;
                var text = new TextAsset(location);
                return new AssetLease<T>(text as T, Disposable.Create(() => { Releases++; UnityEngine.Object.DestroyImmediate(text); }));
            }
            public UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken ct = default) => throw new NotSupportedException();
            public bool IsLocationValid(string location) => true;
            public UniTask UnloadUnusedAsync() => UniTask.CompletedTask;
        }
        [Test]
        public void Config_BatchFailurePreservesPreviousGenerationAndReleasesEveryLease()
        {
            var assets = new ConfigAssets(); var config = new ConfigService(assets); var version = 1; var fail = false;
            config.Register("a", _ => new TableA { Value = version });
            config.Register("b", _ => fail ? throw new InvalidOperationException("parse") : new TableB { Value = version });
            config.LoadAllAsync(null, default).GetAwaiter().GetResult();
            version = 2; fail = true;
            Assert.Throws<InvalidOperationException>(() => config.LoadAllAsync(null, default).GetAwaiter().GetResult());
            Assert.IsTrue(config.IsLoaded); Assert.AreEqual(1, config.Get<TableA>().Value); Assert.AreEqual(1, config.Get<TableB>().Value);
            Assert.AreEqual(4, assets.Releases);
            fail = false; config.LoadAllAsync(null, default).GetAwaiter().GetResult();
            Assert.AreEqual(2, config.Get<TableA>().Value); Assert.AreEqual(2, config.Get<TableB>().Value);
        }
        [Test]
        public void Config_RejectsDuplicatesConcurrentLoadAndLateRegistration_ExplicitReplaceWorks()
        {
            var assets = new ConfigAssets { Gate = new UniTaskCompletionSource() }; var config = new ConfigService(assets);
            config.Register("old", _ => new TableA { Value = 1 });
            Assert.Throws<InvalidOperationException>(() => config.Register("duplicate", _ => new TableA()));
            config.Replace("new", _ => new TableA { Value = 2 });
            var pending = config.LoadAllAsync(null, default);
            Assert.Throws<InvalidOperationException>(() => config.LoadAllAsync(null, default).GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => config.Register("late", _ => new TableB()));
            Assert.IsFalse(config.TryGet<TableA>(out _)); Assert.AreEqual(1, assets.Loads);
            assets.Gate.TrySetResult(); pending.GetAwaiter().GetResult(); Assert.AreEqual(2, config.Get<TableA>().Value);
            Assert.Throws<InvalidOperationException>(() => config.Replace("late", _ => new TableA()));
        }
        [Test]
        public void Registries_RejectImplicitReplacementAndMutationAfterResolution()
        {
            var ui = new UIRegistry(); var original = new UIWindowConfig("old", UILayer.Popup);
            ui.Register<RequiredArgsPresenter>(original, () => new RequiredArgsPresenter());
            original.CacheOnClose = true;
            Assert.Throws<InvalidOperationException>(() => ui.Register<RequiredArgsPresenter>(original, () => new RequiredArgsPresenter()));
            ui.Replace(typeof(RequiredArgsPresenter), new UIWindowConfig("new", UILayer.Popup), () => new RequiredArgsPresenter());
            var exposed = ui.Get(typeof(RequiredArgsPresenter)); exposed.CacheOnClose = true;
            Assert.AreEqual("new", exposed.Location); Assert.IsFalse(ui.Get(typeof(RequiredArgsPresenter)).CacheOnClose);
            Assert.Throws<InvalidOperationException>(() => ui.Replace(typeof(RequiredArgsPresenter), original, () => new RequiredArgsPresenter()));
            var states = new GameStateRegistry(); var first = new LifecycleProbeState(); var second = new LifecycleProbeState();
            states.Register(() => first); states.Replace(() => second); Assert.AreSame(second, states.Resolve<LifecycleProbeState>());
            Assert.Throws<InvalidOperationException>(() => states.Replace(() => first));
        }
        private sealed class RequiredArgsPresenter : Presenter<FaultInjectableView, int>
        { protected override UniTask OnOpenAsync(int args, CancellationToken ct) => UniTask.CompletedTask; }
        [Test]
        public void UI_MissingRequiredArgsFailsBeforeAssetOrPresenterCreation()
        {
            var assets = new ConfigAssets(); using var ui = new UIService(assets, new UIRegistry(), null);
            Assert.Throws<InvalidOperationException>(() => ui.OpenAsync<RequiredArgsPresenter>().GetAwaiter().GetResult());
            Assert.AreEqual(0, assets.Loads);
        }
        [Test]
        public void RemoteConfig_InvalidBatchDoesNotPublishAndNonFiniteValuesUseFallback()
        {
            var remote = new RemoteConfigService(); remote.ApplyOverrides(new Dictionary<string,string> { ["value"] = "1" });
            Assert.Throws<ArgumentException>(() => remote.ApplyOverrides(new Dictionary<string,string> { ["value"] = "2", [" "] = "bad" }));
            Assert.AreEqual(1, remote.GetInt("value"));
            remote.ApplyOverrides(new Dictionary<string,string> { ["value"] = "NaN" });
            Assert.AreEqual(3, remote.GetFloat("value", 3));
        }
    }
}
