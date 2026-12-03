using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Commands;
using HCGF.Core.Events;
using HCGF.Core.FSM;
using HCGF.Core.Lifecycle;
using HCGF.Core.Pooling;
using HCGF.Core.Storage;
using HCGF.Editor;
using HCGF.Platform;
using HCGF.Save;
using HCGF.UI;
using NUnit.Framework;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Tests
{
    /// <summary>Domain-agnostic unit tests covering HCGF Framework v0.2 core infrastructure.</summary>
    public sealed class FrameworkEditModeTests
    {
        private readonly struct PingEvent
        {
            public readonly int Value;
            public PingEvent(int value) => Value = value;
        }

        [Test]
        public void EventBus_UnsubscribeDuringPublish_IsSafe()
        {
            var bus = new EventBus();
            var received = 0;
            IDisposable sub = null;
            sub = bus.Subscribe<PingEvent>(e =>
            {
                received += e.Value;
                sub.Dispose();
            });

            bus.Publish(new PingEvent(5));
            bus.Publish(new PingEvent(10));

            Assert.AreEqual(5, received);
        }

        private sealed class AddNumberCommand : IUndoableCommand
        {
            private readonly List<int> _target;
            private readonly int _value;
            public AddNumberCommand(List<int> target, int value) { _target = target; _value = value; }
            public void Execute() => _target.Add(_value);
            public void Undo() => _target.RemoveAt(_target.Count - 1);
        }

        [Test]
        public void CommandHistory_UndoRedo_RestoresExactState()
        {
            var list = new List<int>();
            var history = new CommandHistory(capacity: 4);

            history.Execute(new AddNumberCommand(list, 1));
            history.Execute(new AddNumberCommand(list, 2));
            Assert.AreEqual(new[] { 1, 2 }, list);

            Assert.IsTrue(history.Undo());
            Assert.AreEqual(new[] { 1 }, list);

            Assert.IsTrue(history.Redo());
            Assert.AreEqual(new[] { 1, 2 }, list);
        }

        [Test]
        public void Pool_ReusesInstancesAndInvokesLifecycle()
        {
            var created = 0;
            var pool = new Pool<DummyPoolable>(() => { created++; return new DummyPoolable(); });

            var a = pool.Get();
            Assert.AreEqual(1, a.Spawns);
            pool.Release(a);
            Assert.AreEqual(1, a.Despawns);

            var b = pool.Get();
            Assert.AreSame(a, b);
            Assert.AreEqual(1, created);
            Assert.AreEqual(2, b.Spawns);
        }

        [Test]
        public void OfflineRegenClock_ClockRollback_ClampsWithoutFreezingRegen()
        {
            // Rolled back 1 hour before anchor: must clamp anchor and keep countdown <= regenSeconds
            var rollback = OfflineRegenClock.Evaluate(currentAmount: 5, maxAmount: 10, regenSeconds: 100, anchorUtc: 10_000, nowUtc: 6_400);
            Assert.AreEqual(5, rollback.NewAmount);
            Assert.AreEqual(6_400, rollback.NewAnchorUtc);
            Assert.AreEqual(100, rollback.SecondsToNext);
            Assert.IsTrue(rollback.Changed);

            // Advance 250s from clamped anchor -> +2 points, 50s remaining
            var advanced = OfflineRegenClock.Evaluate(rollback.NewAmount, 10, 100, rollback.NewAnchorUtc, 6_650);
            Assert.AreEqual(7, advanced.NewAmount);
            Assert.AreEqual(6_600, advanced.NewAnchorUtc);
            Assert.AreEqual(50, advanced.SecondsToNext);
        }

        [Test]
        public void TimerService_ScaledAndUnscaled_FiresAndCancelsDeterministically()
        {
            var timers = new TimerService();
            var firedScaled = 0;
            var firedUnscaled = 0;

            var h1 = timers.Schedule(1f, () => firedScaled++, unscaled: false);
            var h2 = timers.ScheduleRepeating(0.5f, () => firedUnscaled++, unscaled: true);

            // Simulate game paused (scaledDelta = 0, unscaledDelta = 0.6)
            timers.Step(0f, 0.6f);
            Assert.AreEqual(0, firedScaled);
            Assert.AreEqual(1, firedUnscaled);

            timers.Cancel(h2);
            timers.Step(1.1f, 0.6f);
            Assert.AreEqual(1, firedScaled);
            Assert.AreEqual(1, firedUnscaled);
            timers.Cancel(h1);
        }

        [Test]
        public void RedDotService_TrieBubblesLeafChangesToAncestors()
        {
            using var redDots = new RedDotService();
            var lobbyCount = -1;
            using var sub = redDots.Observe("Lobby").Subscribe(c => lobbyCount = c);

            redDots.SetLeafCount("Lobby/Shop/DailyFree", 1);
            redDots.SetLeafCount("/Lobby/Quest/Main/", 3);
            Assert.AreEqual(1, redDots.GetCount("Lobby/Shop"));
            Assert.AreEqual(4, redDots.GetCount("/Lobby/"));
            Assert.AreEqual(4, lobbyCount);

            redDots.SetLeafCount("Lobby/Quest/Main", 1);
            Assert.AreEqual(2, lobbyCount);
        }

        [Test]
        public void PopupQueue_OrdersByPriorityAndSkipsFalsePredicates()
        {
            using var queue = new PopupQueue();
            var log = new List<string>();
            queue.Pause();
            queue.Enqueue(_ => { log.Add("low"); return UniTask.CompletedTask; }, priority: 1);
            queue.Enqueue(_ => { log.Add("skipped"); return UniTask.CompletedTask; }, priority: 100, canShow: () => false);
            queue.Enqueue(_ => { log.Add("high"); return UniTask.CompletedTask; }, priority: 10);

            queue.Resume();
            queue.WaitIdleAsync().GetAwaiter().GetResult();

            Assert.AreEqual(new[] { "high", "low" }, log);
        }

        [Serializable]
        private sealed class SampleDto { public int score; }

        private sealed class SampleSaveModel : SaveableModel<SampleDto>
        {
            public override string SaveKey => "test.sample";
            public int Score
            {
                get => Data.score;
                set { Data.score = value; MarkDirty(); }
            }
        }

        [Test]
        public void IntegritySerializer_DetectsTamperingAndAcceptsLegacyPlaintext()
        {
            var serializer = new IntegritySerializer(new JsonUtilitySerializer(), "secret-salt-123", obfuscate: true, acceptLegacyPlaintext: true);
            var signed = serializer.Serialize(new SampleDto { score = 42 });
            Assert.AreEqual(42, serializer.Deserialize<SampleDto>(signed).score);

            // Tampering with payload must fail HMAC verification
            var tampered = signed.Substring(0, signed.Length - 2) + "XX";
            Assert.Throws<InvalidOperationException>(() => serializer.Deserialize<SampleDto>(tampered));

            // Legacy plaintext JSON still deserializes cleanly during migration
            Assert.AreEqual(99, serializer.Deserialize<SampleDto>("{\"score\":99}").score);
        }

        [Test]
        public void SaveableModel_CorruptedPrimarySave_RecoversFromBackupSlot()
        {
            var storage = new MemoryKeyValueStorage();
            var serializer = new IntegritySerializer(new JsonUtilitySerializer(), "salt", obfuscate: true);

            var m1 = new SampleSaveModel { Score = 100 };
            m1.Save(storage, serializer);

            m1.Score = 250;
            m1.Save(storage, serializer); // rotates 100 into test.sample.bak, writes 250 into test.sample

            // Simulate interrupted/corrupted write on primary key
            storage.SetString("test.sample", "HCGF1|bad_mac|corrupted_payload");

            var m2 = new SampleSaveModel();
            m2.Load(storage, serializer);
            Assert.AreEqual(100, m2.Score);
        }

        private sealed class FakeCloudSaveSync : ICloudSaveSync
        {
            public bool IsAvailable => true;
            public int PullCalls;
            public int PushCalls;
            public string CloudSnapshotJson = "{\"score\":777}";
            public string LastPushedJson;

            public UniTask<bool> PullAsync(IKeyValueStorage localStorage, CancellationToken cancellationToken = default)
            {
                PullCalls++;
                localStorage.SetString("test.sample", CloudSnapshotJson);
                return UniTask.FromResult(true);
            }

            public UniTask<bool> PushAsync(IKeyValueStorage localStorage, CancellationToken cancellationToken = default)
            {
                PushCalls++;
                LastPushedJson = localStorage.GetString("test.sample");
                return UniTask.FromResult(true);
            }
        }

        [Test]
        public void CloudSaveSync_BootPullAndDirtyPush_ExecuteEndToEnd()
        {
            var storage = new MemoryKeyValueStorage();
            var serializer = new JsonUtilitySerializer();
            var bus = new EventBus();
            var cloud = new FakeCloudSaveSync();
            using var save = new SaveService(storage, serializer, bus, new SaveSettings { autoSaveInterval = 0f }, cloud);

            var model = new SampleSaveModel();
            save.Register(model);

            // Boot step pulls cloud snapshot into local storage BEFORE SaveService.LoadAll() hydrates registered models
            var bootStep = new SaveBootStep(save, storage, cloud);
            bootStep.ExecuteAsync(null, CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreEqual(1, cloud.PullCalls);
            Assert.AreEqual(777, model.Score);

            // Mutating model and flushing dirty saves triggers non-blocking cloud push
            model.Score = 900;
            save.SaveDirty();
            Assert.AreEqual(1, cloud.PushCalls);
            Assert.AreEqual("{\"score\":900}", cloud.LastPushedJson);
        }

        [Test]
        public void RemoteConfigAndLocalization_ResolveTypedValuesAndFallback()
        {
            var remote = new RemoteConfigService();
            remote.ApplyOverrides(new Dictionary<string, string>
            {
                ["ads.cd"] = "35.5",
                ["ads.enabled"] = "true",
                ["max_retry"] = "4",
            });
            Assert.AreEqual(35.5f, remote.GetFloat("ads.cd"), 0.001f);
            Assert.IsTrue(remote.GetBool("ads.enabled"));
            Assert.AreEqual(4, remote.GetInt("max_retry"));
            Assert.AreEqual("fallback", remote.GetString("missing", "fallback"));

            var bus = new EventBus();
            var loc = new LocalizationService(bus, new MemoryKeyValueStorage());
            loc.LoadLanguageTable("en", new Dictionary<string, string> { ["hello"] = "Hello {0}" });
            loc.LoadLanguageTable("zh", new Dictionary<string, string> { ["hello"] = "你好 {0}" });

            Assert.AreEqual("Hello Hero", loc.Format("hello", "Hero"));
            loc.SetLanguage("zh");
            Assert.AreEqual("你好 Hero", loc.Format("hello", "Hero"));

            // ConfigBootStep fetches IRemoteConfigService alongside IConfigService
            var bootStep = new ConfigBootStep(new ConfigService(null), remote);
            bootStep.ExecuteAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.IsTrue(remote.IsFetched);
        }

        private readonly struct RootCommand { public readonly int V; public RootCommand(int v) => V = v; }
        private readonly struct ScopedCommand { public readonly int V; public ScopedCommand(int v) => V = v; }
        private sealed class RootHandler : ICommandHandler<RootCommand, int> { public int Handle(in RootCommand c) => c.V * 2; }
        private sealed class ScopedHandler : ICommandHandler<ScopedCommand, int> { public int Handle(in ScopedCommand c) => c.V * 7; }

        [Test]
        public void CommandBus_ChildScope_ResolvesBothScopedAndRootHandlers()
        {
            var rootBuilder = new ContainerBuilder();
            new CoreInstaller().Install(rootBuilder);
            rootBuilder.RegisterCommandHandlers<RootHandler>();

            using var root = rootBuilder.Build();
            using var childScope = root.CreateScope(childBuilder =>
            {
                childBuilder.RegisterCommandHandlers<ScopedHandler>(Lifetime.Scoped);
            });

            var childBus = childScope.Resolve<ICommandBus>();
            Assert.AreEqual(21, childBus.Send<ScopedCommand, int>(new ScopedCommand(3)));
            Assert.AreEqual(10, childBus.Send<RootCommand, int>(new RootCommand(5)));
        }

        [Test]
        public void PlatformSettings_ResolvesPlacementOverridesAndFallback()
        {
            var settings = new PlatformSettings
            {
                rewardedAdUnitId = "default_unit",
                rewardedPlacements = new[]
                {
                    new AdPlacementEntry { placement = "result_x3", adUnitId = "high_ecpm_unit" },
                },
            };

            Assert.AreEqual("high_ecpm_unit", settings.ResolveRewardedUnitId("result_x3"));
            Assert.AreEqual("default_unit", settings.ResolveRewardedUnitId("revive"));
            Assert.AreEqual("default_unit", settings.ResolveRewardedUnitId(null));
        }

        [Test]
        public void GameStateMachine_SequentialTransitions_TrackLogOrder()
        {
            var log = new List<string>();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(log);
            builder.Register<GameStateRegistry>(Lifetime.Singleton);
            builder.Register<GameStateMachine>(Lifetime.Singleton).As<IGameStateMachine>();
            builder.RegisterState<StateA>();
            builder.RegisterState<StateB>();

            using var resolver = builder.Build();
            var fsm = resolver.Resolve<IGameStateMachine>();
            fsm.ChangeStateAsync<StateA>().GetAwaiter().GetResult();
            fsm.ChangeStateAsync<StateB>().GetAwaiter().GetResult();

            Assert.AreEqual(new[] { "EnterA", "ExitA", "EnterB" }, log);
        }

        [Test]
        public void CoreServices_RunWithoutVContainer_ViaPureCSharpFactories()
        {
            var log = new List<string>();
            var stateRegistry = new GameStateRegistry();
            stateRegistry.Register(() => new StateA(log));
            stateRegistry.Register(() => new StateB(log));

            using var fsm = new GameStateMachine(stateRegistry);
            fsm.ChangeStateAsync<StateA>().GetAwaiter().GetResult();
            fsm.ChangeStateAsync<StateB>().GetAwaiter().GetResult();
            Assert.AreEqual(new[] { "EnterA", "ExitA", "EnterB" }, log);

            var rootHandler = new RootHandler();
            var bus = new CommandBus(t => t == typeof(ICommandHandler<RootCommand, int>) ? rootHandler : null);
            Assert.AreEqual(10, bus.Send<RootCommand, int>(new RootCommand(5)));
            Assert.Throws<InvalidOperationException>(() => bus.Send<ScopedCommand, int>(new ScopedCommand(1)));
        }

        private sealed class StateA : IState
        {
            private readonly List<string> _log;
            [Inject] public StateA(List<string> log) => _log = log;
            public UniTask EnterAsync(CancellationToken ct) { _log.Add("EnterA"); return UniTask.CompletedTask; }
            public UniTask ExitAsync(CancellationToken ct) { _log.Add("ExitA"); return UniTask.CompletedTask; }
        }

        private sealed class StateB : IState
        {
            private readonly List<string> _log;
            [Inject] public StateB(List<string> log) => _log = log;
            public UniTask EnterAsync(CancellationToken ct) { _log.Add("EnterB"); return UniTask.CompletedTask; }
            public UniTask ExitAsync(CancellationToken ct) { _log.Add("ExitB"); return UniTask.CompletedTask; }
        }

        private sealed class DuplicateSampleSaveModel : SaveableModel<SampleDto>
        {
            public override string SaveKey => "test.sample";
        }

        private sealed class EmptyKeySaveModel : SaveableModel<SampleDto>
        {
            public override string SaveKey => "   ";
        }

        [Test]
        public void SaveService_DuplicateOrEmptySaveKey_ThrowsActionableException()
        {
            var storage = new MemoryKeyValueStorage();
            var serializer = new JsonUtilitySerializer();
            var bus = new EventBus();
            using var save = new SaveService(storage, serializer, bus, new SaveSettings { autoSaveInterval = 0f });

            var first = new SampleSaveModel();
            save.Register(first);
            save.Register(first); // Idempotent re-registration of same instance is allowed

            var dupEx = Assert.Throws<InvalidOperationException>(() => save.Register(new DuplicateSampleSaveModel()));
            StringAssert.Contains("Duplicate SaveKey 'test.sample'", dupEx.Message);

            Assert.Throws<ArgumentException>(() => save.Register(new EmptyKeySaveModel()));
        }

        [Test]
        public void BootPipeline_MissingGameEntry_ThrowsActionableGuidance()
        {
            var settings = ScriptableObject.CreateInstance<FrameworkSettings>();
            try
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    _ = new BootPipeline(Array.Empty<IBootStep>(), null, new EventBus(), settings, gameEntry: null));
                StringAssert.Contains("Missing IGameEntry registration", ex.Message);
                StringAssert.Contains("As<IGameEntry>()", ex.Message);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [UnityEngine.Scripting.Preserve]
        private sealed class UnprotectedDiService
        {
            public UnprotectedDiService(IEventBus bus) { }
        }

        private sealed class UnprotectedState : IState
        {
            public UnprotectedState(IEventBus bus) { }
            public UniTask EnterAsync(CancellationToken ct) => UniTask.CompletedTask;
            public UniTask ExitAsync(CancellationToken ct) => UniTask.CompletedTask;
        }

        [UnityEngine.Scripting.Preserve]
        private sealed class ProtectedDiService
        {
            [UnityEngine.Scripting.Preserve]
            public ProtectedDiService(IEventBus bus) { }
        }

        [Test]
        public void Il2CppDiValidator_DetectsUnprotectedConstructors_AndPassesAllRuntimeAssemblies()
        {
            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(UnprotectedDiService), out var err1));
            StringAssert.Contains("UnprotectedDiService", err1);

            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(UnprotectedState), out var err2));
            StringAssert.Contains("UnprotectedState", err2);

            Assert.IsTrue(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(ProtectedDiService), out _));

            var runtimeErrors = new List<string>();
            MiniGameAssetValidator.ScanRuntimeAssembliesForIl2CppDi(runtimeErrors);
            Assert.IsEmpty(runtimeErrors, string.Join("\n", runtimeErrors));
        }

        private sealed class BadServiceLocatorUser
        {
            public BadServiceLocatorUser(IObjectResolver resolver) { _ = resolver; }
        }

        [Test]
        public void DiBoundaryValidator_DetectsResolverLeak_AndAllRuntimeAssembliesPass()
        {
            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForDiBoundary(typeof(BadServiceLocatorUser), out var reason));
            StringAssert.Contains("IObjectResolver", reason);

            Assert.IsTrue(MiniGameAssetValidator.AuditTypeForDiBoundary(typeof(CoreInstaller), out _));

            var boundaryErrors = new List<string>();
            MiniGameAssetValidator.ScanRuntimeAssembliesForDiBoundary(boundaryErrors);
            Assert.IsEmpty(boundaryErrors, string.Join("\n", boundaryErrors));
        }

        [Test]
        public void IntegritySaltValidator_WarnsOnDefaultSaltInRelease_AndPassesCustomSalt()
        {
            var settings = ScriptableObject.CreateInstance<FrameworkSettings>();
            try
            {
                // Default salt in Release -> must warn
                Assert.IsFalse(MiniGameAssetValidator.AuditFrameworkSettings(settings, isReleaseBuild: true, out var warn));
                StringAssert.Contains(SaveSettings.DefaultIntegritySalt, warn);

                // Default salt in Development -> allowed without warning
                Assert.IsTrue(MiniGameAssetValidator.AuditFrameworkSettings(settings, isReleaseBuild: false, out _));

                // Custom per-game salt in Release -> passes cleanly
                settings.save.integritySalt = "my-hybrid-casual-game-2026-salt";
                Assert.IsTrue(MiniGameAssetValidator.AuditFrameworkSettings(settings, isReleaseBuild: true, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void TimerService_CancelAllInsideCallback_DoesNotThrowAndAllowsReschedule()
        {
            var timers = new TimerService();
            var log = new List<string>();

            timers.Schedule(0.5f, () =>
            {
                log.Add("first");
                timers.CancelAll();
                timers.Schedule(0.5f, () => log.Add("rescheduled"));
            });
            timers.Schedule(0.5f, () => log.Add("cancelled_sibling"));

            Assert.DoesNotThrow(() => timers.Step(0.6f, 0.6f));
            Assert.AreEqual(new[] { "first" }, log);

            timers.Step(0.6f, 0.6f);
            Assert.AreEqual(new[] { "first", "rescheduled" }, log);
        }

        [Test]
        public void SafeAreaFitter_ReappliesOnInvalidateAll_AndUIRootDisposesCleanly()
        {
            var prevProvider = SafeAreaFitter.SafeAreaProvider;
            var bus = new EventBus();
            var root = UIRoot.Create(new UISettings(), bus);
            try
            {
                var currentSafe = new Rect(0, 0, Screen.width, Screen.height);
                SafeAreaFitter.SafeAreaProvider = () => currentSafe;

                var container = UIRoot.CreateSafeAreaContainer(root.GetLayer(UILayer.Screen));
                var fitter = container.GetComponent<SafeAreaFitter>();
                Assert.AreEqual(1f, container.anchorMax.y, 0.001f);
                Assert.IsFalse(fitter.NeedsRefresh);

                // Simulate mini-game capsule inset changing without Screen.width/height changing:
                currentSafe = new Rect(0, 0, Screen.width, Screen.height * 0.85f);
                fitter.Refresh(); // Not invalidated yet -> cached anchor remains 1.0
                Assert.AreEqual(1f, container.anchorMax.y, 0.001f);

                bus.Publish(new AppPauseEvent(false)); // triggers SafeAreaFitter.InvalidateAll() via UIRoot
                Assert.IsTrue(fitter.NeedsRefresh);
                fitter.Refresh(); // Equivalent to next PlayMode Update() tick
                Assert.AreEqual(0.85f, container.anchorMax.y, 0.01f);
            }
            finally
            {
                SafeAreaFitter.SafeAreaProvider = prevProvider;
                root.Dispose();
            }

            Assert.IsTrue(root == null || root.gameObject == null);
            Assert.IsNull(GameObject.Find("[HCGF.UIRoot]"));
        }

        private sealed class FakePreloadAssetService : IAssetService
        {
            public bool IsInitialized { get; set; }
            public long BytesPerTag = 1024;
            public bool NextDownloadResult = false;
            public int DownloadAttempts;

            public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken)
            {
                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public long GetDownloadBytes(params string[] tags)
            {
                if (!IsInitialized) throw new InvalidOperationException("Not initialized");
                return BytesPerTag;
            }

            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default)
            {
                DownloadAttempts++;
                return UniTask.FromResult(NextDownloadResult);
            }

            public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : UnityEngine.Object
                => throw new NotImplementedException();

            public UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
                => throw new NotImplementedException();

            public bool IsLocationValid(string location) => true;

            public UniTask UnloadUnusedAsync() => UniTask.CompletedTask;
        }

        [Test]
        public void PreloadService_RetriesFailedOrPrematureTags_AndDeduplicatesCompletedTags()
        {
            var assets = new FakePreloadAssetService { IsInitialized = false, NextDownloadResult = false };
            using var preload = new PreloadService(assets);

            // 1. Enqueued before AssetsBootStep initializes -> deferred without permanent suppression
            preload.EnqueueTags("level_02");
            Assert.AreEqual(0, assets.DownloadAttempts);

            // 2. Initialized, first attempt fails -> eligible for retry
            assets.IsInitialized = true;
            preload.Pause();
            preload.Resume();
            Assert.AreEqual(1, assets.DownloadAttempts);

            // 3. Re-enqueue after transient failure -> retries and succeeds
            assets.NextDownloadResult = true;
            preload.EnqueueTags("level_02");
            Assert.AreEqual(2, assets.DownloadAttempts);

            // 4. Subsequent enqueue of completed tag is deduplicated
            preload.EnqueueTags("level_02");
            Assert.AreEqual(2, assets.DownloadAttempts);
        }

        private sealed class OrderTrackingAssetService : IAssetService
        {
            private readonly List<string> _order;
            public OrderTrackingAssetService(List<string> order) => _order = order;
            public bool IsInitialized => true;
            public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken) => UniTask.CompletedTask;
            public long GetDownloadBytes(params string[] tags) => 0;
            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default) => UniTask.FromResult(true);
            public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : UnityEngine.Object => throw new NotImplementedException();
            public UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
            public bool IsLocationValid(string location) => false;
            public UniTask UnloadUnusedAsync()
            {
                _order.Add("unload_unused");
                return UniTask.CompletedTask;
            }
        }

        private sealed class OrderTrackingReleasable : IMemoryReleasable
        {
            private readonly List<string> _order;
            public OrderTrackingReleasable(List<string> order) => _order = order;
            public void ReleaseMemory(int level) => _order.Add($"release_{level}");
        }

        [Test]
        public void MemoryPressureService_RunsPlatformGcOnceAfterAssetUnload()
        {
            var order = new List<string>();
            var bus = new EventBus();
            using var mem = new MemoryPressureService(new OrderTrackingAssetService(order), bus);
            mem.Initialize();
            mem.Register(new OrderTrackingReleasable(order));
            mem.SetGarbageCollector(() => order.Add("platform_gc"));

            mem.TrimMemoryAsync(1).GetAwaiter().GetResult();
            Assert.AreEqual(new[] { "release_1", "unload_unused", "platform_gc" }, order);
        }

        private sealed class DelayedPrefabAssetService : IAssetService
        {
            public readonly UniTaskCompletionSource<bool> Gate = new UniTaskCompletionSource<bool>();
            public GameObject Prefab;
            public bool IsInitialized => true;
            public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken) => UniTask.CompletedTask;
            public long GetDownloadBytes(params string[] tags) => 0;
            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default) => UniTask.FromResult(true);
            public async UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : UnityEngine.Object
            {
                await Gate.Task;
                return new AssetLease<T>(Prefab as T, new NoopDisposable());
            }
            public UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
            public bool IsLocationValid(string location) => true;
            public UniTask UnloadUnusedAsync() => UniTask.CompletedTask;
            private sealed class NoopDisposable : IDisposable { public void Dispose() { } }
        }

        [Test]
        public void GameObjectPool_CancelingOneCaller_DoesNotAbortConcurrentCaller()
        {
            var prefab = new GameObject("PoolTestPrefab");
            var assets = new DelayedPrefabAssetService { Prefab = prefab };
            var pool = new GameObjectPool(assets);
            try
            {
                using var cts1 = new CancellationTokenSource();
                var task1 = pool.SpawnAsync("VFX/Test", Vector3.zero, Quaternion.identity, cancellationToken: cts1.Token);
                var task2 = pool.SpawnAsync("VFX/Test", Vector3.zero, Quaternion.identity);

                cts1.Cancel();
                Assert.Throws<OperationCanceledException>(() => task1.GetAwaiter().GetResult());

                assets.Gate.TrySetResult(true);
                var instance2 = task2.GetAwaiter().GetResult();
                Assert.IsNotNull(instance2);
                pool.Despawn(instance2);
            }
            finally
            {
                pool.Dispose();
                UnityEngine.Object.DestroyImmediate(prefab);
            }
        }

        private interface ICustomUnattributedService { }

        // Deliberately NO [Preserve] on class or constructor and NO DiRoleInterfaces:
        private sealed class UnattributedInstallerService : ICustomUnattributedService
        {
            public UnattributedInstallerService(IEventBus bus) { _ = bus; }
        }

        private sealed class SampleTestInstaller : IInstaller
        {
            public void Install(IContainerBuilder builder)
            {
                builder.Register<UnattributedInstallerService>(Lifetime.Singleton).As<ICustomUnattributedService>();
            }
        }

        private sealed class UnprotectedAsyncHandler : IAsyncCommandHandler<RootCommand>
        {
            public UnprotectedAsyncHandler(IEventBus bus) { _ = bus; }
            public UniTask HandleAsync(RootCommand command, CancellationToken cancellationToken) => UniTask.CompletedTask;
        }

        [Test]
        public void Il2CppDiValidator_CatchesUnattributedInstallerService_AsyncHandler_AndForbiddenBuildScenes()
        {
            // 1. IL scanner discovers UnattributedInstallerService inside SampleTestInstaller.Install
            var registered = MiniGameAssetValidator.DiscoverInstallerRegisteredTypes(new[] { typeof(SampleTestInstaller) });
            CollectionAssert.Contains(registered, typeof(UnattributedInstallerService));
            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForIl2CppDi(
                typeof(UnattributedInstallerService),
                out var customErr,
                forceDiCandidate: registered.Contains(typeof(UnattributedInstallerService))));
            StringAssert.Contains("UnattributedInstallerService", customErr);

            // 2. IAsyncCommandHandler<T> without [Inject]/[Preserve] is caught
            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(UnprotectedAsyncHandler), out var asyncErr));
            StringAssert.Contains("UnprotectedAsyncHandler", asyncErr);

            // 3. Build Settings scene rules: single Boot.unity + InitTestScene allowed; Features/ scene or multiple scenes rejected
            Assert.IsTrue(MiniGameAssetValidator.AuditScenePaths(new[]
            {
                ("Assets/Game/Scenes/Boot.unity", true),
                ("Assets/InitTestScene123.unity", true),
            }, out _));

            Assert.IsFalse(MiniGameAssetValidator.AuditScenePaths(new[]
            {
                ("Assets/Game/Scenes/Boot.unity", true),
                ("Assets/Game/Features/Gameplay/Scenes/Level_01.unity", true),
            }, out var featureSceneErr));
            StringAssert.Contains("Level_01.unity", featureSceneErr);

            Assert.IsFalse(MiniGameAssetValidator.AuditScenePaths(new[]
            {
                ("Assets/Game/Scenes/Boot.unity", true),
                ("Assets/Game/Scenes/Extra.unity", true),
            }, out var multiSceneErr));
            StringAssert.Contains("Multiple scenes", multiSceneErr);
        }

        [Test]
        public void Documentation_BilingualPairs_SkillFrontmatter_AndRelativeLinks_AreValid()
        {
            var repoRoot = TryFindRepoRoot();
            if (repoRoot == null)
            {
                // Running as an external UPM dependency outside the HCGF monorepo: validate embedded package READMEs only.
                var pkgRoot = Path.GetFullPath("Packages/com.hcgf.framework");
                if (Directory.Exists(pkgRoot))
                {
                    var pkgErrors = new List<string>();
                    ValidateBilingualReadmePairsInDirectory(pkgRoot, pkgErrors);
                    ValidateRelativeMarkdownLinks(Directory.GetFiles(pkgRoot, "*.md", SearchOption.AllDirectories), pkgRoot, pkgErrors);
                    Assert.IsEmpty(pkgErrors, string.Join("\n", pkgErrors));
                }
                return;
            }

            var errors = new List<string>();

            // 1. Bilingual pairing check across root README, Docs/, Assets/Game, Assets/Template/Modules, and Packages/com.hcgf.framework
            CheckPairExists(Path.Combine(repoRoot, "README.md"), Path.Combine(repoRoot, "README.zh-CN.md"), repoRoot, errors);

            var docsDir = Path.Combine(repoRoot, "Docs");
            foreach (var docFile in Directory.GetFiles(docsDir, "*.md", SearchOption.TopDirectoryOnly))
            {
                if (docFile.EndsWith(".zh-CN.md", StringComparison.Ordinal))
                {
                    var enTwin = docFile.Substring(0, docFile.Length - ".zh-CN.md".Length) + ".md";
                    if (!File.Exists(enTwin))
                        errors.Add($"Missing English twin for '{ Path.GetRelativePath(repoRoot, docFile) }'");
                }
                else
                {
                    var zhTwin = docFile.Substring(0, docFile.Length - ".md".Length) + ".zh-CN.md";
                    if (!File.Exists(zhTwin))
                        errors.Add($"Missing zh-CN twin for '{ Path.GetRelativePath(repoRoot, docFile) }'");
                }
            }

            ValidateBilingualReadmePairsInDirectory(Path.Combine(repoRoot, "Assets/Game"), errors);
            ValidateBilingualReadmePairsInDirectory(Path.Combine(repoRoot, "Assets/Template/Modules"), errors);
            ValidateBilingualReadmePairsInDirectory(Path.Combine(repoRoot, "Packages/com.hcgf.framework"), errors);

            // 2. Workspace Skills (.agents/skills/*/SKILL.md) frontmatter validation
            var skillsRoot = Path.Combine(repoRoot, ".agents/skills");
            Assert.IsTrue(Directory.Exists(skillsRoot), $"Expected workspace skills directory at {skillsRoot}");
            var skillDirs = Directory.GetDirectories(skillsRoot);
            Assert.GreaterOrEqual(skillDirs.Length, 3, "Expected at least 3 HCGF workspace skills.");

            var mdFilesToCheckLinks = new List<string>
            {
                Path.Combine(repoRoot, "AGENTS.md"),
                Path.Combine(repoRoot, "README.md"),
                Path.Combine(repoRoot, "README.zh-CN.md"),
            };
            mdFilesToCheckLinks.AddRange(Directory.GetFiles(docsDir, "*.md", SearchOption.AllDirectories));
            mdFilesToCheckLinks.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "Assets/Game"), "README*.md", SearchOption.AllDirectories));
            mdFilesToCheckLinks.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "Assets/Template/Modules"), "README*.md", SearchOption.AllDirectories));
            mdFilesToCheckLinks.AddRange(Directory.GetFiles(Path.Combine(repoRoot, "Packages/com.hcgf.framework"), "README*.md", SearchOption.AllDirectories));

            foreach (var skillDir in skillDirs)
            {
                var folderName = Path.GetFileName(skillDir);
                var skillFile = Path.Combine(skillDir, "SKILL.md");
                if (!File.Exists(skillFile))
                {
                    errors.Add($"Skill directory '{folderName}' is missing SKILL.md");
                    continue;
                }

                mdFilesToCheckLinks.Add(skillFile);
                var text = File.ReadAllText(skillFile);
                if (!text.StartsWith("---\n", StringComparison.Ordinal) && !text.StartsWith("---\r\n", StringComparison.Ordinal))
                {
                    errors.Add($"Skill '{folderName}/SKILL.md' is missing YAML frontmatter.");
                    continue;
                }

                if (!Regex.IsMatch(text, $@"(?m)^name:\s*{Regex.Escape(folderName)}\s*$"))
                    errors.Add($"Skill '{folderName}/SKILL.md' frontmatter 'name' must match directory name '{folderName}'.");
                if (!Regex.IsMatch(text, @"(?m)^description:\s*\S+"))
                    errors.Add($"Skill '{folderName}/SKILL.md' frontmatter is missing 'description'.");
            }

            // 3. Relative Markdown link integrity check across all docs, READMEs, AGENTS.md, and SKILL.md files
            ValidateRelativeMarkdownLinks(mdFilesToCheckLinks, repoRoot, errors);

            Assert.IsEmpty(errors, "Documentation consistency violations:\n" + string.Join("\n", errors));
        }

        private static string TryFindRepoRoot()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            for (var depth = 0; depth < 4 && dir != null; depth++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Docs")))
                {
                    return dir.FullName;
                }
            }
            return null;
        }

        private static void CheckPairExists(string enPath, string zhPath, string root, List<string> errors)
        {
            if (!File.Exists(enPath)) errors.Add($"Missing '{Path.GetRelativePath(root, enPath)}'");
            if (!File.Exists(zhPath)) errors.Add($"Missing '{Path.GetRelativePath(root, zhPath)}'");
        }

        private static void ValidateBilingualReadmePairsInDirectory(string rootDir, List<string> errors)
        {
            if (!Directory.Exists(rootDir)) return;
            foreach (var file in Directory.GetFiles(rootDir, "README*.md", SearchOption.AllDirectories))
            {
                var dir = Path.GetDirectoryName(file) ?? rootDir;
                var name = Path.GetFileName(file);
                if (string.Equals(name, "README.md", StringComparison.Ordinal))
                {
                    if (!File.Exists(Path.Combine(dir, "README.zh-CN.md")))
                        errors.Add($"Missing README.zh-CN.md next to '{file}'");
                }
                else if (string.Equals(name, "README.zh-CN.md", StringComparison.Ordinal))
                {
                    if (!File.Exists(Path.Combine(dir, "README.md")))
                        errors.Add($"Missing README.md next to '{file}'");
                }
            }
        }

        private static void ValidateRelativeMarkdownLinks(IEnumerable<string> mdFiles, string rootForDisplay, List<string> errors)
        {
            var inlineCodeRegex = new Regex(@"`[^`]*`", RegexOptions.Compiled);
            var linkRegex = new Regex(@"\[[^\]]*\]\(([^)]+)\)", RegexOptions.Compiled);

            foreach (var mdFile in mdFiles)
            {
                if (!File.Exists(mdFile)) continue;
                var baseDir = Path.GetDirectoryName(mdFile) ?? rootForDisplay;
                var lines = File.ReadAllLines(mdFile);
                var inFence = false;

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        inFence = !inFence;
                        continue;
                    }
                    if (inFence) continue;

                    var scrubbed = inlineCodeRegex.Replace(line, string.Empty);
                    foreach (Match match in linkRegex.Matches(scrubbed))
                    {
                        var rawTarget = match.Groups[1].Value.Trim();
                        if (string.IsNullOrEmpty(rawTarget) ||
                            rawTarget.StartsWith("#", StringComparison.Ordinal) ||
                            rawTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            rawTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                            rawTarget.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                            rawTarget.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var hashIdx = rawTarget.IndexOf('#');
                        var relPath = hashIdx >= 0 ? rawTarget.Substring(0, hashIdx) : rawTarget;
                        if (string.IsNullOrEmpty(relPath)) continue;

                        var resolved = Path.GetFullPath(Path.Combine(baseDir, relPath));
                        if (!File.Exists(resolved) && !Directory.Exists(resolved))
                        {
                            errors.Add($"{Path.GetRelativePath(rootForDisplay, mdFile)}:{i + 1} -> broken relative link '{rawTarget}'");
                        }
                    }
                }
            }
        }

        private sealed class DummyPoolable : IPoolable
        {
            public int Spawns;
            public int Despawns;
            public void OnSpawned() => Spawns++;
            public void OnDespawned() => Despawns++;
        }

        private sealed class MemoryKeyValueStorage : IKeyValueStorage
        {
            private readonly Dictionary<string, string> _map = new Dictionary<string, string>();
            public bool HasKey(string key) => _map.ContainsKey(key);
            public string GetString(string key, string defaultValue = null) => _map.TryGetValue(key, out var v) ? v : defaultValue;
            public void SetString(string key, string value) => _map[key] = value;
            public int GetInt(string key, int defaultValue = 0) => _map.TryGetValue(key, out var v) && int.TryParse(v, out var i) ? i : defaultValue;
            public void SetInt(string key, int value) => _map[key] = value.ToString();
            public void Delete(string key) => _map.Remove(key);
            public void Flush() { }
        }
    }
}
