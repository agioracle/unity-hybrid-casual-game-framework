using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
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
