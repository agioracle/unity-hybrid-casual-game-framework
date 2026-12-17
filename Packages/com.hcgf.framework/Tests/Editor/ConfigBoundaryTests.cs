using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Config;
using HCGF.Core.FSM;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Core.Lifecycle;
using System.Linq;
using VContainer;
using HCGF.UI;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace HCGF.Tests
{
    public sealed partial class FrameworkEditModeTests
    {
        private sealed class FailingRemote : IRemoteConfigService
        {
            public int Calls;
            public bool IsFetched => false;
            public UniTask FetchAsync(CancellationToken cancellationToken = default)
            {
                Calls++;
                return UniTask.FromException(new InvalidOperationException("offline"));
            }
            public void ApplyOverrides(IReadOnlyDictionary<string, string> overrides) => throw new NotSupportedException();
            public string GetString(string key, string defaultValue = "") => defaultValue;
            public int GetInt(string key, int defaultValue = 0) => defaultValue;
            public float GetFloat(string key, float defaultValue = 0) => defaultValue;
            public bool GetBool(string key, bool defaultValue = false) => defaultValue;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LocalTables_AreIndependentOfRemoteFailureAndRetry(bool required)
        {
            var builder = new ContainerBuilder();
            var assets = new ConfigAssets();
            builder.RegisterInstance<IAssetService>(assets);
            builder.RegisterInstance<IKeyValueStorage>(new MemoryKeyValueStorage());
            builder.Register<EventBus>(Lifetime.Singleton).As<IEventBus>();
            new LocalConfigInstaller().Install(builder);
            var remote = new FailingRemote();
            new RemoteConfigInstaller(remote, fetchOnBoot: required).Install(builder);
            using var root = builder.Build();
            var local = root.Resolve<IConfigService>();
            local.Register("a", _ => new TableA { Value = 7 });
            var steps = root.Resolve<IEnumerable<IBootStep>>().OrderBy(s => s.Order).ToArray();
            Assert.AreEqual(required ? 2 : 1, steps.Length);
            Assert.IsInstanceOf<LocalConfigBootStep>(steps[0]);
            steps[0].ExecuteAsync(null, default).GetAwaiter().GetResult();
            Assert.AreEqual(0, remote.Calls);
            if (required)
            {
                Assert.IsInstanceOf<RemoteConfigBootStep>(steps[1]);
                Assert.Throws<OperationCanceledException>(() => steps[1].ExecuteAsync(null, new CancellationToken(true)).GetAwaiter().GetResult());
                Assert.AreEqual(0, remote.Calls);
                for (int i = 0; i < 2; i++)
                    Assert.Throws<InvalidOperationException>(() => steps[1].ExecuteAsync(null, default).GetAwaiter().GetResult());
                Assert.AreEqual(2, remote.Calls);
            }
            Assert.AreEqual(7, local.Get<TableA>().Value);
            Assert.AreEqual(1, assets.Loads);
        }

        [Test]
        public void RemoteOnly_NoTableServicesOrAutomaticFetch()
        {
            var builder = new ContainerBuilder();
            new RemoteConfigInstaller().Install(builder);
            using var root = builder.Build();
            Assert.IsFalse(root.TryResolve<IConfigService>(out _));
            Assert.IsFalse(root.TryResolve<ILocalizationService>(out _));
            Assert.IsEmpty(root.Resolve<IEnumerable<IBootStep>>());
            var remote = root.Resolve<IRemoteConfigService>();
            Assert.IsFalse(remote.IsFetched);
            Assert.AreEqual(3, remote.GetInt("test", 3));
            remote.ApplyOverrides(new Dictionary<string, string> { ["test"] = "8" });
            Assert.AreEqual(8, remote.GetInt("test"));
        }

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
