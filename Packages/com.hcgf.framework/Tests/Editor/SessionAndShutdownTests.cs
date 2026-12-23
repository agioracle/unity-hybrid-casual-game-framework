using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.FSM;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Session;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class SessionAndShutdownTests
    {
        [Test]
        public void GuestIdentityPersistsAndIsIsolatedByGameAndPlatform()
        {
            var store = new Storage();
            var first = NewSession(store); first.InitializeLocal();
            var second = NewSession(store); second.InitializeLocal();
            Assert.AreEqual(first.Current.Scope, second.Current.Scope);
            var other = new PlayerSession(store, new SessionSettings("game", "douyin")); other.InitializeLocal();
            Assert.AreNotEqual(first.Current.Scope, other.Current.Scope);
            Assert.IsFalse(first.Current.IsAuthenticated);
            Assert.AreNotEqual(new SaveScope("a", "bc", "d").StorageId, new SaveScope("ab", "c", "d").StorageId);
        }
        [Test]
        public void FailedIdentityFlushDoesNotPublishReadyOrGenerateAnotherOwner()
        {
            var store = new Storage { FailFlush = true };
            var session = NewSession(store);
            Assert.Throws<InvalidOperationException>(session.InitializeLocal);
            Assert.AreEqual(PlayerSessionState.RecoveryRequired, session.Current.State);
            var identity = new List<string>(store.Values.Values)[0];
            store.FailFlush = false; session.InitializeLocal();
            Assert.AreEqual("guest:" + identity, session.Current.Scope.OwnerId);
        }
        [Test]
        public void CorruptIdentityDoesNotBecomeNewPlayer()
        {
            var store = new Storage(); var first = NewSession(store); first.InitializeLocal();
            var key = new List<string>(store.Values.Keys)[0]; store.Values[key] = "";
            Assert.Throws<InvalidOperationException>(NewSession(store).InitializeLocal);
            Assert.AreEqual("", store.Values[key]);
        }
        [Test]
        public void TransitionFencesOldCallbacksAndCannotReinitializeAroundRecovery()
        {
            var session = NewSession(new Storage()); session.InitializeLocal(); var before = session.Current;
            var ticket = session.BeginTransition();
            Assert.IsFalse(session.IsCurrent(before));
            session.CompleteTransition(ticket, new SaveScope("game", "wechat", "account:one"), true);
            Assert.IsTrue(session.Current.IsAuthenticated);
            Assert.Throws<InvalidOperationException>(() => session.CompleteTransition(ticket, before.Scope, false));
            var next = session.BeginTransition(); session.RequireRecovery(next);
            Assert.Throws<InvalidOperationException>(session.InitializeLocal);
            Assert.AreEqual(PlayerSessionState.RecoveryRequired, session.Current.State);
        }
        [Test]
        public void ShutdownFreezesTransitionsAndPreservesIdentityUntilConsumersDrain()
        {
            var builder = new ContainerBuilder();
            new HCGF.Core.CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(new Storage());
            new SessionInstaller(new SessionSettings("game", "wechat")).Install(builder);
            var gate = new UniTaskCompletionSource();
            builder.Register(_ => new ShutdownStep("consumer", 1001, () => { }, () => gate.Task), Lifetime.Transient);
            using var root = builder.Build();
            var session = root.Resolve<PlayerSession>();
            session.InitializeLocal();
            var owner = session.Current;
            var task = root.Resolve<IShutdownCoordinator>().ShutdownAsync();
            Assert.IsTrue(session.IsCurrent(owner));
            Assert.Throws<InvalidOperationException>(() => session.BeginTransition());
            gate.TrySetResult();
            task.GetAwaiter().GetResult();
            Assert.IsFalse(session.IsCurrent(owner));
            Assert.AreEqual(PlayerSessionState.Stopped, session.Current.State);
        }

        [Test]
        public void ShutdownStopsAllBeforeDrainingInDependencyOrderAndRetriesFailure()
        {
            var trace = new List<string>(); var fail = true;
            var shutdown = new ShutdownCoordinator(new[] {
                new ShutdownStep("assets", 0, () => trace.Add("stop assets"), () => { trace.Add("drain assets"); return UniTask.CompletedTask; }),
                new ShutdownStep("ui", 1, () => trace.Add("stop ui"), () => { trace.Add("drain ui"); if (fail) throw new InvalidOperationException("pending"); return UniTask.CompletedTask; }) });
            Assert.Throws<InvalidOperationException>(() => shutdown.ShutdownAsync().GetAwaiter().GetResult());
            CollectionAssert.AreEqual(new[] { "stop ui", "stop assets", "drain ui" }, trace);
            Assert.IsFalse(shutdown.IsComplete);
            fail = false; shutdown.ShutdownAsync().GetAwaiter().GetResult();
            Assert.IsTrue(shutdown.IsComplete);
            CollectionAssert.AreEqual(new[] { "stop ui", "stop assets", "drain ui", "drain ui", "drain assets" }, trace);
        }
        [Test]
        public void FailedAsyncDrainCanRetryFromAwaitingContinuation()
        {
            var gate = new UniTaskCompletionSource();
            var trace = new List<string>();
            var attempts = 0;
            var shutdown = new ShutdownCoordinator(new[] {
                new ShutdownStep("storage", 1, () => trace.Add("stop storage"),
                    () => { trace.Add("release storage"); return UniTask.CompletedTask; }),
                new ShutdownStep("writer", 2, () => trace.Add("stop writer"),
                    () => { trace.Add("flush"); return ++attempts == 1 ? gate.Task : UniTask.CompletedTask; })
            });
            async UniTask Retry()
            {
                try { await shutdown.ShutdownAsync(); }
                catch (InvalidOperationException) { await shutdown.ShutdownAsync(); }
            }
            var wait = Retry();
            gate.TrySetException(new InvalidOperationException("retry"));
            wait.GetAwaiter().GetResult();
            shutdown.ShutdownAsync().GetAwaiter().GetResult();
            Assert.IsTrue(shutdown.IsComplete);
            CollectionAssert.AreEqual(new[] { "stop writer", "stop storage", "flush", "flush", "release storage" }, trace);
        }

        [Test]
        public void CancellingShutdownWaitDoesNotCancelOwnedDrain()
        {
            var pending = new UniTaskCompletionSource(); var count = 0;
            var shutdown = new ShutdownCoordinator(new[] { new ShutdownStep("pending", 0, () => { }, () => { count++; return pending.Task; }) });
            using var cts = new CancellationTokenSource();
            var first = shutdown.ShutdownAsync(cts.Token); var second = shutdown.ShutdownAsync();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => first.GetAwaiter().GetResult());
            Assert.IsFalse(shutdown.IsComplete); Assert.AreEqual(1, count);
            pending.TrySetResult(); second.GetAwaiter().GetResult(); Assert.IsTrue(shutdown.IsComplete);
        }
        [Test]
        public void ShutdownRejectsDuplicateIds()
        {
            var step = new ShutdownStep("same", 0, () => { }, () => UniTask.CompletedTask);
            Assert.Throws<InvalidOperationException>(() => new ShutdownCoordinator(new[] { step, step }));
        }
        [Test]
        public void FsmDrainExitsActiveStateExactlyOnceAndRejectsNewNavigation()
        {
            var registry = new GameStateRegistry(); var state = new State(); registry.Register(() => state);
            using var fsm = new GameStateMachine(registry);
            fsm.ChangeStateAsync<State>().GetAwaiter().GetResult();
            fsm.DrainAsync().GetAwaiter().GetResult(); fsm.DrainAsync().GetAwaiter().GetResult();
            Assert.AreEqual(1, state.Exits); Assert.IsNull(fsm.Current);
            Assert.Throws<ObjectDisposedException>(() => fsm.ChangeStateAsync<State>());
        }
        [Test]
        public void EmptyDefaultForMissingKeyCreatesIdentityButPresentEmptyKeyDoesNot()
        {
            var store = new Storage { MissingDefaultIsEmpty = true };
            var session = NewSession(store); session.InitializeLocal(); Assert.IsTrue(session.Current.IsReady);
            var key = new List<string>(store.Values.Keys)[0]; store.Values[key] = "";
            Assert.Throws<InvalidOperationException>(() => NewSession(store).InitializeLocal());
        }
        [Test]
        public void UnconfirmedHostWriteCannotPublishReady()
        {
            var host = new IdentityStore(); var session = new PlayerSession(new Storage(), new SessionSettings("game", "wechat"), host);
            Assert.Throws<InvalidOperationException>(session.InitializeLocal);
            var original = host.Value;
            Assert.IsFalse(session.Current.IsReady);
            host.Confirm = true; session.InitializeLocal();
            Assert.AreEqual("guest:" + original, session.Current.Scope.OwnerId);
        }
        private sealed class IdentityStore : ISaveSnapshotStore
        {
            public bool Confirm;
            public string Value;
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(1000, true, true);
            public string Read(string key) => Value;
            public SaveCommitStatus Write(string key, string value) { Value = value; return Confirm ? SaveCommitStatus.Committed : SaveCommitStatus.Indeterminate; }
        }
        [Test]
        public void Session_ChangingToConfirmedStorage_PreservesExistingGuestOwner()
        {
            var legacy = new Storage(); var original = NewSession(legacy); original.InitializeLocal();
            var store = new IdentityStore { Confirm = true };
            var upgraded = new PlayerSession(legacy, new SessionSettings("game", "wechat"), store);
            upgraded.InitializeLocal();
            Assert.AreEqual(original.Current.Scope, upgraded.Current.Scope);
            Assert.IsNotNull(store.Value);
        }
        [Test]
        public void SessionInstallerWorksWithoutOptionalSnapshotStore()
        {
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IKeyValueStorage>(new Storage());
            new SessionInstaller(new SessionSettings("game", "local")).Install(builder);
            using var container = builder.Build();
            container.Resolve<PlayerSession>().InitializeLocal();
            Assert.IsTrue(container.Resolve<IPlayerSession>().Current.IsReady);
        }
        private static PlayerSession NewSession(Storage storage) => new PlayerSession(storage, new SessionSettings("game", "wechat"));
        private sealed class State : IState
        {
            public int Exits;
            public UniTask EnterAsync(CancellationToken ct) => UniTask.CompletedTask;
            public UniTask ExitAsync(CancellationToken ct) { Exits++; return UniTask.CompletedTask; }
        }
        private sealed class Storage : IKeyValueStorage
        {
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
            public bool FailFlush;
            public bool MissingDefaultIsEmpty;
            public bool HasKey(string key) => Values.ContainsKey(key);
            public string GetString(string key, string fallback = null) => Values.TryGetValue(key, out var value) ? value : MissingDefaultIsEmpty ? "" : fallback;
            public void SetString(string key, string value) => Values[key] = value;
            public int GetInt(string key, int fallback = 0) => int.TryParse(GetString(key), out var value) ? value : fallback;
            public void SetInt(string key, int value) => SetString(key, value.ToString());
            public void Delete(string key) => Values.Remove(key);
            public void Flush() { if (FailFlush) throw new InvalidOperationException("flush failed"); }
        }
    }
}
