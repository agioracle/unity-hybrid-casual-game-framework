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
    public sealed partial class FrameworkEditModeTests
    {
        [Test]
        public void CreatePresetSettings_RemainsCallableByExportersWithoutMenuItem()
        {
            Action createPresets = PlatformBuildMenu.CreatePresetSettings;
            Assert.IsFalse(createPresets.Method.IsDefined(typeof(UnityEditor.MenuItem), false));
        }

        [Test]
        public void PlatformOverride_InheritsOrReplacesWholeAdGroupsWithoutMutatingSources()
        {
            var source = ScriptableObject.CreateInstance<FrameworkSettings>();
            var overlay = ScriptableObject.CreateInstance<PlatformSettingsOverride>();
            FrameworkSettings result = null;
            try
            {
                source.gameId = "example.test";
                source.save.integritySalt = "test-only";
                source.platform.rewardedAdUnitId = "base";
                source.platform.interstitialAdUnitId = "keep";
                overlay.overrideRewarded = true;
                overlay.rewardedPlacements = new[] { new AdPlacementEntry { placement = "revive", adUnitId = "local" } };
                overlay.overrideCdn = true;
                overlay.hostServer = "https://assets.example.org";
                overlay.overrideApi = true;
                overlay.baseUrl = "https://api.example.org";
                overlay.targetFrameRate = 45;
                result = overlay.CreateEffective(source);
                Assert.AreEqual("example.test", result.gameId);
                Assert.AreEqual("test-only", result.save.integritySalt);
                Assert.AreEqual(45, result.platform.targetFrameRate);
                Assert.AreEqual("keep", result.platform.interstitialAdUnitId);
                Assert.AreEqual("local", result.platform.ResolveRewardedUnitId("revive"));
                Assert.IsEmpty(result.platform.ResolveRewardedUnitId("other"));
                Assert.AreEqual(overlay.hostServer, result.assets.hostServer);
                Assert.AreEqual(overlay.baseUrl, result.network.baseUrl);
                result.platform.rewardedPlacements[0].adUnitId = "changed";
                Assert.AreEqual("local", overlay.rewardedPlacements[0].adUnitId);
                Assert.AreEqual("base", source.platform.rewardedAdUnitId);
                Assert.AreEqual(60, source.platform.targetFrameRate);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(result);
                UnityEngine.Object.DestroyImmediate(overlay);
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void ReleaseSettings_BannerAndDuplicateAdPlacementsCannotPass()
        {
            var platform = new PlatformSettings { bannerAdUnitId = "banner" };
            var issues = new List<string>();
            SettingsChecks.Ads(platform, issues);
            Assert.AreEqual(1, issues.Count);
            var placement = new AdPlacementEntry { placement = "revive", adUnitId = "unit" };
            platform.rewardedPlacements = new[] { placement, placement };
            issues.Clear();
            SettingsChecks.Ads(platform, issues);
            Assert.AreEqual(1, issues.Count);
            platform.rewardedPlacements = new[] { placement };
            issues.Clear();
            SettingsChecks.Ads(platform, issues);
            Assert.IsEmpty(issues);
            platform.requiredRewardedPlacements = new[] { "revive", "double" };
            SettingsChecks.Ads(platform, issues);
            Assert.AreEqual(1, issues.Count);
            StringAssert.Contains("double", issues[0]);
            platform.rewardedAdUnitId = "fallback";
            issues.Clear();
            SettingsChecks.Ads(platform, issues);
            Assert.IsEmpty(issues);
        }

        [Test]
        public void ReleaseSettings_CheckOnlySelectedRemoteYooAssetMode()
        {
            var b = new ContainerBuilder();
            var assets = new AssetSettings { hostServer = "", fallbackHostServer = "" };
            new AssetsInstaller(assets).Install(b);
            var registrations = new List<Registration>();
            for (int i = 0; i < b.Count; ++i) registrations.Add(b[i].Build());
            var selected = CompositionAudit.SelectedProviders(registrations);
            var issues = new List<string>();
            var instances = CompositionAudit.SelectedSettings(registrations, issues);
            SettingsChecks.Resources(selected, instances, UnityEditor.BuildTarget.Android, issues);
            Assert.IsEmpty(issues);
            SettingsChecks.Resources(selected, instances, UnityEditor.BuildTarget.WebGL, issues);
            Assert.AreEqual(1, issues.Count);
            issues.Clear();
            assets.hostServer = "https://cdn.example.org/game";
            SettingsChecks.Resources(selected, instances, UnityEditor.BuildTarget.WebGL, issues);
            Assert.IsEmpty(issues);
            assets.fallbackHostServer = "https://127.0.0.1";
            SettingsChecks.Resources(selected, instances, UnityEditor.BuildTarget.WebGL, issues);
            Assert.AreEqual(1, issues.Count);
            issues.Clear();
            selected[typeof(IAssetService)] = typeof(IAssetService);
            SettingsChecks.Resources(selected, instances, UnityEditor.BuildTarget.WebGL, issues);
            Assert.IsEmpty(issues);
        }

        [Test]
        public void ReleaseSettings_CheckGameIdentityAndIgnoreLegacyIntegritySwitch()
        {
            var previous = SettingsChecks.ProjectGameId;
            var source = ScriptableObject.CreateInstance<FrameworkSettings>();
            try
            {
                SettingsChecks.ProjectGameId = () => "example.test";
                var errors = new List<string>();
                SettingsChecks.Identity("example.test", errors);
                Assert.IsEmpty(errors);
                SettingsChecks.Identity("example.other", errors);
                SettingsChecks.Identity(" ", errors);
                Assert.AreEqual(2, errors.Count);
                source.save.enableIntegrityInRelease = false;
                Assert.IsFalse(MiniGameAssetValidator.AuditFrameworkSettings(source, true, out _));
            }
            finally
            {
                SettingsChecks.ProjectGameId = previous;
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        private readonly struct PingEvent
        {
            public readonly int Value;
            public PingEvent(int value) => Value = value;
        }

        private sealed class TestPlayerSession : HCGF.Core.Identity.IPlayerSession
        {
            public HCGF.Core.Identity.PlayerSessionSnapshot Current => new HCGF.Core.Identity.PlayerSessionSnapshot(
                new HCGF.Core.Identity.SaveScope("test-game", "test-platform", "test-owner"), 1, false, HCGF.Core.Identity.PlayerSessionState.Ready);
            public bool IsCurrent(HCGF.Core.Identity.PlayerSessionSnapshot captured) => captured.Scope == Current.Scope && captured.Generation == Current.Generation;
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

        [TestCase(5, 123, 135, 5, 0, 0, true)]
        [TestCase(5, 0, 135, 5, 0, 0, false)]
        [TestCase(1, 0, 100, 1, 100, 10, true)]
        [TestCase(1, 120, 100, 1, 100, 10, true)]
        [TestCase(1, 100, 109, 1, 100, 1, false)]
        [TestCase(1, 100, 110, 2, 110, 10, true)]
        [TestCase(1, 100, 132, 4, 130, 8, true)]
        [TestCase(1, 100, 150, 5, 0, 0, true)]
        public void OfflineRegenClock_Boundaries(long amount, long anchor, long now,
            long expectedAmount, long expectedAnchor, int seconds, bool changed)
        {
            var result = OfflineRegenClock.Evaluate(amount, 5, 10, anchor, now);
            Assert.AreEqual(expectedAmount, result.NewAmount);
            Assert.AreEqual(expectedAnchor, result.NewAnchorUtc);
            Assert.AreEqual(seconds, result.SecondsToNext);
            Assert.AreEqual(changed, result.Changed);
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

        [TestCase(100)]
        [TestCase(1000)]
        [TestCase(10000)]
        public void Timers_InterleavedExpiryCompactsStablyAndDefersNewWork(int count)
        {
            var timers = new TimerService();
            var fired = new List<int>(count);
            var deferred = false;
            timers.Schedule(0, () => timers.Schedule(0, () => deferred = true));
            for (var i = 0; i < count; i++)
            {
                var id = i;
                timers.Schedule(i % 2, () => fired.Add(id));
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            timers.Step(0, 0);
            watch.Stop();
            TestContext.WriteLine($"timers={count} compact_us={watch.Elapsed.TotalMilliseconds * 1000:F1}");
            Assert.IsFalse(deferred);
            timers.Step(1, 1);
            Assert.IsTrue(deferred);
            Assert.AreEqual(count, fired.Count);
            for (var i = 0; i < count; i++)
                if (fired[i] != (i % (count / 2)) * 2 + i / (count / 2)) Assert.Fail("Callback order changed.");
        }

        [Test]
        public void Pool_TenThousandRentalsReuseOneObject()
        {
            var created = 0;
            var pool = new Pool<object>(() => { created++; return new object(); });
            pool.Rent().Dispose();
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10000; i++) pool.Rent().Dispose();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            TestContext.WriteLine($"pool rentals=10000 created={created} inactive={pool.CountInactive}");
            Assert.Less(bytes, 1024L);
            Assert.AreEqual(1, created);
            Assert.AreEqual(1, pool.CountInactive);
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
#pragma warning disable CS0618 // Exercise legacy two-slot storage before snapshot migration.
            m1.Save(storage, serializer);

            m1.Score = 250;
            m1.Save(storage, serializer); // rotates 100 into test.sample.bak, writes 250 into test.sample

            // Simulate interrupted/corrupted write on primary key
            storage.SetString("test.sample", "HCGF1|bad_mac|corrupted_payload");

            var m2 = new SampleSaveModel();
            m2.Load(storage, serializer);
#pragma warning restore CS0618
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
        public void LegacyCloudAdapter_IsRejectedBeforeRawStorageOrNetworkAccess()
        {
            var storage = new MemoryKeyValueStorage(); var cloud = new FakeCloudSaveSync();
            Assert.Throws<NotSupportedException>(() => new SaveService(storage, new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0f }, storage, new TestPlayerSession(), cloud));
            Assert.AreEqual(0, cloud.PullCalls); Assert.AreEqual(0, cloud.PushCalls);
            Assert.IsFalse(storage.HasKey("test.sample"));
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
            new CommandBusInstaller().Install(rootBuilder);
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
            using var save = new SaveService(storage, serializer, bus, new SaveSettings { autoSaveInterval = 0f }, storage, new TestPlayerSession());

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
                    _ = new BootPipeline(Array.Empty<IBootStep>(), new EventBus(), new BootSettings(), gameEntry: null));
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
            public UniTaskCompletionSource PendingUnload;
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
                return PendingUnload?.Task ?? UniTask.CompletedTask;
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

        [Test]
        public void MemoryPressureService_DisposeDuringUnloadDetachesPlatformAndBus()
        {
            var order = new List<string>();
            var bus = new EventBus();
            var assets = new OrderTrackingAssetService(order) { PendingUnload = new UniTaskCompletionSource() };
            using var mem = new MemoryPressureService(assets, bus);
            mem.Initialize();
            mem.Initialize();
            mem.SetGarbageCollector(() => order.Add("stale_gc"));
            var trim = mem.TrimMemoryAsync(1);
            mem.Dispose();
            assets.PendingUnload.TrySetResult();
            trim.GetAwaiter().GetResult();
            bus.Publish(new MemoryWarningEvent(1));
            mem.TrimMemoryAsync(1).GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { "unload_unused" }, order);
        }

        private sealed class DelayedPrefabAssetService : IAssetService
        {
            public int ReleaseCount;
            public readonly UniTaskCompletionSource<bool> Gate = new UniTaskCompletionSource<bool>();
            public GameObject Prefab;
            public bool IsInitialized => true;
            public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken) => UniTask.CompletedTask;
            public long GetDownloadBytes(params string[] tags) => 0;
            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default) => UniTask.FromResult(true);
            public async UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : UnityEngine.Object
            {
                await Gate.Task;
                return new AssetLease<T>(Prefab as T, Disposable.Create(() => ReleaseCount++));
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

        private sealed class ImplicitPresenter : Presenter<ViewBase> { }

        [UnityEngine.Scripting.Preserve]
        private sealed class PreservedDefault { }

        private sealed class MixedConstructors
        {
            [UnityEngine.Scripting.Preserve]
            public MixedConstructors() { }
            internal MixedConstructors(IEventBus bus) { }
        }

        private sealed class ExplicitInjection
        {
            [Inject]
            internal ExplicitInjection() { }
            public ExplicitInjection(IEventBus bus) { }
        }

        [Test]
        public void Il2CppDiValidator_AuditsTheSelectedConstructorIncludingImplicitDefaults()
        {
            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(ImplicitPresenter), out var reason));
            StringAssert.Contains(nameof(ImplicitPresenter), reason);
            Assert.IsTrue(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(PreservedDefault), out _, true));
            Assert.IsFalse(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(MixedConstructors), out _, true));
            Assert.IsTrue(MiniGameAssetValidator.AuditTypeForIl2CppDi(typeof(ExplicitInjection), out _, true));
        }

        [Test]
        public void Il2CppDiValidator_IncludesRuntimeAssembliesSharedWithEditor()
        {
            var enumerate = typeof(MiniGameAssetValidator).GetMethod("EnumerateProjectRuntimeTypes",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var types = new HashSet<Type>((IEnumerable<Type>)enumerate.Invoke(null, null));
            CollectionAssert.Contains(types, typeof(EventBus));
            CollectionAssert.DoesNotContain(types, typeof(MiniGameAssetValidator));
            CollectionAssert.DoesNotContain(types, typeof(ImplicitPresenter));
        }

        private sealed class FactoryOnlyService { }

        private sealed class SampleTestInstaller : IInstaller
        {
            public void Install(IContainerBuilder builder)
            {
                builder.Register(_ => new FactoryOnlyService(), Lifetime.Transient);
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
            CollectionAssert.DoesNotContain(registered, typeof(FactoryOnlyService));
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

        [Serializable]
        private sealed class DocumentationProfile
        {
            public string[] kits = null;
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
            // In-place creation keeps Docs and the skills, but removes every unselected kit.
            var modules = Path.Combine(repoRoot, "Assets/Template/Modules");
            var profile = Path.Combine(repoRoot, "game-profile.json");
            if (File.Exists(profile))
            {
                var kits = JsonUtility.FromJson<DocumentationProfile>(File.ReadAllText(profile)).kits;
                Assert.IsNotNull(kits, "Expected kits in game-profile.json");
                foreach (var kit in kits)
                    if (!Directory.Exists(Path.Combine(modules, kit))) errors.Add($"Missing selected kit '{kit}'");
            }
            else if (!Directory.Exists(modules)) errors.Add("Missing framework directory Assets/Template/Modules");
            ValidateBilingualReadmePairsInDirectory(modules, errors);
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
            if (Directory.Exists(modules))
                mdFilesToCheckLinks.AddRange(Directory.GetFiles(modules, "README*.md", SearchOption.AllDirectories));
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

        [Test]
        public void YooAssetService_BootDownloadFailsOnce_RetryReRunsDownloadAndSucceeds()
        {
            var prepareCalls = 0;
            var downloadCalls = 0;

            using var service = new YooAssetService(
                new AssetSettings { packageName = "TestPkg" },
                preparePackageOverride: (_, _) =>
                {
                    prepareCalls++;
                    return UniTask.FromResult("1.0.0");
                },
                bootDownloadOverride: (_, _) =>
                {
                    downloadCalls++;
                    return UniTask.FromResult(downloadCalls >= 2);
                });

            // Attempt 1: package prepares, boot download fails -> IsInitialized must remain false.
            Assert.Throws<InvalidOperationException>(() =>
                service.InitializeAsync(null, CancellationToken.None).GetAwaiter().GetResult());
            Assert.AreEqual(1, prepareCalls);
            Assert.AreEqual(1, downloadCalls);
            Assert.IsTrue(service.IsPackageReady);
            Assert.IsFalse(service.IsInitialized);

            // Attempt 2 (retry): skips already-ready package prep, re-runs boot download, and succeeds.
            service.InitializeAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.AreEqual(1, prepareCalls);
            Assert.AreEqual(2, downloadCalls);
            Assert.IsTrue(service.IsInitialized);

            // Attempt 3: idempotent once fully initialized.
            service.InitializeAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            Assert.AreEqual(2, downloadCalls);
        }

        private sealed class ReactiveScoreSaveModel : SaveableModel<SampleDto>, IDisposable
        {
            private readonly ReactiveProperty<int> _score = new ReactiveProperty<int>(0);
            public override string SaveKey => "test.reactive_score";
            public override SaveResetPolicy ResetPolicy => SaveResetPolicy.ResetProgress;
            public ReadOnlyReactiveProperty<int> Score => _score;

            public void SetScore(int value)
            {
                _score.Value = value;
                MarkDirty();
            }

            protected override void OnLoaded() => _score.Value = Data.score;
            protected override void OnBeforeSave() => Data.score = _score.CurrentValue;
            public void Dispose() => _score.Dispose();
        }

        [Test]
        public void SaveService_ResetProgress_ResetsInMemoryModelsAndDoesNotRewriteOnDispose()
        {
            var storage = new MemoryKeyValueStorage();
            var serializer = new JsonUtilitySerializer();
            var bus = new EventBus();

            var session = new TestPlayerSession();
            using (var model = new ReactiveScoreSaveModel())
            using (var save = new SaveService(storage, serializer, bus, new SaveSettings { autoSaveInterval = 0f }, storage, session))
            {
                save.Register(model);
                save.LoadAll();

                // Mutate -> Save
                model.SetScore(999);
                save.SaveDirty();
                Assert.IsNotNull(save.CommittedSnapshot);
                Assert.AreEqual(999, model.Score.CurrentValue);

                var epoch = save.CommittedSnapshot.epoch;
                var result = save.ResetProgress(session.Current.Scope, epoch);
                Assert.AreEqual(SaveCommitStatus.Committed, result.Status);
                Assert.AreEqual(epoch + 1, save.CommittedSnapshot.epoch);
                Assert.IsFalse(storage.HasKey(model.SaveKey));
                Assert.IsFalse(storage.HasKey($"{model.SaveKey}.bak"));
                Assert.AreEqual(0, model.Score.CurrentValue);
                Assert.IsFalse(model.IsDirty);

                // SaveDirty / Dispose must NOT re-persist deleted data
                save.SaveDirty();
                Assert.IsFalse(storage.HasKey(model.SaveKey));
            }

            // Restart from the reset snapshot without recreating the legacy key.
            Assert.IsFalse(storage.HasKey("test.reactive_score"));
            using var restartedModel = new ReactiveScoreSaveModel();
            using var restartedSave = new SaveService(storage, serializer, bus, new SaveSettings { autoSaveInterval = 0f }, storage, new TestPlayerSession());
            restartedSave.Register(restartedModel);
            restartedSave.LoadAll();
            Assert.AreEqual(0, restartedModel.Score.CurrentValue);
        }

        private sealed class DeferredTickableState : IState, ITickableState
        {
            public UniTaskCompletionSource EnterGate = new UniTaskCompletionSource();
            public int TickCount;
            public int ExitCount;

            public UniTask EnterAsync(CancellationToken cancellationToken)
                => EnterGate.Task.AttachExternalCancellation(cancellationToken);

            public void Tick(float deltaTime) => TickCount++;

            public UniTask ExitAsync(CancellationToken cancellationToken)
            {
                ExitCount++;
                return UniTask.CompletedTask;
            }
        }

        [Test]
        public void GameStateMachine_DoesNotTickOrNotifyBeforeEnterCompletes_AndClearsOnEnterFailure()
        {
            var failingState = new DeferredTickableState();
            var healthyState = new DeferredTickableState();
            var useHealthy = false;
            var registry = new GameStateRegistry();
            registry.Register<DeferredTickableState>(() => useHealthy ? healthyState : failingState);

            var notified = new List<IExitableState>();
            using var fsm = new GameStateMachine(registry);
            fsm.StateChanged += s => notified.Add(s);

            // 1. Start entering failingState (blocked on EnterGate)
            var failTask = fsm.ChangeStateAsync<DeferredTickableState>();
            fsm.Tick();
            fsm.Tick();
            Assert.AreEqual(0, failingState.TickCount, "State must not Tick while EnterAsync is still in flight.");
            Assert.IsNull(fsm.Current);
            Assert.AreEqual(0, notified.Count);

            // 2. Fail EnterAsync -> Tick must remain inactive and Current must remain null
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, "InvalidOperationException: enter boom");
            failingState.EnterGate.TrySetException(new InvalidOperationException("enter boom"));
            var ex = Assert.Throws<InvalidOperationException>(() => failTask.GetAwaiter().GetResult());
            Assert.AreEqual("enter boom", ex.Message);
            Assert.AreEqual(1, failingState.ExitCount, "Failed Enter must clean up partial acquisition.");
            fsm.Tick();
            Assert.AreEqual(0, failingState.TickCount);
            Assert.IsNull(fsm.Current);
            Assert.AreEqual(0, notified.Count);

            // 3. Switch to healthyState and succeed -> Tick & StateChanged activate only after EnterAsync completes
            useHealthy = true;
            var okTask = fsm.ChangeStateAsync<DeferredTickableState>();
            fsm.Tick();
            Assert.AreEqual(0, healthyState.TickCount);
            healthyState.EnterGate.TrySetResult();
            okTask.GetAwaiter().GetResult();

            Assert.AreSame(healthyState, fsm.Current);
            Assert.AreEqual(1, notified.Count);
            Assert.AreSame(healthyState, notified[0]);
            fsm.Tick();
            Assert.AreEqual(1, healthyState.TickCount);
        }

        private sealed class FakeUIAssetService : IAssetService
        {
            private readonly Func<Transform, GameObject> _factory;
            public FakeUIAssetService(Func<Transform, GameObject> factory) => _factory = factory;
            public bool IsInitialized => true;
            public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken) => UniTask.CompletedTask;
            public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : UnityEngine.Object
                => throw new NotSupportedException();
            public UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
                => UniTask.FromResult(_factory(parent));
            public bool IsLocationValid(string location) => true;
            public long GetDownloadBytes(params string[] tags) => 0;
            public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default)
                => UniTask.FromResult(true);
            public UniTask UnloadUnusedAsync() => UniTask.CompletedTask;
        }

        private sealed class FaultInjectableView : ViewBase
        {
        }

        private sealed class FaultInjectableTransition : MonoBehaviour, IViewTransition
        {
            public bool FailShow;
            public UniTaskCompletionSource HideGate;

            public UniTask PlayShowAsync(CanvasGroup group, RectTransform target, CancellationToken cancellationToken)
            {
                if (FailShow) throw new InvalidOperationException("show failed");
                return UniTask.CompletedTask;
            }

            public UniTask PlayHideAsync(CanvasGroup group, RectTransform target, CancellationToken cancellationToken)
            {
                return HideGate != null
                    ? HideGate.Task.AttachExternalCancellation(cancellationToken)
                    : UniTask.CompletedTask;
            }
        }

        private sealed class TestCachedPresenter : Presenter<FaultInjectableView>
        {
            private readonly ReactiveProperty<int> _source;
            public int ObservedEvents;
            public int CloseCalls;
            public CancellationToken LastOpenToken;

            [UnityEngine.Scripting.Preserve]
            public TestCachedPresenter(ReactiveProperty<int> source) => _source = source;

            protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
            {
                LastOpenToken = OpenToken;
                _source.Skip(1).Subscribe(_ => ObservedEvents++).AddTo(OpenBindings);
                return UniTask.CompletedTask;
            }

            protected override UniTask OnCloseAsync(CancellationToken cancellationToken)
            {
                CloseCalls++;
                return UniTask.CompletedTask;
            }
        }

        [Test]
        public void UIService_CancelDuringHideOrOpenFailure_AlwaysCleansUpPresenterAndView()
        {
            var root = UIRoot.Create(new UISettings());
            using var source = new ReactiveProperty<int>(0);
            FaultInjectableView createdView = null;
            FaultInjectableTransition createdTransition = null;

            try
            {
                var assets = new FakeUIAssetService(parent =>
                {
                    var go = new GameObject("TestWindow", typeof(RectTransform), typeof(CanvasGroup));
                    go.transform.SetParent(parent, false);
                    createdTransition = go.AddComponent<FaultInjectableTransition>();
                    createdView = go.AddComponent<FaultInjectableView>();
                    return go;
                });

                var registry = new UIRegistry();
                registry.Register<TestCachedPresenter>(
                    new UIWindowConfig("UI/TestCached", UILayer.Popup) { CacheOnClose = true },
                    () => new TestCachedPresenter(source));

                using var ui = new UIService(assets, registry, root);

                // Scenario A: Open cached window, then cancel HideAsync mid-transition
                var presenter = ui.OpenAsync<TestCachedPresenter>().GetAwaiter().GetResult();
                Assert.IsTrue(ui.IsOpen<TestCachedPresenter>());
                Assert.IsTrue(createdView.IsVisible);
                var firstOpenToken = presenter.LastOpenToken;

                source.Value = 1;
                Assert.AreEqual(1, presenter.ObservedEvents);

                createdTransition.HideGate = new UniTaskCompletionSource();
                using var cancelCts = new CancellationTokenSource();
                var closeTask = ui.CloseAsync<TestCachedPresenter>(cancelCts.Token);
                cancelCts.Cancel();

                Assert.Throws<OperationCanceledException>(() => closeTask.GetAwaiter().GetResult());
                Assert.IsFalse(ui.IsOpen<TestCachedPresenter>());
                Assert.IsFalse(createdView.IsVisible, "View must be hidden even when HideAsync is canceled.");
                Assert.IsTrue(firstOpenToken.IsCancellationRequested, "Presenter OpenToken must be canceled.");
                Assert.AreEqual(1, presenter.CloseCalls, "Presenter.CloseAsync must still run when HideAsync is canceled.");

                // Subscriptions must be cleared (no leak while closed)
                source.Value = 2;
                Assert.AreEqual(1, presenter.ObservedEvents);

                // Re-opening cached window must NOT duplicate subscriptions
                createdTransition.HideGate = null;
                ui.OpenAsync<TestCachedPresenter>().GetAwaiter().GetResult();
                source.Value = 3;
                Assert.AreEqual(2, presenter.ObservedEvents);

                ui.CloseAsync<TestCachedPresenter>().GetAwaiter().GetResult();

                // A delayed render captured by the previous opening must never update the next one.
                for (var i = 0; i < 100; i++)
                {
                    var stale = presenter.LastOpenToken;
                    void FinishRender() { if (!stale.IsCancellationRequested) createdView.gameObject.name = "stale"; }
                    Assert.AreSame(presenter, ui.OpenAsync<TestCachedPresenter>().GetAwaiter().GetResult());
                    FinishRender();
                    Assert.AreNotEqual("stale", createdView.gameObject.name);
                    Assert.IsTrue(stale.IsCancellationRequested);
                    Assert.IsFalse(presenter.LastOpenToken.IsCancellationRequested);
                    source.Value++;
                    Assert.AreEqual(i + 3, presenter.ObservedEvents);
                    ui.CloseAsync<TestCachedPresenter>().GetAwaiter().GetResult();
                    source.Value++;
                    Assert.AreEqual(i + 3, presenter.ObservedEvents);
                }
                Assert.AreEqual(102, presenter.CloseCalls);

                // Scenario B: OpenAsync fails during View.ShowAsync -> full rollback of View & Presenter
                createdTransition.FailShow = true;
                Assert.Throws<InvalidOperationException>(() => ui.OpenAsync<TestCachedPresenter>().GetAwaiter().GetResult());
                Assert.IsFalse(ui.IsOpen<TestCachedPresenter>());
                Assert.IsFalse(createdView.IsVisible);
                Assert.IsTrue(presenter.LastOpenToken.IsCancellationRequested);

                source.Value = 4;
                Assert.AreEqual(102, presenter.ObservedEvents);
            }
            finally
            {
                root.Dispose();
                if (root != null) UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void BootPipeline_RetriesYooAssetBootStep_WhenFirstDownloadFails()
        {
            var prepareCalls = 0;
            var downloadCalls = 0;
            var entryStarted = false;

            using var assets = new YooAssetService(
                new AssetSettings { packageName = "TestPkg" },
                preparePackageOverride: (_, _) =>
                {
                    prepareCalls++;
                    return UniTask.FromResult("2.0.0");
                },
                bootDownloadOverride: (_, _) =>
                {
                    downloadCalls++;
                    return UniTask.FromResult(downloadCalls >= 2);
                });

            var bus = new EventBus();
            var settings = ScriptableObject.CreateInstance<FrameworkSettings>();
            try
            {
                settings.maxStepRetries = 2;
                settings.retryDelaySeconds = 0f;

                var bootStep = new AssetsBootStep(assets);
                var platform = new AppPlatformService(new MemoryKeyValueStorage(), settings.platform);
                var entry = new RecordingGameEntry(() => entryStarted = true);
                var pipeline = new BootPipeline(new IBootStep[] { bootStep }, bus, new BootSettings(settings.maxStepRetries, settings.retryDelaySeconds), entry);

                pipeline.StartAsync(CancellationToken.None).GetAwaiter().GetResult();

                Assert.IsTrue(entryStarted, "IGameEntry should start after AssetsBootStep succeeds on retry.");
                Assert.IsTrue(assets.IsInitialized);
                Assert.AreEqual(1, prepareCalls);
                Assert.AreEqual(2, downloadCalls);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void ReleaseMockPolicy_FailsClosedByDefault_AllowsAdOnlyBuilds_AndBlocksWhenRequired()
        {
            // 1. Runtime fail-closed behavior in Release builds (never grants free IAP)
            var failClosedSettings = new PlatformSettings
            {
                releaseIapPolicy = ReleaseMockPolicy.FailClosedInRelease,
                releaseAdsPolicy = ReleaseMockPolicy.FailClosedInRelease,
                mockAdDelaySeconds = 0f,
            };
            var mockIap = new MockIapService(failClosedSettings) { ReleaseBuildOverride = true };
            Assert.IsFalse(mockIap.IsSupported);
            var blockedPurchase = mockIap.PurchaseAsync("remove_ads").GetAwaiter().GetResult();
            Assert.IsFalse(blockedPurchase.Success);
            Assert.AreEqual("mock_iap_disabled_in_release", blockedPurchase.Error);

            var mockAds = new MockAdProvider(failClosedSettings) { ReleaseBuildOverride = true };
            Assert.IsFalse(mockAds.IsRewardedReady("default"));
            Assert.AreEqual(AdResult.NotReady, mockAds.ShowRewardedAsync("default", CancellationToken.None).GetAwaiter().GetResult());

            // 2. Explicit AllowMockInRelease opt-in works for internal QA builds
            var allowMockSettings = new PlatformSettings
            {
                releaseIapPolicy = ReleaseMockPolicy.AllowMockInRelease,
                releaseAdsPolicy = ReleaseMockPolicy.AllowMockInRelease,
                mockAdDelaySeconds = 0f,
            };
            var qaIap = new MockIapService(allowMockSettings) { ReleaseBuildOverride = true };
            Assert.IsTrue(qaIap.IsSupported);
            Assert.IsTrue(qaIap.PurchaseAsync("remove_ads").GetAwaiter().GetResult().Success);

            // 3. Explicit NullIapService for IAA-only games
            var nullIap = new NullIapService();
            Assert.IsFalse(nullIap.IsSupported);
            Assert.IsFalse(nullIap.PurchaseAsync("remove_ads").GetAwaiter().GetResult().Success);

            // 4. Build-time guardrail: ad-only gameplay test (production ads + FailClosed IAP) passes Release with 0 errors
            var fwSettings = ScriptableObject.CreateInstance<FrameworkSettings>();
            try
            {
                fwSettings.platform.releaseAdsPolicy = ReleaseMockPolicy.RequireProductionAdapter;
                fwSettings.platform.releaseIapPolicy = ReleaseMockPolicy.FailClosedInRelease;

                var errors = new List<string>();
                var warnings = new List<string>();
                MiniGameAssetValidator.AuditReleaseMonetizationPolicy(
                    fwSettings,
                    isReleaseBuild: true,
                    hasProductionAdProvider: true,
                    hasProductionIapService: false,
                    errors,
                    warnings,
                    "Assets/Settings/AdOnlyTest.asset");
                Assert.IsEmpty(errors, "Ad-only gameplay validation build must not be blocked when releaseIapPolicy is FailClosedInRelease.");

                // 5. Commercial IAP gate: RequireProductionAdapter blocks Release when no real IAP adapter exists
                fwSettings.platform.releaseIapPolicy = ReleaseMockPolicy.RequireProductionAdapter;
                errors.Clear();
                warnings.Clear();
                MiniGameAssetValidator.AuditReleaseMonetizationPolicy(
                    fwSettings,
                    isReleaseBuild: true,
                    hasProductionAdProvider: true,
                    hasProductionIapService: false,
                    errors,
                    warnings,
                    "Assets/Settings/Commercial.asset");
                Assert.AreEqual(1, errors.Count);
                StringAssert.Contains("Release IAP Gate", errors[0]);

                // Dev build only warns instead of blocking
                errors.Clear();
                warnings.Clear();
                MiniGameAssetValidator.AuditReleaseMonetizationPolicy(
                    fwSettings,
                    isReleaseBuild: false,
                    hasProductionAdProvider: true,
                    hasProductionIapService: false,
                    errors,
                    warnings,
                    "Assets/Settings/Commercial.asset");
                Assert.IsEmpty(errors);
                Assert.AreEqual(1, warnings.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(fwSettings);
            }
        }

        private sealed class RecordingGameEntry : IGameEntry
        {
            private readonly Action _onStart;
            public RecordingGameEntry(Action onStart) => _onStart = onStart;
            public UniTask OnBootCompletedAsync(CancellationToken cancellationToken)
            {
                _onStart?.Invoke();
                return UniTask.CompletedTask;
            }
        }

        private sealed class DummyPoolable : IPoolable
        {
            public int Spawns;
            public int Despawns;
            public void OnSpawned() => Spawns++;
            public void OnDespawned() => Despawns++;
        }

        private sealed class MemoryKeyValueStorage : IKeyValueStorage, ISaveSnapshotStore
        {
            public int Limit = 850 * 1024;
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(Limit, true, true);
            public string Read(string key) => HasKey(key) ? GetString(key) : null;
            public SaveCommitStatus Write(string key, string value) { SetString(key, value); Flush(); return SaveCommitStatus.Committed; }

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
