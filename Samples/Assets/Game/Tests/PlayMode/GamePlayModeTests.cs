using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Bootstrap;
using Game.Core;
using Game.Core.Configs;
using Game.Features.HeroUpgrade;
using Game.Features.Home;
using Game.Features.LiveOps;
using Game.Features.Progression;
using Game.Features.Result;
using Game.Features.Settings;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Audio;
using HCGF.Assets;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Config;
using HCGF.Core.FSM;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer;

namespace Game.Tests.PlayMode
{
    /// <summary>
    /// End-to-end PlayMode regression test booting <c>Assets/Game/Scenes/Boot.unity</c> and exercising:
    /// BootPipeline -> Config/Localization -> Home -> Shop -> Upgrade/Quest -> Gameplay (Pool + Undo) -> Result -> Home.
    /// </summary>
    public sealed class GamePlayModeTests : IsolatedGameTest
    {
#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator Sandbox_RestoresOnePurchaseAndSyncsWithoutChangingOfflineGame() => UniTask.ToCoroutine(async () =>
        {
            for (var pass = 0; pass < 2; pass++)
            {
                UnityEditor.SessionState.SetBool("HCGF.Showcase.Sandbox", true);
                var scope = await BootStarterAsync();
                var root = scope.Container;
                var account = root.Resolve<HCGF.Cloud.AccountSessionCoordinator>();
                var context = account.CaptureRequest();
                var purchases = root.Resolve<HCGF.Purchases.PurchaseService>();
                if (pass == 0)
                    Assert.IsTrue((await root.Resolve<IShopService>().TryPurchaseOfferAsync("remove_ads")).Succeeded);
                purchases.AcceptNewPurchases = false;
                Assert.IsTrue((await purchases.RecoverAsync()).Succeeded);
                var model = root.Resolve<MonetizationModel>();
                Assert.IsTrue(model.HasNoAds.CurrentValue);
                Assert.AreEqual(1, model.TotalPurchases);
                var sync = await root.Resolve<HCGF.Cloud.ICloudSaveCoordinator>().SyncAsync(context);
                Assert.AreEqual(HCGF.Cloud.CloudSyncStatus.Synchronized, sync.Status);
                await scope.ShutdownAsync();
                Object.Destroy(scope.gameObject);
                await UniTask.Yield();
            }
            var offline = await BootStarterAsync();
            Assert.IsFalse(offline.Container.Resolve<MonetizationModel>().HasNoAds.CurrentValue);
        });

#endif

        [UnityTest]
        public IEnumerator Audio_OnlyAllocatesVoicesOnPlaybackAndReleasesThem() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            var audio = new AudioService(root.Resolve<IAssetService>(), Storage, root.Resolve<IEventBus>());
            var initial = Object.FindObjectsOfType<AudioSource>().Length;
            try
            {
                audio.Initialize();
                audio.SfxEnabled = true;
                audio.StopMusic();
                await audio.PreloadSfxAsync("Audio/Sfx/reward");
                Assert.AreEqual(initial, Object.FindObjectsOfType<AudioSource>().Length);
                audio.PlaySfx("Audio/Sfx/reward");
                var playing = Object.FindObjectsOfType<AudioSource>().Length;
                Assert.Greater(playing, initial);
                audio.ReleaseSfxCache();
                await audio.PreloadSfxAsync("Audio/Sfx/reward");
                audio.PlaySfx("Audio/Sfx/reward");
                Assert.AreEqual(playing, Object.FindObjectsOfType<AudioSource>().Length);
            }
            finally { await audio.DrainAsync(); }
            Assert.AreEqual(initial, Object.FindObjectsOfType<AudioSource>().Length);
        });

        [UnityTest]
        public IEnumerator Home_RestartRestoresBalanceAndReleasesRuntimeAssets() => UniTask.ToCoroutine(async () =>
        {
            var first = await BootStarterAsync();
            var root = first.Container;
            var view = Object.FindObjectOfType<HomeView>();
            Assert.IsNotNull(view);
            var assets = root.Resolve<IAssetService>();
            var balance = root.Resolve<InventoryModel>();
            var expected = balance.Get(ItemIds.Coin) + 17;
            root.Resolve<IEconomyService>().Grant(ItemIds.Coin, 17, "restart_probe");
            Assert.AreEqual(expected, balance.Get(ItemIds.Coin));
            AudioClip clip;
            using (var lease = await assets.LoadAsync<AudioClip>("Audio/Sfx/reward"))
                clip = lease.Asset;
            Assert.IsTrue(clip != null);
            await first.ShutdownAsync();
            Object.Destroy(first.gameObject);
            await UniTask.NextFrame();
            Assert.IsFalse(assets.IsInitialized);
            Assert.IsTrue(clip == null);
            Assert.IsTrue(view == null);
            var second = await BootStarterAsync();
            Assert.AreEqual(expected, second.Container.Resolve<InventoryModel>().Get(ItemIds.Coin));
        });

        [UnityTest, Timeout(900000)]
        public IEnumerator IdleLobbyAndWindowCycles()
        {
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var root = Object.FindObjectOfType<GameLifetimeScope>().Container;
            var ui = root.Resolve<IUIService>();
            var deadline = Time.realtimeSinceStartup + 8f;
            while (!ui.IsOpen<HomePresenter>() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(ui.IsOpen<HomePresenter>());
            var soak = System.Environment.GetEnvironmentVariable("HCGF_SOAK") == "1";
            var duration = soak ? 600f : 1f;
            var firstFrame = Time.frameCount;
            var previousFrame = firstFrame;
            var collections = System.GC.CollectionCount(0);
            var peak = 0f;
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var writes = Storage.Writes.Count;
            var nextReport = 60;
            while (elapsed.Elapsed.TotalSeconds < duration)
            {
                yield return null;
                if (Time.frameCount == previousFrame) Assert.Fail("Test runner stopped advancing frames");
                previousFrame = Time.frameCount;
                peak = Mathf.Max(peak, Time.unscaledDeltaTime);
                if (elapsed.Elapsed.TotalSeconds < nextReport) continue;
                HCGF.Core.Log.Info("LobbyTest", $"seconds={nextReport} frames={Time.frameCount - firstFrame} writes={Storage.Writes.Count - writes}");
                nextReport += 60;
            }
            TestContext.WriteLine($"lobby seconds={duration} frames={Time.frameCount - firstFrame} max_ms={peak * 1000:F2} gc0={System.GC.CollectionCount(0) - collections} writes={Storage.Writes.Count - writes}");
            Assert.IsTrue(ui.IsOpen<HomePresenter>());
            var cycles = soak || System.Environment.GetEnvironmentVariable("HCGF_WINDOW_STRESS") == "1" ? 100 : 3;
            SettingsPopupPresenter cached = null;
            var memory = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < cycles; i++)
            {
                var open = ui.OpenAsync<SettingsPopupPresenter>();
                while (!open.Status.IsCompleted()) yield return null;
                var presenter = open.GetAwaiter().GetResult();
                if (i == 0) cached = presenter;
                Assert.AreSame(cached, presenter);
                Assert.IsTrue(ui.IsOpen<SettingsPopupPresenter>());
                var close = ui.CloseAsync<SettingsPopupPresenter>();
                while (!close.Status.IsCompleted()) yield return null;
                close.GetAwaiter().GetResult();
                yield return null;
                Assert.IsFalse(ui.IsOpen<SettingsPopupPresenter>());
                Assert.IsFalse(((IPresenter)cached).View.IsVisible);
                // Serialized prefabs are project assets. Only the cached instance lives in the scene.
                Assert.AreEqual(1, Object.FindObjectsOfType<SettingsPopupView>(true).Length);
                var shop = ui.OpenAsync<ShopPopupPresenter>();
                while (!shop.Status.IsCompleted()) yield return null;
                shop.GetAwaiter().GetResult();
                var closeShop = ui.CloseAsync<ShopPopupPresenter>();
                while (!closeShop.Status.IsCompleted()) yield return null;
                closeShop.GetAwaiter().GetResult();
                yield return null;
                yield return null;
                Assert.AreEqual(0, Object.FindObjectsOfType<ShopPopupView>(true).Length);
                if ((i + 1) % 25 == 0) HCGF.Core.Log.Info("LobbyTest", $"windowCycles={i + 1}");
            }
            TestContext.WriteLine($"windowCycles={cycles} monoUsedDelta={UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - memory}");
            Assert.IsTrue(ui.IsOpen<HomePresenter>());
        }

        [UnityTest]
        public IEnumerator StartLevel_RecoversOriginalDebitBeforeEnteringGameplay()
        {
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var root = Object.FindObjectOfType<GameLifetimeScope>().Container;
            var ui = root.Resolve<IUIService>();
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!ui.IsOpen<HomePresenter>() && Time.realtimeSinceStartup < deadline) yield return null;
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Energy);
            var play = Object.FindObjectOfType<HomeView>().PlayButton;
            Storage.Status = SaveCommitStatus.Indeterminate;
            play.onClick.Invoke();
            play.onClick.Invoke();
            Assert.IsTrue(root.Resolve<ISaveService>().RecoveryRequired);
            root.Resolve<IEventBus>().Publish(new LocalSaveRecoveredEvent("unrelated"));
            Assert.AreEqual(before, wallet.Get(ItemIds.Energy));
            Assert.IsTrue(ui.IsOpen<HomePresenter>());
            Storage.Status = SaveCommitStatus.Committed;
            while (!ui.IsOpen<GameplayHudPresenter>() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(ui.IsOpen<GameplayHudPresenter>());
            Assert.AreEqual(before - 5, wallet.Get(ItemIds.Energy));
        }

        private sealed class CountingProvider : IAdProvider
        {
            public int Shows;
            public UniTask InitializeAsync(CancellationToken ct) => UniTask.CompletedTask;
            public bool IsRewardedReady(string placement) => true;
            public bool IsInterstitialReady(string placement) => false;
            public UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken ct)
            { Shows++; return UniTask.FromResult(AdResult.Rewarded); }
            public UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken ct) => UniTask.FromResult(AdResult.NotReady);
            public void ShowBanner(string placement) { }
            public void HideBanner() { }
        }


        private static async UniTask<GameLifetimeScope> BootStarterAsync()
        {
            await SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var scope = Object.FindObjectOfType<GameLifetimeScope>();
            var fsm = scope.Container.Resolve<IGameStateMachine>();
            var end = Time.realtimeSinceStartup + 10f;
            while (!(fsm.Current is HomeState) && Time.realtimeSinceStartup < end) await UniTask.Yield();
            Assert.IsInstanceOf<HomeState>(fsm.Current);
            return scope;
        }

        [UnityTest]
        public IEnumerator Starter_ShopMatchesQuote() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            root.Resolve<IEconomyService>().Grant(ItemIds.Gem, 20, "shop_test");
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Gem);
            var offer = root.Resolve<IConfigService>().Get<ShopConfigTable>().FindById("coin_pack_small");
            Assert.GreaterOrEqual(offer.costAmount, 0);
            await root.Resolve<IUIService>().OpenAsync<ShopPopupPresenter>();
            var buy = Object.FindObjectOfType<ShopPopupView>().CoinPackButton;
            var label = buy.GetComponentInChildren<UnityEngine.UI.Text>().text;
            buy.onClick.Invoke();
            await UniTask.NextFrame();
            var charged = before - wallet.Get(ItemIds.Gem);
            Assert.AreEqual(offer.costAmount, charged);
            StringAssert.Contains(charged.ToString(), label, $"Displayed [{label}], actual cost {charged}, gems {before}->{wallet.Get(ItemIds.Gem)}");
        });

        [UnityTest]
        public IEnumerator Starter_NoDeadIapButton() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            await root.Resolve<IUIService>().OpenAsync<ShopPopupPresenter>();
            var button = Object.FindObjectOfType<ShopPopupView>().NoAdsButton;
            var result = await root.Resolve<IShopService>().TryPurchaseOfferAsync("remove_ads");
            Assert.AreEqual(HCGF.Core.OperationStatus.Unavailable, result.Status);
            Assert.IsFalse(button.gameObject.activeInHierarchy && button.interactable, "Remove Ads enabled, service: " + result.Status + " / " + result.Reason);
        });

        [UnityTest]
        public IEnumerator Starter_CloseOldShop() => UniTask.ToCoroutine(async () =>
        {
            var ui = (await BootStarterAsync()).Container.Resolve<IUIService>();
            var first = await ui.OpenAsync<ShopPopupPresenter>();
            await ui.CloseAsync(first);
            var second = await ui.OpenAsync<ShopPopupPresenter>();
            Assert.AreNotSame(first, second);
            Assert.IsTrue(ui.IsOpen<ShopPopupPresenter>());
            await ui.CloseAsync(first);
            Assert.IsTrue(ui.IsOpen<ShopPopupPresenter>(), "Closing a stale presenter dismissed the new shop.");
        });

        [UnityTest]
        public IEnumerator Starter_GameplayShutdown() => UniTask.ToCoroutine(async () =>
        {
            var scope = await BootStarterAsync();
            await scope.Container.Resolve<IGameFlowNavigator>().StartGameplayAsync();
            Assert.IsTrue(scope.Container.Resolve<IUIService>().IsOpen<GameplayHudPresenter>());
            await scope.ShutdownAsync();
            await scope.ShutdownAsync();
        });

        [UnityTest]
        public IEnumerator Starter_MissingHudDebit() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            var assets = root.Resolve<IAssetService>();
            const string key = "UI/GameplayHudView";
            var prefabs = (System.Collections.IDictionary)assets.GetType()
                .GetField("_prefabs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(assets);
            Assert.IsTrue(prefabs.Contains(key));
            var prefab = prefabs[key];
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Energy);

            var observed = false;
            void OnMessage(string msg, string trace, LogType type)
            {
                if ((msg + trace).Contains(key)) observed = true;
            }
            try
            {
                prefabs.Remove(key);
                Application.logMessageReceived += OnMessage;

                Object.FindObjectOfType<HomeView>().PlayButton.onClick.Invoke();
                var end = Time.realtimeSinceStartup + 5f;
                while (!observed && Time.realtimeSinceStartup < end)
                    await UniTask.NextFrame();
            }
            finally
            {
                Application.logMessageReceived -= OnMessage;

                prefabs[key] = prefab;
            }
            var after = wallet.Get(ItemIds.Energy);
            Assert.IsInstanceOf<HomeState>(root.Resolve<IGameStateMachine>().Current);
            Assert.IsTrue(observed, $"HUD fault should have reached the log, energy {before}->{after}");
            Assert.AreEqual(before, after, "An unavailable HUD must not cost energy.");
        });

        [UnityTest]
        public IEnumerator Starter_RemoteQuote() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Energy);
            var play = Object.FindObjectOfType<HomeView>().PlayButton;
            Assert.IsTrue(root.Resolve<IConfigService>().IsLoaded);
            Assert.IsFalse(root.Resolve<IRemoteConfigService>().IsFetched);
            root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string,string> { [GameRemoteKeys.LevelEnergyCost] = "8" });
            await UniTask.NextFrame();
            var label = play.GetComponentInChildren<UnityEngine.UI.Text>().text;
            play.onClick.Invoke();
            var deadline = Time.realtimeSinceStartup + 5f;
            while (!(root.Resolve<IGameStateMachine>().Current is GameplayState) && Time.realtimeSinceStartup < deadline) await UniTask.NextFrame();
            Assert.IsInstanceOf<GameplayState>(root.Resolve<IGameStateMachine>().Current);
            var paid = before - wallet.Get(ItemIds.Energy);
            StringAssert.Contains(paid.ToString(), label, $"Displayed [{label}], actual cost {paid} energy.");
        });

        private sealed class SlowShop : Presenter<ShopPopupView>
        {
            public readonly UniTaskCompletionSource Signal = new UniTaskCompletionSource();
            protected override UniTask OnOpenAsync(CancellationToken ct) => Signal.Task;
        }

        [UnityTest]
        public IEnumerator Starter_ConcurrentOpen() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            var registry = new UIRegistry();
            var presenter = new SlowShop();
            registry.Register<SlowShop>(new UIWindowConfig("UI/ShopPopupView", UILayer.Popup), () => presenter);
            using var ui = new UIService(root.Resolve<IAssetService>(), registry, root.Resolve<UIRoot>());
            var a = ui.OpenAsync<SlowShop>();
            var b = ui.OpenAsync<SlowShop>();
            var first = a.Status;
            var second = b.Status;
            presenter.Signal.TrySetException(new System.InvalidOperationException("first failed"));
            bool aFailed = false, bFailed = false;
            try { await a; } catch (System.InvalidOperationException) { aFailed = true; }
            try { await b; } catch (System.InvalidOperationException) { bFailed = true; }
            Assert.IsTrue(aFailed && bFailed, $"When suspended, caller 1={first}, 2={second}. After fault, failed 1={aFailed}, 2={bFailed}, open={ui.IsOpen<SlowShop>()}");
        });
        [UnityTest]
        public IEnumerator Starter_RewardSurvivesPresetShutdownAfterRejectedWrite()
        {
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var scope = Object.FindObjectOfType<GameLifetimeScope>();
            var root = scope.Container;
            var deadline = Time.realtimeSinceStartup + 12f;
            while (!(root.Resolve<IGameStateMachine>().Current is HomeState) && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsInstanceOf<HomeState>(root.Resolve<IGameStateMachine>().Current);
            var owner = root.Resolve<HCGF.Core.Identity.IPlayerSession>().Current.Scope;
            var before = root.Resolve<InventoryModel>().Get(ItemIds.Coin);
            var outcome = new LevelOutcomeArgs(true, 17, "preset-drain");
            var finish = root.Resolve<IProgressionService>().CompleteLevelAsync(outcome);
            while (!finish.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(finish.Status.IsCompleted());
            Assert.IsTrue(finish.GetAwaiter().GetResult().Succeeded);
            var rewards = root.Resolve<IResultRewardService>();
            var expected = before + outcome.BaseCoins * rewards.AdMultiplier;
            var writes = Storage.Writes.Count;
            Storage.Status = SaveCommitStatus.NotCommitted;
            var claim = rewards.ClaimAdAsync(outcome.OutcomeId);
            while (!claim.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(claim.Status.IsCompleted());
            Assert.AreEqual(HCGF.Core.OperationStatus.PendingRecovery, claim.GetAwaiter().GetResult().Status);
            Assert.Greater(Storage.Writes.Count, writes);
            Assert.IsFalse(rewards.HasAdReward(outcome.OutcomeId));
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(before + outcome.BaseCoins, root.Resolve<InventoryModel>().Get(ItemIds.Coin));

            // Storage recovers in the same frame, before the one-second background retry.
            Storage.Status = SaveCommitStatus.Committed;
            var stop = scope.ShutdownAsync();
            deadline = Time.realtimeSinceStartup + 12f;
            while (!stop.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(stop.Status.IsCompleted(), "Orderly shutdown did not finish.");
            stop.GetAwaiter().GetResult();
            if (scope != null) Object.Destroy(scope.gameObject);
            yield return null;

            // Read the next boot from IsolatedGameTest's same in-memory snapshot store.
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var next = Object.FindObjectOfType<GameLifetimeScope>().Container;
            deadline = Time.realtimeSinceStartup + 12f;
            while (!(next.Resolve<IGameStateMachine>().Current is HomeState) && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsInstanceOf<HomeState>(next.Resolve<IGameStateMachine>().Current);
            Assert.AreEqual(owner, next.Resolve<HCGF.Core.Identity.IPlayerSession>().Current.Scope);
            var actual = next.Resolve<InventoryModel>().Get(ItemIds.Coin);
            var marked = next.Resolve<IResultRewardService>().HasAdReward(outcome.OutcomeId);
            var count = next.Resolve<MonetizationModel>().RewardedAdsWatched.CurrentValue;
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(expected, actual,
                $"Completed shutdown after rejected ad write. Before={before}, base={outcome.BaseCoins}, marked={marked}, watched={count}, shows={provider.Shows}");
            Assert.IsTrue(marked);
            Assert.AreEqual(1, count);
        }

        [UnityTest]
        public IEnumerator RewardedAd_RecoversAfterLeavingResultWithoutAnotherClick()
        {
            // Isolated SDKs have no ad unit configured. Replace only the provider for this case.
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(builder => builder.RegisterInstance<IAdProvider>(provider));
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var root = Object.FindObjectOfType<GameLifetimeScope>().Container;
            var ui = root.Resolve<IUIService>();
            var deadline = Time.realtimeSinceStartup + 12f;
            while (!ui.IsOpen<HomePresenter>() && Time.realtimeSinceStartup < deadline) yield return null;
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Coin);
            var outcome = new LevelOutcomeArgs(true, 17, "closed-result");
            var nav = root.Resolve<IGameFlowNavigator>();
            var enter = nav.ShowResultAsync(outcome);
            while (!enter.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(enter.Status.IsCompleted());
            enter.GetAwaiter().GetResult();
            var rewards = root.Resolve<IResultRewardService>();
            var button = Object.FindObjectOfType<ResultPopupView>().ClaimX3AdButton;
            Assert.IsTrue(button.gameObject.activeInHierarchy);
            var writes = Storage.Writes.Count;
            Storage.Status = SaveCommitStatus.NotCommitted;
            button.onClick.Invoke();
            while (Storage.Writes.Count == writes && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.Greater(Storage.Writes.Count, writes);
            Assert.IsFalse(rewards.HasAdReward(outcome.OutcomeId));
            var home = nav.GoHomeAsync();
            while (!home.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(home.Status.IsCompleted());
            home.GetAwaiter().GetResult();
            Storage.Status = SaveCommitStatus.Committed;
            while (!rewards.HasAdReward(outcome.OutcomeId) && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(rewards.HasAdReward(outcome.OutcomeId));
            Assert.AreEqual(before + 17 * rewards.AdMultiplier, wallet.Get(ItemIds.Coin));
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(1, root.Resolve<MonetizationModel>().RewardedAdsWatched.CurrentValue);
            Assert.IsTrue(ui.IsOpen<HomePresenter>());
        }

        [UnityTest]
        public IEnumerator LevelResult_WaitsForOriginalCommit_WithoutReissuingRewards()
        {
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var root = Object.FindObjectOfType<GameLifetimeScope>().Container;
            var ui = root.Resolve<IUIService>();
            var deadline = Time.realtimeSinceStartup + 12f;
            while (!ui.IsOpen<HomePresenter>() && Time.realtimeSinceStartup < deadline) yield return null;
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Coin);
            Storage.Status = SaveCommitStatus.Indeterminate;
            var flow = root.Resolve<IGameFlowNavigator>().ShowResultAsync(new LevelOutcomeArgs(true, 17, "recovered-victory"));
            while (!root.Resolve<ISaveService>().RecoveryRequired && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(root.Resolve<ISaveService>().RecoveryRequired);
            Assert.AreEqual(before, wallet.Get(ItemIds.Coin));
            Assert.IsFalse(ui.IsOpen<ResultPopupPresenter>());
            Storage.Status = SaveCommitStatus.Committed;
            while (!flow.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(flow.Status.IsCompleted());
            flow.GetAwaiter().GetResult();
            Assert.IsTrue(ui.IsOpen<ResultPopupPresenter>());
            Assert.AreEqual(before + 17, wallet.Get(ItemIds.Coin));
        }

        [UnityTest]
        public IEnumerator LocalCommit_AmbiguousThenRejected_RetriesSameBytesAndPublishesOnce()
        {
            yield return SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var root = Object.FindObjectOfType<GameLifetimeScope>().Container;
            var save = root.Resolve<ISaveService>();
            var deadline = Time.realtimeSinceStartup + 8f;
            while (!(root.Resolve<IGameStateMachine>().Current is HomeState) && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsTrue(save.IsLoaded);
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Coin);
            var notices = 0;
            string confirmed = null;
            using var sub = root.Resolve<IEventBus>().Subscribe<LocalSaveRecoveredEvent>(e => { notices++; confirmed = e.CommitId; });
            var batch = save.BeginBatch();
            root.Resolve<IEconomyService>().PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 7) });
            Storage.Status = SaveCommitStatus.Indeterminate;
            var result = save.Commit(batch);
            Assert.AreEqual(SaveCommitStatus.Indeterminate, result.Status);
            var count = Storage.Writes.Count;
            Storage.Status = SaveCommitStatus.NotCommitted;
            deadline = Time.realtimeSinceStartup + 8f;
            while (Storage.Writes.Count == count && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreEqual(count + 1, Storage.Writes.Count);
            Assert.IsTrue(save.RecoveryRequired);
            Assert.AreEqual(before, wallet.Get(ItemIds.Coin));
            Assert.AreEqual(0, notices);
            Storage.Status = SaveCommitStatus.Committed;
            while (save.RecoveryRequired && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsFalse(save.RecoveryRequired);
            Assert.AreEqual(1, notices);
            Assert.AreEqual(result.CommitId, confirmed);
            Assert.AreEqual(Storage.Writes[count - 1], Storage.Writes[count]);
            Assert.AreEqual(Storage.Writes[count], Storage.Writes[count + 1]);
            Assert.AreEqual(before + 7, wallet.Get(ItemIds.Coin));
            Assert.DoesNotThrow(() => save.BeginBatch());
        }

        [UnityTest]
        public IEnumerator BootScene_EndToEnd_FullHybridCasualLoop()
        {
            var loadOp = SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "Boot.unity must be registered in Build Settings.");
            while (!loadOp.isDone) yield return null;

            GameLifetimeScope scope = null;
            for (var i = 0; i < 60 && scope == null; i++)
            {
                scope = Object.FindObjectOfType<GameLifetimeScope>();
                yield return null;
            }
            Assert.IsNotNull(scope, "GameLifetimeScope was not found in Boot.unity.");

            var resolver = scope.Container;
            var ui = resolver.Resolve<IUIService>();
            var fsm = resolver.Resolve<IGameStateMachine>();
            var configs = resolver.Resolve<IConfigService>();
            var loc = resolver.Resolve<ILocalizationService>();
            var economy = resolver.Resolve<IEconomyService>();
            var inventory = resolver.Resolve<InventoryModel>();
            var monetization = resolver.Resolve<MonetizationModel>();
            var progression = resolver.Resolve<ProgressionModel>();
            var redDots = resolver.Resolve<IRedDotService>();
            var hero = resolver.Resolve<HeroUpgradeModel>();
            var session = resolver.Resolve<CombatSession>();
            var navigator = resolver.Resolve<IGameFlowNavigator>();

            // Wait until BootPipeline finishes and HomeState enters completely
            var bootDeadline = Time.realtimeSinceStartup + 5f;
            while (!(fsm.Current is HomeState && ui.IsOpen<HomePresenter>()) && Time.realtimeSinceStartup < bootDeadline)
                yield return null;

            Assert.IsTrue(configs.IsLoaded, "IConfigService should be loaded by BootPipeline.");
            Assert.AreEqual(5, configs.Get<LevelConfigTable>().levels.Length);
            Assert.IsTrue(ui.IsOpen<HomePresenter>(), "HomePresenter should be open after BootPipeline.");
            Assert.IsInstanceOf<HomeState>(fsm.Current);

            // 1. Localization live switch + CJK font verification (DouyinSansBold)
            var homeView = Object.FindObjectOfType<HomeView>();
            Assert.IsNotNull(homeView);
            Assert.AreEqual(resolver.Resolve<ISidebarService>().IsSupported, homeView.SidebarButton.gameObject.activeSelf,
                "SidebarButton visibility must strictly follow ISidebarService.IsSupported.");
            Assert.IsNotNull(homeView.TitleText.font, "HomeView TitleText must have a Font assigned.");
            Assert.AreEqual("DouyinSansBold", homeView.TitleText.font.name, "Sample UI must uniformly use DouyinSansBold.");

            loc.SetLanguage("zh");
            Assert.AreEqual("史莱姆王", loc.Get("boss.slime"));
            StringAssert.Contains("第", homeView.TitleText.text);
            Assert.IsTrue(homeView.TitleText.font.HasCharacter('闯'), "DouyinSansBold must contain Chinese glyph '闯'.");
            Assert.IsTrue(homeView.TitleText.font.HasCharacter('商'), "DouyinSansBold must contain Chinese glyph '商'.");
            loc.SetLanguage("en");
            Assert.AreEqual("King Slime", loc.Get("boss.slime"));

            // 2. Open ShopPopupPresenter and purchase Coin Pack + NoAds
            var openShop = ui.OpenAsync<ShopPopupPresenter>();
            while (!openShop.Status.IsCompleted()) yield return null;
            Assert.IsTrue(ui.IsOpen<ShopPopupPresenter>());

            economy.Grant(ItemIds.Gem, 20, "test_seed");
            Assert.AreSame(resolver.Resolve<HCGF.Core.Identity.IPlayerSession>(), resolver.Resolve<HCGF.Core.Identity.IPlayerSessionController>(), "Preset must expose the coordinator SPI for optional account migration.");
            var shopService = resolver.Resolve<IShopService>();
            var buyCoins = shopService.TryPurchaseOfferAsync("coin_pack_small");
            while (!buyCoins.Status.IsCompleted()) yield return null;
            Assert.IsTrue(buyCoins.GetAwaiter().GetResult().Succeeded);

            var buyNoAds = shopService.TryPurchaseOfferAsync("remove_ads");
            while (!buyNoAds.Status.IsCompleted()) yield return null;
            Assert.AreEqual(HCGF.Core.OperationStatus.Unavailable, buyNoAds.GetAwaiter().GetResult().Status);
            Assert.IsFalse(monetization.HasNoAds.CurrentValue);
            // Explicit test fixture verifies reactive entitlement projection; this is not a store purchase.
            var entitlementBatch = resolver.Resolve<ISaveService>().BeginBatch();
            monetization.PrepareEntitlement(entitlementBatch, "remove_ads");
            Assert.AreEqual(HCGF.Core.Storage.SaveCommitStatus.Committed, resolver.Resolve<ISaveService>().Commit(entitlementBatch).Status);
            Assert.IsTrue(monetization.HasNoAds.CurrentValue);
            Assert.AreEqual(50, inventory.MaxEnergy, "Owning NoAds should dynamically raise MaxEnergy from 30 to 50.");

            var closeShop = ui.CloseAsync<ShopPopupPresenter>();
            while (!closeShop.Status.IsCompleted()) yield return null;
            Assert.IsFalse(ui.IsOpen<ShopPopupPresenter>());

            // 2b. SettingsPopup: audio/haptics toggles + LocalizedTextView auto-refresh
            var openSettings = navigator.OpenSettingsAsync();
            while (!openSettings.Status.IsCompleted()) yield return null;
            Assert.IsTrue(ui.IsOpen<SettingsPopupPresenter>());
            var settingsView = Object.FindObjectOfType<SettingsPopupView>();
            Assert.IsNotNull(settingsView);
            var audio = resolver.Resolve<IAudioService>();
            var haptics = resolver.Resolve<IHapticsService>();
            var initialMusic = audio.MusicEnabled;
            settingsView.MusicToggleButton.onClick.Invoke();
            Assert.AreEqual(!initialMusic, audio.MusicEnabled);
            settingsView.MusicToggleButton.onClick.Invoke();
            Assert.AreEqual(initialMusic, audio.MusicEnabled);
            var initialHaptics = haptics.Enabled;
            settingsView.HapticsToggleButton.onClick.Invoke();
            Assert.AreEqual(!initialHaptics, haptics.Enabled);
            settingsView.HapticsToggleButton.onClick.Invoke();

            loc.SetLanguage("zh");
            Assert.AreEqual("系统设置", settingsView.TitleLocalizedText.GetComponent<UnityEngine.UI.Text>().text);
            loc.SetLanguage("en");
            Assert.AreEqual("SETTINGS", settingsView.TitleLocalizedText.GetComponent<UnityEngine.UI.Text>().text);

            var closeSettings = ui.CloseAsync<SettingsPopupPresenter>();
            while (!closeSettings.Status.IsCompleted()) yield return null;
            Assert.IsFalse(ui.IsOpen<SettingsPopupPresenter>());

            // 2c. Parent Red-Dot aggregation (Lobby = DailyCheckIn + Quests) + IPopupQueue check-in modal
            Assert.GreaterOrEqual(redDots.GetCount(GameRedDots.LobbyRoot), 1);
            navigator.EnqueueLobbyPopups();
            var queueDeadline = Time.realtimeSinceStartup + 3f;
            while (!ui.IsOpen<CheckInPopupPresenter>() && Time.realtimeSinceStartup < queueDeadline)
                yield return null;
            Assert.IsTrue(ui.IsOpen<CheckInPopupPresenter>(), "IPopupQueue should open CheckInPopupPresenter first.");
            var checkInView = Object.FindObjectOfType<CheckInPopupView>();
            Assert.IsNotNull(checkInView);
            checkInView.ClaimButton.onClick.Invoke();
            var closeCheckIn = ui.CloseAsync<CheckInPopupPresenter>();
            while (!closeCheckIn.Status.IsCompleted()) yield return null;
            Assert.IsFalse(ui.IsOpen<CheckInPopupPresenter>());

            // 3. Upgrade Hero -> completes spend_coins quest -> quest & parent Lobby red dots light up, DailyCheckIn stays hidden
            var dailyBadge = homeView.DailyBonusButton.transform.Find("DailyCheckInRedDot")?.gameObject;
            var questBadge = homeView.QuestButton.transform.Find("QuestRedDot")?.gameObject;
            var lobbyBadge = homeView.TitleText.transform.Find("LobbyRedDot")?.gameObject;
            Assert.IsNotNull(dailyBadge);
            Assert.IsNotNull(questBadge);
            Assert.IsNotNull(lobbyBadge);
            Assert.IsFalse(dailyBadge.activeSelf, "DailyCheckInRedDot should be hidden after check-in is claimed.");
            Assert.IsFalse(questBadge.activeSelf, "QuestRedDot should be hidden when no quests are claimable.");
            Assert.IsFalse(lobbyBadge.activeSelf, "LobbyRedDot parent aggregate should be hidden when all children are 0.");

            Assert.IsTrue(new HeroUpgradeService(hero, economy, resolver.Resolve<ISaveService>(), resolver.Resolve<IQuestService>()).TryUpgrade());
            Assert.AreEqual(0, redDots.GetCount(GameRedDots.DailyCheckIn));
            Assert.AreEqual(1, redDots.GetCount(GameRedDots.Quests));
            Assert.AreEqual(1, redDots.GetCount(GameRedDots.LobbyRoot));
            Assert.IsFalse(dailyBadge.activeSelf, "DailyCheckInRedDot must NOT light up when only a quest completes.");
            Assert.IsTrue(questBadge.activeSelf, "QuestRedDot should show when a quest becomes claimable.");
            Assert.IsTrue(lobbyBadge.activeSelf, "LobbyRedDot parent should bubble up count=1 from Quests.");
            Assert.IsTrue(resolver.Resolve<GameLiveOpsCoordinator>().TryClaimQuest("spend_coins"));
            Assert.AreEqual(0, redDots.GetCount(GameRedDots.Quests));
            Assert.AreEqual(0, redDots.GetCount(GameRedDots.LobbyRoot));
            Assert.IsFalse(questBadge.activeSelf, "QuestRedDot should hide after claiming all quests.");
            Assert.IsFalse(lobbyBadge.activeSelf, "LobbyRedDot parent should hide when all child red dots are 0.");

            // 4. Enter GameplayState -> verify config-driven level + pooled floating damage + undo/redo + skill CD + pause + victory
            var startGameplay = navigator.StartGameplayAsync();
            while (!startGameplay.Status.IsCompleted()) yield return null;
            Assert.IsInstanceOf<GameplayState>(fsm.Current);
            Assert.IsTrue(ui.IsOpen<GameplayHudPresenter>());
            var levelHp = resolver.Resolve<IConfigService>().Get<LevelConfigTable>().GetLevel(session.Level).bossHp;
            Assert.AreEqual(levelHp, session.MaxBossHp);

            var hudView = Object.FindObjectOfType<GameplayHudView>();
            Assert.IsNotNull(hudView);

            // Tap attack once, verify boss HP drops, Undo restores it, and Redo re-applies it
            hudView.AttackButton.onClick.Invoke();
            Assert.AreEqual(levelHp - hero.AttackDamage, session.BossHp.CurrentValue);
            hudView.UndoButton.onClick.Invoke();
            Assert.AreEqual(levelHp, session.BossHp.CurrentValue);
            hudView.RedoButton.onClick.Invoke();
            Assert.AreEqual(levelHp - hero.AttackDamage, session.BossHp.CurrentValue);

            // Trigger 3x skill strike and verify ITimerService-driven cooldown starts
            hudView.SkillButton.onClick.Invoke();
            Assert.Greater(session.SkillCooldownRemaining.CurrentValue, 0f);

            // Open GameplayPausePopup and verify pause freezes session
            hudView.PauseButton.onClick.Invoke();
            var pauseDeadline = Time.realtimeSinceStartup + 3f;
            while (!ui.IsOpen<GameplayPausePopupPresenter>() && Time.realtimeSinceStartup < pauseDeadline)
                yield return null;
            Assert.IsTrue(ui.IsOpen<GameplayPausePopupPresenter>());
            Assert.IsTrue(session.IsPaused.CurrentValue);
            var closePause = ui.CloseAsync<GameplayPausePopupPresenter>();
            while (!closePause.Status.IsCompleted()) yield return null;
            Assert.IsFalse(session.IsPaused.CurrentValue);

            // Defeat boss by tapping until HP == 0
            while (session.BossHp.CurrentValue > 0)
                hudView.AttackButton.onClick.Invoke();

            // Wait for GameplayState.Tick to transition into ResultState and complete EnterAsync (including popup show transition)
            var resultDeadline = Time.realtimeSinceStartup + 5f;
            while (!(fsm.Current is ResultState && ui.IsOpen<ResultPopupPresenter>()) && Time.realtimeSinceStartup < resultDeadline)
                yield return null;

            Assert.IsInstanceOf<ResultState>(fsm.Current);
            Assert.IsTrue(ui.IsOpen<ResultPopupPresenter>());
            Assert.AreEqual(2, progression.CurrentLevel.CurrentValue);

            // 5. Return to HomeState cleanly
            var goHome = navigator.GoHomeAsync();
            while (!goHome.Status.IsCompleted()) yield return null;
            Assert.IsInstanceOf<HomeState>(fsm.Current);
            Assert.IsTrue(ui.IsOpen<HomePresenter>());

            // Cleanup persisted test data
            var progressSave = resolver.Resolve<ISaveService>();
            var ownerScope = resolver.Resolve<HCGF.Core.Identity.IPlayerSession>().Current.Scope;
            Assert.AreEqual(SaveCommitStatus.Committed,
                progressSave.ResetProgress(ownerScope, progressSave.CommittedSnapshot.epoch).Status);
            var shutdown = scope.ShutdownAsync();
            var shutdownDeadline = Time.realtimeSinceStartup + 10f;
            while (!shutdown.Status.IsCompleted() && Time.realtimeSinceStartup < shutdownDeadline) yield return null;
            Assert.IsTrue(shutdown.Status.IsCompleted(), "Shutdown must drain before destroying the root.");
            shutdown.GetAwaiter().GetResult();
            Assert.IsNull(fsm.Current);
            if (scope != null) Object.Destroy(scope.gameObject);
            yield return null;
        }
    }
}
