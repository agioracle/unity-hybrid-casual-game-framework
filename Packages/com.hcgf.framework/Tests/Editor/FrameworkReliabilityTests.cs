using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Core.FSM;
using HCGF.Core.Pooling;
using HCGF.UI;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace HCGF.Tests
{
    public sealed partial class FrameworkEditModeTests
    {
        private sealed class ControlledScene : ISceneOperation
        {
            public readonly UniTaskCompletionSource Loaded = new UniTaskCompletionSource();
            public bool IsValid { get; private set; } = true;
            public bool FailUnload;
            public int Unloads;
            public UniTask CompleteAsync(IProgress<float> progress) => Loaded.Task;
            public UniTask UnloadAsync()
            {
                Unloads++;
                if (FailUnload) throw new InvalidOperationException("unload failed");
                IsValid = false;
                return UniTask.CompletedTask;
            }
        }

        [Test]
        public void Scene_CanceledAdditiveRetainsFailedUnloadForRetry()
        {
            var handle = new ControlledScene { FailUnload = true };
            var scenes = new YooSceneService((_, __) => handle, () => UniTask.CompletedTask);
            using var canceled = new CancellationTokenSource();
            var load = scenes.LoadSceneAsync("level", UnityEngine.SceneManagement.LoadSceneMode.Additive, cancellationToken: canceled.Token);
            canceled.Cancel();
            Assert.AreEqual(0, handle.Unloads, "Must finish loading before attempting cleanup.");
            handle.Loaded.TrySetResult();
            Assert.Throws<AggregateException>(() => load.GetAwaiter().GetResult());
            Assert.AreEqual(1, handle.Unloads);
            Assert.IsTrue(handle.IsValid);
            handle.FailUnload = false;
            scenes.UnloadSceneAsync("level").GetAwaiter().GetResult();
            Assert.AreEqual(2, handle.Unloads);
            Assert.IsFalse(handle.IsValid);
            scenes.ShutdownAsync().GetAwaiter().GetResult();
        }

        [Test]
        public void Scene_SingleLateCancellationReportsActualCompletion_ShutdownDrainsLoad()
        {
            var handle = new ControlledScene();
            var scenes = new YooSceneService((_, __) => handle, () => UniTask.CompletedTask);
            using var canceled = new CancellationTokenSource();
            var load = scenes.LoadSceneAsync("level", cancellationToken: canceled.Token);
            canceled.Cancel();
            var shutdown = scenes.ShutdownAsync();
            Assert.AreEqual(0, handle.Unloads);
            Assert.Throws<ObjectDisposedException>(() => scenes.LoadSceneAsync("next"));
            handle.Loaded.TrySetResult();
            load.GetAwaiter().GetResult();
            shutdown.GetAwaiter().GetResult();
            Assert.AreEqual(1, handle.Unloads);
        }

        [Test]
        public void Scene_SerializesTopologyAndRejectsDuplicateWithoutReplacingHandle()
        {
            var handle = new ControlledScene();
            int starts = 0;
            var scenes = new YooSceneService((_, __) => { starts++; return handle; }, () => UniTask.CompletedTask);
            var first = scenes.LoadSceneAsync("level", UnityEngine.SceneManagement.LoadSceneMode.Additive);
            var duplicate = scenes.LoadSceneAsync("level", UnityEngine.SceneManagement.LoadSceneMode.Additive);
            Assert.AreEqual(1, starts);
            handle.Loaded.TrySetResult();
            first.GetAwaiter().GetResult();
            Assert.Throws<InvalidOperationException>(() => duplicate.GetAwaiter().GetResult());
            Assert.AreEqual(1, starts);
            handle.FailUnload = true;
            Assert.Throws<AggregateException>(() => scenes.ShutdownAsync().GetAwaiter().GetResult());
            handle.FailUnload = false;
            scenes.ShutdownAsync().GetAwaiter().GetResult();
            Assert.AreEqual(2, handle.Unloads);
        }

        private sealed class LifecycleProbeState : IState
        {
            public Func<UniTask> Enter = () => UniTask.CompletedTask;
            public Func<UniTask> Exit = () => UniTask.CompletedTask;
            public UniTask EnterAsync(CancellationToken ct) => Enter();
            public UniTask ExitAsync(CancellationToken ct) => Exit();
        }

        [Test]
        public void FSM_DirectLifecycleNavigationRejected_DeferredNavigationWorks()
        {
            var registry = new GameStateRegistry();
            var probe = new LifecycleProbeState();
            var log = new System.Collections.Generic.List<string>();
            registry.Register(() => probe);
            registry.Register(() => new StateB(log));
            using var fsm = new GameStateMachine(registry);
            probe.Enter = () =>
            {
                Assert.Throws<InvalidOperationException>(() => fsm.ChangeStateAsync<StateB>());
                fsm.DeferStateChange<StateB>();
                return UniTask.CompletedTask;
            };
            fsm.ChangeStateAsync<LifecycleProbeState>().GetAwaiter().GetResult();
            Assert.IsInstanceOf<StateB>(fsm.Current);
            CollectionAssert.AreEqual(new[] { "EnterB" }, log);
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator FSM_CleanupTimeoutRetainsLateTaskAndBlocksNavigation()
            => UniTask.ToCoroutine(async () =>
            {
                var registry = new GameStateRegistry();
                var exit = new UniTaskCompletionSource();
                registry.Register(() => new LifecycleProbeState { Exit = () => exit.Task });
                registry.Register(() => new StateB(new System.Collections.Generic.List<string>()));
                using var fsm = new GameStateMachine(registry, 0.02f);
                await fsm.ChangeStateAsync<LifecycleProbeState>();
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("TimeoutException: State cleanup exceeded"));
                var change = fsm.ChangeStateAsync<StateB>();
                await UniTask.Delay(100, DelayType.Realtime);
                Assert.Throws<TimeoutException>(() => change.GetAwaiter().GetResult());
                Assert.IsTrue(fsm.IsFaulted);
                Assert.IsTrue(fsm.HasPendingCleanup);
                Assert.Throws<InvalidOperationException>(() => fsm.ChangeStateAsync<StateB>());
                var drain = fsm.WaitForPendingCleanupAsync();
                exit.TrySetResult();
                await drain;
                Assert.IsFalse(fsm.HasPendingCleanup);
                Assert.IsTrue(fsm.IsFaulted, "A late success cannot silently resume a faulted machine.");
                Assert.IsNull(fsm.Current);
            });

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator FSM_IndirectSelfWaitTimesOutWithoutBlockingExternalQueueForever()
            => UniTask.ToCoroutine(async () =>
            {
                var registry = new GameStateRegistry(); var probe = new LifecycleProbeState(); var exits = 0;
                registry.Register(() => probe); registry.Register(() => new StateB(new System.Collections.Generic.List<string>()));
                using var fsm = new GameStateMachine(registry, 1f, 0.02f);
                probe.Enter = async () => { await UniTask.Yield(); await fsm.ChangeStateAsync<StateB>(); };
                probe.Exit = () => { exits++; return UniTask.CompletedTask; };
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("TimeoutException: State entry exceeded"));
                var transition = fsm.ChangeStateAsync<LifecycleProbeState>();
                await UniTask.Delay(100, DelayType.Realtime);
                Assert.Throws<TimeoutException>(() => transition.GetAwaiter().GetResult());
                await fsm.WaitForPendingCleanupAsync();
                Assert.IsTrue(fsm.IsFaulted); Assert.IsNull(fsm.Current); Assert.AreEqual(1, exits);
                Assert.Throws<InvalidOperationException>(() => fsm.ChangeStateAsync<StateB>());
            });

        [Test]
        public void ValuePool_RejectsForeignDoubleAndStaleReturns()
        {
            var pool = new Pool<object>(() => new object());
            var other = new Pool<object>(() => new object());
            var first = pool.Rent();
            Assert.Throws<InvalidOperationException>(() => other.Release(first.Item));
            Assert.IsTrue(first.TryReturn());
            Assert.IsFalse(first.TryReturn());
            var second = pool.Rent();
            Assert.AreSame(first.Item, second.Item);
            Assert.IsFalse(first.TryReturn());
            Assert.AreEqual(0, pool.CountInactive);
            Assert.IsTrue(second.TryReturn());
            Assert.Throws<InvalidOperationException>(() => pool.Release(second.Item));
            Assert.AreEqual(1, pool.CountInactive);
        }

        [Test]
        public void ValuePool_RejectsDuplicateFactoryAndDropsFailedReturn()
        {
            var singleton = new object();
            var duplicate = new Pool<object>(() => singleton);
            duplicate.Get();
            Assert.Throws<InvalidOperationException>(() => duplicate.Get());
            var pool = new Pool<object>(() => new object(), onRelease: _ => throw new InvalidOperationException("release"));
            var rental = pool.Rent();
            Assert.Throws<InvalidOperationException>(() => rental.TryReturn());
            Assert.AreEqual(0, pool.CountInactive);
            Assert.IsFalse(rental.TryReturn());
        }

        private sealed class ExternalRentalOwner : IGameObjectRentalOwner
        {
            public GameObject Instance; public ulong Generation; public int Returns; public bool Active;
            public bool TryReturn(GameObject instance, ulong generation)
            {
                if (!ReferenceEquals(instance, Instance) || !Active || generation != Generation) return false;
                Active = false; Returns++; return true;
            }
        }
        [Test]
        public void CustomPoolCanIssueRentalWithoutConcretePool_AndLeaseUseAfterDisposeIsDiagnosed()
        {
            var instance = new GameObject("ExternalRental");
            try
            {
                var owner = new ExternalRentalOwner { Instance = instance, Generation = 1, Active = true };
                var first = new GameObjectRental(owner, instance, 1); var copy = first;
                Assert.IsTrue(first.TryReturn()); Assert.IsFalse(copy.TryReturn());
                owner.Generation = 2; owner.Active = true;
                Assert.IsFalse(copy.TryReturn()); Assert.IsTrue(owner.Active);
                var second = new GameObjectRental(owner, instance, 2); Assert.IsTrue(second.TryReturn()); Assert.AreEqual(2, owner.Returns);
                var released = 0; var lease = new AssetLease<GameObject>(instance, Disposable.Create(() => released++));
                Assert.AreSame(instance, lease.Asset); lease.Dispose(); lease.Dispose(); Assert.AreEqual(1, released);
                Assert.Throws<ObjectDisposedException>(() => { var ignored = lease.Asset; });
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void GameObjectRental_OldCompletionCannotReturnNewRental()
        {
            var prefab = new GameObject("RentalPrefab");
            var assets = new DelayedPrefabAssetService { Prefab = prefab };
            assets.Gate.TrySetResult(true);
            using var pool = new GameObjectPool(assets);
            try
            {
                var first = pool.RentAsync("rental", Vector3.zero, Quaternion.identity).GetAwaiter().GetResult();
                var timers = new HCGF.Core.TimerService();
                var expired = timers.Schedule(1f, () => Assert.Fail("Previous run timer fired"));
                timers.Cancel(expired);
                Assert.IsTrue(first.TryReturn());
                Assert.IsTrue(pool.TryRent("rental", Vector3.zero, Quaternion.identity, null, out var second));
                Assert.AreSame(first.Instance, second.Instance);
                var ticks = 0;
                timers.Schedule(1f, () => ticks++);
                timers.Cancel(expired);
                timers.Step(1f, 1f);
                Assert.AreEqual(1, ticks);
                Assert.IsFalse(first.TryReturn());
                Assert.IsTrue(second.Instance.activeSelf);
                Assert.Throws<InvalidOperationException>(() => pool.Clear("rental"));
                Assert.IsTrue(second.TryReturn());
                Assert.IsFalse(second.TryReturn());
                pool.Clear("rental");
                Assert.AreEqual(1, assets.ReleaseCount);
            }
            finally { UnityEngine.Object.DestroyImmediate(prefab); }
        }

        [Test]
        public void FSM_MissingTargetKeepsCurrent_AndDuplicateRegistrationFails()
        {
            var log = new System.Collections.Generic.List<string>();
            var registry = new GameStateRegistry();
            registry.Register(() => new StateA(log));
            Assert.Throws<InvalidOperationException>(() => registry.Register(() => new StateA(log)));
            using var fsm = new GameStateMachine(registry);
            fsm.ChangeStateAsync<StateA>().GetAwaiter().GetResult();
            var current = fsm.Current;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("KeyNotFoundException: State StateB"));
            Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => fsm.ChangeStateAsync<StateB>().GetAwaiter().GetResult());
            Assert.AreSame(current, fsm.Current);
            CollectionAssert.AreEqual(new[] { "EnterA" }, log);
            fsm.Dispose();
            fsm.Dispose();
            Assert.Throws<ObjectDisposedException>(() => fsm.ChangeStateAsync<StateA>());
        }

        private sealed class FailedCleanupState : IState
        {
            public readonly UniTaskCompletionSource Gate = new UniTaskCompletionSource();
            public CancellationToken CleanupToken;
            public UniTask EnterAsync(CancellationToken ct) => Gate.Task.AttachExternalCancellation(ct);
            public UniTask ExitAsync(CancellationToken ct)
            {
                CleanupToken = ct;
                throw new InvalidOperationException("cleanup failed");
            }
        }

        [Test]
        public void FSM_CanceledEnterCleansWithIndependentToken_AndFailedCleanupBlocksNavigation()
        {
            var state = new FailedCleanupState();
            var registry = new GameStateRegistry();
            registry.Register(() => state);
            using var fsm = new GameStateMachine(registry);
            using var canceled = new CancellationTokenSource();
            var entering = fsm.ChangeStateAsync<FailedCleanupState>(canceled.Token);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("OperationCanceledException:"));
            canceled.Cancel();
            Assert.Throws<AggregateException>(() => entering.GetAwaiter().GetResult());
            Assert.IsFalse(state.CleanupToken.IsCancellationRequested);
            Assert.IsTrue(fsm.IsFaulted);
            Assert.IsNull(fsm.Current);
            Assert.Throws<InvalidOperationException>(() => fsm.ChangeStateAsync<FailedCleanupState>());
        }

        [Test]
        public void Pool_DisposeDuringLoad_CancelsWaitersAndReleasesLateLease()
        {
            var prefab = new GameObject("LatePoolPrefab");
            var assets = new DelayedPrefabAssetService { Prefab = prefab };
            var pool = new GameObjectPool(assets);
            try
            {
                var pending = pool.SpawnAsync("late", Vector3.zero, Quaternion.identity);
                pool.Dispose();
                Assert.Throws<OperationCanceledException>(() => pending.GetAwaiter().GetResult());
                assets.Gate.TrySetResult(true);
                Assert.AreEqual(1, assets.ReleaseCount);
                Assert.Throws<ObjectDisposedException>(() => pool.TrySpawn("late", Vector3.zero, Quaternion.identity, null, out _));
                pool.Dispose();
                Assert.AreEqual(1, assets.ReleaseCount);
            }
            finally { pool.Dispose(); UnityEngine.Object.DestroyImmediate(prefab); }
        }

        [Test]
        public void Pool_ClearDuringLoad_DiscardsLateResultWithoutPreventingFutureLoads()
        {
            var prefab = new GameObject("ClearedPoolPrefab");
            var assets = new DelayedPrefabAssetService { Prefab = prefab };
            using var pool = new GameObjectPool(assets);
            try
            {
                var old = pool.SpawnAsync("same", Vector3.zero, Quaternion.identity);
                pool.Clear("same");
                var current = pool.SpawnAsync("same", Vector3.zero, Quaternion.identity);
                assets.Gate.TrySetResult(true);
                Assert.Throws<OperationCanceledException>(() => old.GetAwaiter().GetResult());
                var instance = current.GetAwaiter().GetResult();
                Assert.AreEqual(1, assets.ReleaseCount, "Only obsolete load is released.");
                pool.Despawn(instance);
                pool.Clear("same");
                Assert.AreEqual(2, assets.ReleaseCount);
            }
            finally { UnityEngine.Object.DestroyImmediate(prefab); }
        }

        [Test]
        public void Pool_RejectsForeignReturnAndActiveClear_AndDestroysOwnedInstancesOnDispose()
        {
            var prefab = new GameObject("OwnedPoolPrefab");
            var assets = new DelayedPrefabAssetService { Prefab = prefab };
            assets.Gate.TrySetResult(true);
            using var first = new GameObjectPool(assets);
            using var second = new GameObjectPool(assets);
            try
            {
                var instance = first.SpawnAsync("same", Vector3.zero, Quaternion.identity).GetAwaiter().GetResult();
                second.PrewarmAsync("same", 2).GetAwaiter().GetResult();
                Assert.Throws<InvalidOperationException>(() => second.Despawn(instance));
                Assert.IsTrue(instance != null);
                Assert.Throws<InvalidOperationException>(() => first.Clear("same"));
                Assert.AreEqual(0, assets.ReleaseCount);
                first.Dispose();
                Assert.IsTrue(instance == null);
                Assert.AreEqual(1, assets.ReleaseCount);
                second.Clear("same");
                Assert.AreEqual(2, assets.ReleaseCount, "Never-activated prewarm objects must release their lease too.");
            }
            finally { UnityEngine.Object.DestroyImmediate(prefab); }
        }

        private sealed class FailingBindPresenter : Presenter<FaultInjectableView>
        {
            public bool WasDisposed;
            protected override void OnBind() => throw new InvalidOperationException("bind failed");
            public override void Dispose() { WasDisposed = true; base.Dispose(); }
        }

        [Test]
        public void UI_FailedBindDisposesPresenterAndInstance_DisposedServiceRejectsLoading()
        {
            var root = UIRoot.Create(new UISettings());
            GameObject created = null;
            var presenter = new FailingBindPresenter();
            try
            {
                var assets = new FakeUIAssetService(parent =>
                {
                    created = new GameObject("FailedBind", typeof(RectTransform), typeof(CanvasGroup));
                    created.AddComponent<FaultInjectableView>();
                    return created;
                });
                var registry = new UIRegistry();
                registry.Register<FailingBindPresenter>(new UIWindowConfig("test", UILayer.Popup), () => presenter);
                using var ui = new UIService(assets, registry, root);
                Assert.Throws<InvalidOperationException>(() => ui.OpenAsync<FailingBindPresenter>().GetAwaiter().GetResult());
                Assert.IsTrue(presenter.WasDisposed);
                Assert.IsTrue(created == null);
                ui.Dispose();
                Assert.Throws<ObjectDisposedException>(() => ui.PreloadAsync<FailingBindPresenter>().GetAwaiter().GetResult());
            }
            finally { root.Dispose(); if (root != null) UnityEngine.Object.DestroyImmediate(root.gameObject); }
        }

        [Test]
        public void UI_BeginCloseCancelsOpenScopeBeforeHideCompletes()
        {
            var root = UIRoot.Create(new UISettings());
            using var source = new ReactiveProperty<int>(0);
            FaultInjectableTransition transition = null;
            try
            {
                var assets = new FakeUIAssetService(parent =>
                {
                    var go = new GameObject("Closing", typeof(RectTransform), typeof(CanvasGroup));
                    transition = go.AddComponent<FaultInjectableTransition>();
                    go.AddComponent<FaultInjectableView>();
                    return go;
                });
                var registry = new UIRegistry();
                registry.Register<TestCachedPresenter>(new UIWindowConfig("test", UILayer.Popup), () => new TestCachedPresenter(source));
                using var ui = new UIService(assets, registry, root);
                var presenter = ui.OpenAsync<TestCachedPresenter>().GetAwaiter().GetResult();
                transition.HideGate = new UniTaskCompletionSource();
                var closing = ui.CloseAsync<TestCachedPresenter>();
                Assert.IsTrue(presenter.LastOpenToken.IsCancellationRequested);
                source.Value++;
                Assert.AreEqual(0, presenter.ObservedEvents);
                Assert.IsFalse(closing.Status.IsCompleted());
                transition.HideGate.TrySetResult();
                closing.GetAwaiter().GetResult();
                Assert.AreEqual(1, presenter.CloseCalls);
            }
            finally { root.Dispose(); if (root != null) UnityEngine.Object.DestroyImmediate(root.gameObject); }
        }
    }
}
