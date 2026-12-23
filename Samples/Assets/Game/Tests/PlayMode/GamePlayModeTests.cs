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
                var steps = root.Resolve<System.Collections.Generic.IEnumerable<HCGF.Core.Lifecycle.IBootStep>>();
                var order = new System.Collections.Generic.Dictionary<string, int>();
                foreach (var step in steps) order[step.GetType().Name] = step.Order;
                Assert.Less(order["PlatformBootStep"], order["AdsBootStep"]);
                Assert.Less(order["PlatformBootStep"], order["SafeAreaBootStep"]);
                Assert.Less(order["PlatformBootStep"], order["SessionBootStep"]);
                Assert.Less(order["SessionBootStep"], order["SaveBootStep"]);
                Assert.Less(order["SaveBootStep"], order["StoreRecovery"]);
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

        [UnityTest]
        public IEnumerator Promise_FailedImpressionStaysClosedAfterReopen() => UniTask.ToCoroutine(async () =>
        {
            var provider = new DeferredProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Coin);
            var win = new LevelOutcomeArgs(true, 10, "lost-response");
            await flow.ShowResultAsync(win);
            var button = Object.FindObjectOfType<ResultPopupView>().ClaimX3AdButton;
            button.onClick.Invoke();
            Assert.AreEqual(1, provider.Shows);
            provider.Response.TrySetResult(AdResult.Failed);
            await UniTask.Yield();
            Assert.IsFalse(button.interactable);
            await flow.GoHomeAsync();
            await flow.ShowResultAsync(win);
            button = Object.FindObjectOfType<ResultPopupView>().ClaimX3AdButton;
            Assert.IsFalse(button.gameObject.activeInHierarchy);
            button.onClick.Invoke();
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(before + 10, wallet.Get(ItemIds.Coin));
        });

        [UnityTest]
        public IEnumerator Promise_PopupShowsTotalAndRequiresChangedOfferConfirmation() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Coin);
            var outcome = new LevelOutcomeArgs(true, 10, "new-external");
            await root.Resolve<IGameFlowNavigator>().ShowResultAsync(outcome);
            var view = Object.FindObjectOfType<ResultPopupView>();
            var button = view.ClaimX3AdButton;
            var label = button.GetComponentInChildren<UnityEngine.UI.Text>();
            StringAssert.Contains("30", label.text);
            Assert.AreEqual(before + 10, wallet.Get(ItemIds.Coin));
            root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "5" });
            button.onClick.Invoke();
            Assert.Zero(provider.Shows);
            StringAssert.Contains("50", label.text);
            Assert.IsTrue(button.interactable);
            button.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(before + 50, wallet.Get(ItemIds.Coin));
        });

        [UnityTest]
        public IEnumerator Policy_ReopenedClaimNeverUsesTodaysQuote() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var remote = root.Resolve<IRemoteConfigService>();
            var flow = root.Resolve<IGameFlowNavigator>();
            var rewards = root.Resolve<IResultRewardService>();
            var loc = root.Resolve<ILocalizationService>();
            var wallet = root.Resolve<InventoryModel>();
            var before = wallet.Get(ItemIds.Coin);
            void Set(string rate) => remote.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = rate });
            foreach (var issued in new[] { true, false })
            {
                Set("4");
                var id = issued ? root.Resolve<ProgressionModel>().BeginAttempt() : "legacy-result";
                var outcome = new LevelOutcomeArgs(true, 10, id);
                await flow.ShowResultAsync(outcome);
                Assert.IsTrue((await rewards.ClaimAdAsync(id)).Succeeded);
                await flow.GoHomeAsync();
                Set("9");
                await flow.ShowResultAsync(outcome);
                var popup = Object.FindObjectOfType<ResultPopupView>();
                var expected = loc.Format("result.reward_mult", 40L, 4);
                Assert.AreEqual(expected, popup.RewardText.text);
                Assert.AreNotEqual("result.ad_claimed", expected);
                Assert.IsFalse(popup.ClaimX3AdButton.interactable);
                await flow.GoHomeAsync();
            }
            Assert.AreEqual(2, provider.Shows);
            Assert.AreEqual(before + 80, wallet.Get(ItemIds.Coin));
        });

        [UnityTest]
        public IEnumerator Policy_IssuedRunFreezesUntilNextAttempt() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var config = root.Resolve<IRemoteConfigService>();
            Assert.IsFalse(config.IsFetched);
            var model = root.Resolve<ProgressionModel>();
            var progress = root.Resolve<IProgressionService>();
            var rewards = root.Resolve<IResultRewardService>();
            var inventory = root.Resolve<InventoryModel>();
            var before = inventory.Get(ItemIds.Coin);
            Assert.AreEqual(3, root.Resolve<IConfigService>().Get<ResultAdTable>().FindByKey("default").multiplier);
            var first = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
            Assert.AreEqual("table", model.AttemptAdPolicy.Value.Source);
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "5" });
            Assert.IsTrue((await progress.CompleteLevelAsync(first)).Succeeded);
            Assert.AreEqual(3, rewards.AdMultiplier);
            Assert.IsTrue((await rewards.ClaimAdAsync(first.OutcomeId)).Succeeded);
            Assert.AreEqual(before + 30, inventory.Get(ItemIds.Coin));
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "v1:7:5:253402300799" });
            var second = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
            Assert.AreEqual(7, model.AttemptAdPolicy.Value.Revision);
            Assert.AreEqual(3, model.LastAdPolicy.Value.Multiplier);
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "2", [GameRemoteKeys.ResultRewardEnabled] = "false" });
            Assert.IsTrue((await progress.CompleteLevelAsync(second)).Succeeded);
            Assert.AreEqual(5, rewards.AdMultiplier);
            Assert.IsFalse((await rewards.ClaimAdAsync(second.OutcomeId)).Succeeded);
            Assert.AreEqual(1, provider.Shows);
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultRewardEnabled] = "true" });
            // A frozen multiplier must not freeze the emergency switch inside the final provider probe.
            provider.OnProbe = () => config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultRewardEnabled] = "false" });
            Assert.IsFalse((await rewards.ClaimAdAsync(second.OutcomeId)).Succeeded);
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(before + 40, inventory.Get(ItemIds.Coin));
            provider.OnProbe = null;
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultRewardEnabled] = "true" });
            Assert.IsTrue((await rewards.ClaimAdAsync(second.OutcomeId)).Succeeded);
            Assert.AreEqual(2, provider.Shows);
            Assert.AreEqual(before + 80, inventory.Get(ItemIds.Coin));
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "" });
            model.BeginAttempt();
            Assert.AreEqual("table", model.AttemptAdPolicy.Value.Source);
            Assert.AreEqual(3, model.AttemptAdPolicy.Value.Multiplier);
            Assert.AreEqual(5, rewards.AdMultiplier);
            config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "v1:8:10:1" });
            model.BeginAttempt();
            Assert.AreEqual("expired", model.AttemptAdPolicy.Value.Fallback);
            Assert.AreEqual(3, model.AttemptAdPolicy.Value.Multiplier);
        });

        private class CountingProvider : IAdProvider
        {
            public int Shows;
            public UniTask InitializeAsync(CancellationToken ct) => UniTask.CompletedTask;
            public System.Action OnProbe, OnShow;
            public bool IsRewardedReady(string placement) { OnProbe?.Invoke(); return true; }
            public int Interstitials;
            public string LastPlacement;
            public bool InterstitialReady, ThrowOnShow;
            public UniTaskCompletionSource<AdResult> Close;
            public bool IsInterstitialReady(string placement) { OnProbe?.Invoke(); return InterstitialReady; }
            public virtual UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken ct)
            { Shows++; OnShow?.Invoke(); return UniTask.FromResult(AdResult.Rewarded); }
            public UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken ct)
            {
                Interstitials++;
                LastPlacement = placement;
                if (ThrowOnShow) throw new System.InvalidOperationException("ad adapter unavailable");
                return Close?.Task ?? UniTask.FromResult(AdResult.Dismissed);
            }
            public void ShowBanner(string placement) { }
            public void HideBanner() { }
        }


        [UnityTest]
        public IEnumerator Decision_AdRemovalKeepsOptInAndPreventsForcedAds() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var save = root.Resolve<ISaveService>();
            var batch = save.BeginBatch();
            root.Resolve<MonetizationModel>().PrepareEntitlement(batch, "remove_ads");
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
            root.Resolve<IProgressionService>().CompleteLevel(true, 10);
            var flow = root.Resolve<IGameFlowNavigator>();
            var result = new LevelOutcomeArgs(true, 10);
            await flow.ShowResultAsync(result);
            var decide = root.Resolve<IResultDecisions>().ForResult(result);
            Assert.AreEqual("no_ads", decide(true).Reason);
            Assert.AreEqual(ResultAction.RewardEntry, decide(false).Action);
            Assert.Zero(provider.Shows);
            var view = Object.FindObjectOfType<ResultPopupView>();
            var button = view.ClaimX3AdButton;
            button.onClick.Invoke();
            if (button != null) button.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            Assert.AreEqual(1, provider.Shows);
            Assert.IsTrue(root.Resolve<IResultRewardService>().HasAdReward(result.OutcomeId));
            Assert.Zero(provider.Interstitials);
        });

        [UnityTest]
        public IEnumerator Decision_WalletCanFillBetweenQuoteAndProviderDispatch() =>
            UniTask.ToCoroutine(() => CheckBonusCapacityAsync(false));

        [UnityTest]
        public IEnumerator Decision_FinalCapacityUsesConfirmedMultiplier() =>
            UniTask.ToCoroutine(() => CheckBonusCapacityAsync(true));

        private async UniTask CheckBonusCapacityAsync(bool changeMultiplier)
        {
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var config = root.Resolve<IRemoteConfigService>();
            void SetMultiplier(string value) => config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = value });
            var limit = changeMultiplier ? long.MaxValue - 10 : long.MaxValue;
            if (changeMultiplier) SetMultiplier("5");
            var outcome = new LevelOutcomeArgs(true, 10);
            await root.Resolve<IGameFlowNavigator>().ShowResultAsync(outcome);
            var wallet = root.Resolve<InventoryModel>();
            var probes = 0;
            provider.OnProbe = () =>
            {
                if (++probes != 2) return;
                // The new 2x bonus would fit. The 5x bonus accepted by the player would overflow.
                if (changeMultiplier) SetMultiplier("2");
                root.Resolve<IEconomyService>().Grant(ItemIds.Coin, limit - wallet.Get(ItemIds.Coin));
            };
            var view = Object.FindObjectOfType<ResultPopupView>();
            view.ClaimX3AdButton.onClick.Invoke();
            view.ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            Assert.AreEqual(limit, wallet.Get(ItemIds.Coin));
            Assert.Zero(provider.Shows);
            Assert.IsFalse(root.Resolve<IResultRewardService>().HasAdReward(outcome.OutcomeId));
        }

        [UnityTest]
        public IEnumerator Decision_StopInsideFinalProviderProbePreventsBothAds() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var config = root.Resolve<IRemoteConfigService>();
            var flow = root.Resolve<IGameFlowNavigator>();
            var fsm = root.Resolve<IGameStateMachine>();
            root.Resolve<IProgressionService>().CompleteLevel(true, 10);
            foreach (var reward in new[] { false, true })
            {
                await flow.ShowResultAsync(new LevelOutcomeArgs(reward, reward ? 5 : 0));
                var view = Object.FindObjectOfType<ResultPopupView>();
                var probes = 0;
                provider.OnProbe = () =>
                {
                    // One decision probe followed by the platform's final check under the display lock.
                    if (++probes == 2) config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                        { [reward ? GameRemoteKeys.ResultRewardEnabled : "ads.interstitial_enabled"] = "false" });
                };
                if (reward) view.ClaimX3AdButton.onClick.Invoke();
                if (view != null && view.ContinueButton.interactable) view.ContinueButton.onClick.Invoke();
                await WaitForHomeAsync(fsm);
                provider.OnProbe = null;
                Assert.AreEqual(2, probes);
            }
            Assert.Zero(provider.Shows);
            Assert.Zero(provider.Interstitials);
        });

        [UnityTest]
        public IEnumerator Decision_RewardStopAtClickDoesNotFallBackOrLoseBaseCoins() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            root.Resolve<IProgressionService>().CompleteLevel(true, 0);
            var before = root.Resolve<InventoryModel>().Get(ItemIds.Coin);
            var outcome = new LevelOutcomeArgs(true, 17);
            await root.Resolve<IGameFlowNavigator>().ShowResultAsync(outcome);
            var view = Object.FindObjectOfType<ResultPopupView>();
            Assert.IsTrue(view.ClaimX3AdButton.gameObject.activeSelf);
            Assert.Zero(provider.Shows);
            root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultRewardEnabled] = "false" });
            view.ClaimX3AdButton.onClick.Invoke();
            Assert.Zero(provider.Shows);
            Assert.IsFalse(root.Resolve<IUIService>().IsOpen<ShopPopupPresenter>());
            view.ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            Assert.Zero(provider.Interstitials);
            Assert.AreEqual(before + 17, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
        });

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator Decision_ConfirmedAdRemovalCannotBePurchasedTwice() => UniTask.ToCoroutine(async () =>
        {
            UnityEditor.SessionState.SetBool("HCGF.Showcase.Sandbox", true);
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            root.Resolve<IProgressionService>().CompleteLevel(true, 10);
            await flow.ShowResultAsync(new LevelOutcomeArgs(false, 0));
            Object.FindObjectOfType<ResultPopupView>().ClaimX3AdButton.onClick.Invoke();
            var ui = root.Resolve<IUIService>();
            await UniTask.WaitUntil(() => ui.IsOpen<ShopPopupPresenter>()).Timeout(System.TimeSpan.FromSeconds(4));
            var button = Object.FindObjectOfType<ShopPopupView>().NoAdsButton;
            var model = root.Resolve<MonetizationModel>();
            button.onClick.Invoke();
            await UniTask.WaitUntil(() => model.HasNoAds.CurrentValue).Timeout(System.TimeSpan.FromSeconds(4));
            Assert.IsFalse(button.interactable);
            button.onClick.Invoke();
            var repeat = await root.Resolve<IShopService>().TryPurchaseOfferAsync("remove_ads");
            await ui.CloseAsync<ShopPopupPresenter>();
            await flow.GoHomeAsync();
            Assert.AreEqual(1, model.TotalPurchases);
            Assert.IsFalse(repeat.Succeeded);
            Assert.IsTrue((await root.Resolve<HCGF.Core.IPurchaseService>().RecoverAsync()).Succeeded);
            Assert.AreEqual(1, model.TotalPurchases);
        });

        [UnityTest]
        public IEnumerator Decision_StaleShopConfirmationCannotCrossReset() => UniTask.ToCoroutine(async () =>
        {
            UnityEditor.SessionState.SetBool("HCGF.Showcase.Sandbox", true);
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            await flow.OpenShopAsync();
            var save = root.Resolve<ISaveService>();
            var scope = root.Resolve<HCGF.Core.Identity.IPlayerSession>().Current.Scope;
            var button = Object.FindObjectOfType<ShopPopupView>().NoAdsButton;
            Assert.IsTrue(button.interactable);
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(scope, save.CommittedSnapshot.epoch).Status);
            button.onClick.Invoke();
            await root.Resolve<IUIService>().CloseAsync<ShopPopupPresenter>();
            var model = root.Resolve<MonetizationModel>();
            Assert.Zero(model.TotalPurchases);
            await flow.OpenShopAsync();
            Object.FindObjectOfType<ShopPopupView>().NoAdsButton.onClick.Invoke();
            await UniTask.WaitUntil(() => model.HasNoAds.CurrentValue).Timeout(System.TimeSpan.FromSeconds(4));
            Assert.AreEqual(1, model.TotalPurchases);
        });

        [UnityTest]
        public IEnumerator Decision_OfferNeedsSeparateShopConfirmationAndHonorsSalesStop() => UniTask.ToCoroutine(async () =>
        {
            UnityEditor.SessionState.SetBool("HCGF.Showcase.Sandbox", true);
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var store = root.Resolve<HCGF.Core.IPurchaseService>();
            var model = root.Resolve<MonetizationModel>();
            var flow = root.Resolve<IGameFlowNavigator>();
            var ui = root.Resolve<IUIService>();
            root.Resolve<IProgressionService>().CompleteLevel(true, 0);
            var remote = root.Resolve<IRemoteConfigService>();
            void OfferEnabled(bool enabled) => remote.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultOfferEnabled] = enabled.ToString() });
            var loss = new LevelOutcomeArgs(false, 0);
            await flow.ShowResultAsync(loss);
            var decide = root.Resolve<IResultDecisions>().ForResult(loss);
            OfferEnabled(false);
            Assert.AreEqual("disabled", decide(false).Reason);
            OfferEnabled(true);
            Assert.AreEqual(ResultAction.OfferEntry, decide(false).Action);
            var view = Object.FindObjectOfType<ResultPopupView>();
            Assert.IsTrue(view.ClaimX3AdButton.gameObject.activeInHierarchy);
            Assert.AreEqual(root.Resolve<ILocalizationService>().Get("home.shop"),
                view.ClaimX3AdButton.GetComponentInChildren<UnityEngine.UI.Text>().text);
            store.AcceptNewPurchases = false;
            view.ClaimX3AdButton.onClick.Invoke();
            await UniTask.Yield();
            Assert.IsFalse(ui.IsOpen<ShopPopupPresenter>());
            view.ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            Assert.Zero(provider.Interstitials);
            store.AcceptNewPurchases = true;
            await flow.ShowResultAsync(new LevelOutcomeArgs(false, 0));
            view = Object.FindObjectOfType<ResultPopupView>();
            view.ClaimX3AdButton.onClick.Invoke();
            view.ClaimX3AdButton.onClick.Invoke();
            await UniTask.WaitUntil(() => ui.IsOpen<ShopPopupPresenter>()).Timeout(System.TimeSpan.FromSeconds(4));
            Assert.Zero(model.TotalPurchases);
            Assert.Zero(provider.Shows);
            var shop = Object.FindObjectOfType<ShopPopupView>();
            shop.NoAdsButton.onClick.Invoke();
            await UniTask.WaitUntil(() => model.HasNoAds.CurrentValue).Timeout(System.TimeSpan.FromSeconds(4));
            Assert.AreEqual(1, model.TotalPurchases);
            await ui.CloseAsync<ShopPopupPresenter>();
            view.ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            Assert.Zero(provider.Interstitials);
        });
#endif

        [UnityTest]
        public IEnumerator PostLevel_FirstLossAndFirstWinGoHomeWithoutAds() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            foreach (var won in new[] { false, true })
            {
                await flow.ShowResultAsync(new LevelOutcomeArgs(won, won ? 10 : 0));
                Object.FindObjectOfType<ResultPopupView>().ContinueButton.onClick.Invoke();
                await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
                Assert.Zero(provider.Interstitials);
            }
            Assert.AreEqual(2, root.Resolve<IPlayerProgression>().CurrentLevel.CurrentValue);
        });

        [UnityTest]
        public IEnumerator PostLevel_SecondContinueCannotLeaveBeforeHostClose() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true, Close = new UniTaskCompletionSource<AdResult>() };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            root.Resolve<IProgressionService>().CompleteLevel(true, 0);
            var flow = root.Resolve<IGameFlowNavigator>();
            var fsm = root.Resolve<IGameStateMachine>();
            await flow.ShowResultAsync(new LevelOutcomeArgs(false, 0));
            var button = Object.FindObjectOfType<ResultPopupView>().ContinueButton;
            button.onClick.Invoke();
            button.onClick.Invoke();
            await UniTask.Yield();
            var held = fsm.Current is ResultState && root.Resolve<IUIService>().IsOpen<ResultPopupPresenter>();
            provider.Close.TrySetResult(AdResult.Dismissed);
            await WaitForHomeAsync(fsm);
            Assert.IsTrue(held, "A second click left the result while the provider was open.");
            Assert.AreEqual("post_level", provider.LastPlacement);
            Assert.AreEqual(AdResult.Cooldown, await root.Resolve<IMonetizationService>().TryShowInterstitialAsync());
            Assert.AreEqual(1, provider.Interstitials);
        });

        [UnityTest]
        public IEnumerator PostLevel_SupersededTutorialCannotUseNextResultsEligibility() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            var fsm = root.Resolve<IGameStateMachine>();
            await flow.ShowResultAsync(new LevelOutcomeArgs(true, 10));
            // The sample's GM command can settle a newer run while the old popup is open.
            root.Resolve<IProgressionService>().CompleteLevel(true, 10);
            Object.FindObjectOfType<ResultPopupView>().ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(fsm);
            Assert.Zero(provider.Interstitials);

            await flow.ShowResultAsync(new LevelOutcomeArgs(false, 0));
            Object.FindObjectOfType<ResultPopupView>().ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(fsm);
            Assert.AreEqual(1, provider.Interstitials, "A fresh opening has its own opportunity.");
        });

        [UnityTest]
        public IEnumerator PostLevel_LateCloseCannotNavigateAReopenedResult() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true, Close = new UniTaskCompletionSource<AdResult>() };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            root.Resolve<IProgressionService>().CompleteLevel(true, 0);
            await flow.ShowResultAsync(new LevelOutcomeArgs(false, 0));
            Object.FindObjectOfType<ResultPopupView>().ContinueButton.onClick.Invoke();
            try
            {
                await flow.GoHomeAsync();
                await flow.ShowResultAsync(new LevelOutcomeArgs(true, 10));
            }
            finally { provider.Close.TrySetResult(AdResult.Dismissed); }
            await UniTask.Yield();
            var fsm = root.Resolve<IGameStateMachine>();
            Assert.IsInstanceOf<ResultState>(fsm.Current);
            var button = Object.FindObjectOfType<ResultPopupView>().ContinueButton;
            Assert.IsTrue(button.interactable);
            button.onClick.Invoke();
            await WaitForHomeAsync(fsm);
            Assert.AreEqual(1, provider.Interstitials, "The late host close starts the kit cooldown.");
        });

        [UnityTest]
        public IEnumerator PostLevel_KitChecksDoNotChangePlatformEntryPoints() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider { InterstitialReady = true };
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var progress = root.Resolve<IProgressionService>();
            progress.CompleteLevel(true, 0);
            progress.CompleteLevel(true, 10);
            var kit = root.Resolve<IMonetizationService>();
            var platform = root.Resolve<IAdsService>();
            var settings = root.Resolve<MonetizationSettings>();
            var config = root.Resolve<IRemoteConfigService>();
            void Enable(bool enabled) => config.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [settings.interstitialRemoteConfigKey] = enabled.ToString() });

            Enable(false);
            Assert.AreEqual(AdResult.Dismissed, await kit.TryShowInterstitialAsync());
            Assert.Zero(provider.Interstitials);
            // Compatibility probes only. Real result flows always go through the kit.
            Assert.AreEqual(AdResult.Dismissed, await platform.TryShowInterstitialAsync());
            Assert.AreEqual(AdResult.Cooldown, await platform.TryShowInterstitialAsync());
            Assert.AreEqual(1, provider.Interstitials);
            Enable(true);
            Assert.AreEqual(AdResult.Dismissed, await kit.TryShowInterstitialAsync());
            Assert.AreEqual(2, provider.Interstitials, "Kit must not stack the platform cooldown");
            var save = root.Resolve<ISaveService>();
            var batch = save.BeginBatch();
            root.Resolve<MonetizationModel>().PrepareEntitlement(batch, settings.noAdsEntitlementId);
            Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
            Assert.AreEqual(AdResult.Dismissed, await kit.TryShowInterstitialAsync());
            Assert.AreEqual(2, provider.Interstitials);
            Assert.AreEqual(AdResult.Dismissed, await platform.ShowInterstitialAsync());
            Assert.AreEqual(3, provider.Interstitials);
        });

        [UnityTest]
        public IEnumerator PostLevel_UnavailableOrFaultedProviderStillReturnsHome() => UniTask.ToCoroutine(async () =>
        {
            var provider = new CountingProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            root.Resolve<IProgressionService>().CompleteLevel(true, 0);
            foreach (var ready in new[] { false, true })
            {
                provider.InterstitialReady = ready;
                provider.ThrowOnShow = true;
                await root.Resolve<IGameFlowNavigator>().ShowResultAsync(new LevelOutcomeArgs(true, 10));
                Object.FindObjectOfType<ResultPopupView>().ContinueButton.onClick.Invoke();
                await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
                Assert.AreEqual(ready ? 1 : 0, provider.Interstitials);
                Assert.Zero(provider.Shows, "No fallback to a rewarded ad.");
            }
        });

        private static async UniTask WaitForHomeAsync(IGameStateMachine fsm)
        {
            var end = Time.realtimeSinceStartup + 10f;
            while (!(fsm.Current is HomeState) && Time.realtimeSinceStartup < end) await UniTask.Yield();
            Assert.IsInstanceOf<HomeState>(fsm.Current);
        }

        private static async UniTask<GameLifetimeScope> BootStarterAsync()
        {
            await SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Single);
            var scope = Object.FindObjectOfType<GameLifetimeScope>();
            await WaitForHomeAsync(scope.Container.Resolve<IGameStateMachine>());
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

        private sealed class LegacyPurchases : HCGF.Core.IPurchaseService
        {
            public bool AcceptNewPurchases { get; set; } = true;
            public int Requests;
            public UniTask<HCGF.Core.OperationResult> PurchaseAsync(string productId, CancellationToken ct)
            {
                Requests++;
                return UniTask.FromResult(default(HCGF.Core.OperationResult));
            }
            public UniTask<HCGF.Core.OperationResult> RecoverAsync(CancellationToken ct)
                => UniTask.FromResult(default(HCGF.Core.OperationResult));
        }

        [UnityTest]
        public IEnumerator ShopWithoutProbeKeepsLegacyServiceAndShowsUnknown() => UniTask.ToCoroutine(async () =>
        {
            var legacy = new LegacyPurchases();
            using var install = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<HCGF.Core.IPurchaseService>(legacy));
            var root = (await BootStarterAsync()).Container;
            Assert.AreSame(legacy, root.Resolve<HCGF.Core.IPurchaseService>());
            var ui = root.Resolve<IUIService>();
            await ui.OpenAsync<ShopPopupPresenter>();
            var button = Object.FindObjectOfType<ShopPopupView>().NoAdsButton;
            var text = root.Resolve<ILocalizationService>().Get("shop.no_ads_unknown");
            Assert.AreNotEqual("shop.no_ads_unknown", text);
            Assert.AreEqual(text, button.GetComponentInChildren<UnityEngine.UI.Text>().text);
            Assert.IsTrue(button.interactable);
            // Sales may be suspended after rendering the offer and before the click.
            legacy.AcceptNewPurchases = false;
            button.onClick.Invoke();
            Assert.AreEqual(0, legacy.Requests);
            Assert.IsFalse(button.interactable);
            Assert.IsFalse((await root.Resolve<IShopService>().TryPurchaseOfferAsync("remove_ads")).Succeeded);
            Assert.AreEqual(0, legacy.Requests);
            await ui.CloseAsync<ShopPopupPresenter>();
            legacy.AcceptNewPurchases = true;
            await ui.OpenAsync<ShopPopupPresenter>();
            Object.FindObjectOfType<ShopPopupView>().NoAdsButton.onClick.Invoke();
            Assert.AreEqual(1, legacy.Requests);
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
            provider.OnShow = () => Storage.Status = SaveCommitStatus.NotCommitted;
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

        private sealed class DeferredProvider : CountingProvider
        {
            public readonly UniTaskCompletionSource<AdResult> Response = new UniTaskCompletionSource<AdResult>();
            public override UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken ct)
            {
                Shows++; OnShow?.Invoke();
                return Response.Task.AttachExternalCancellation(ct);
            }
        }

        [UnityTest]
        public IEnumerator Decision_EarnedBonusWaitsForRoomWithoutRedispatch() => UniTask.ToCoroutine(async () =>
        {
            var provider = new DeferredProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var outcome = new LevelOutcomeArgs(true, 10);
            await root.Resolve<IGameFlowNavigator>().ShowResultAsync(outcome);
            var wallet = root.Resolve<InventoryModel>();
            var economy = root.Resolve<IEconomyService>();
            var rewards = root.Resolve<IResultRewardService>();
            var bonus = outcome.BaseCoins * (rewards.AdMultiplier - 1L);
            var claim = rewards.ClaimAdAsync(outcome.OutcomeId);
            Assert.AreEqual(1, provider.Shows);
            economy.Grant(ItemIds.Coin, long.MaxValue - wallet.Get(ItemIds.Coin));
            root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultRewardEnabled] = "false", [GameRemoteKeys.ResultAdMultiplier] = "2" });
            provider.Response.TrySetResult(AdResult.Rewarded);
            var pending = await claim;
            Assert.AreEqual(HCGF.Core.OperationStatus.PendingRecovery, pending.Status);
            Assert.AreEqual("result:" + outcome.OutcomeId, pending.Receipt);
            Assert.IsFalse(rewards.HasAdReward(outcome.OutcomeId));
            Assert.AreEqual(long.MaxValue, wallet.Get(ItemIds.Coin));
            Assert.IsTrue(economy.TrySpend(ItemIds.Coin, bonus));
            var deadline = Time.realtimeSinceStartup + 5f;
            while (!rewards.HasAdReward(outcome.OutcomeId) && Time.realtimeSinceStartup < deadline)
                await UniTask.Yield();
            Assert.IsTrue(rewards.HasAdReward(outcome.OutcomeId));
            Assert.IsTrue((await rewards.ClaimAdAsync(outcome.OutcomeId)).Succeeded);
            Assert.AreEqual(long.MaxValue, wallet.Get(ItemIds.Coin));
            Assert.AreEqual(1, provider.Shows);
        });

        [UnityTest]
        public IEnumerator Combat_RentalSurvivesPressureAndReusesAcrossResults() => UniTask.ToCoroutine(async () =>
        {
            var root = (await BootStarterAsync()).Container;
            var pool = root.Resolve<IGameObjectPool>();
            var flow = root.Resolve<IGameFlowNavigator>();
            const string address = GameplayHudPresenter.FloatingDamageLocation;
            using var first = await pool.RentAsync(address, Vector3.zero, Quaternion.identity);
            await flow.ShowResultAsync(new LevelOutcomeArgs(true, 10));
            await root.Resolve<IMemoryPressureService>().TrimMemoryAsync(1);
            await UniTask.NextFrame();
            Assert.IsTrue(first.Instance != null && first.Instance.activeInHierarchy);
            await flow.GoHomeAsync();
            Assert.IsTrue(first.TryReturn());
            using var next = await pool.RentAsync(address, Vector3.zero, Quaternion.identity);
            Assert.AreSame(first.Instance, next.Instance);
            Assert.IsFalse(first.TryReturn());
            await flow.ShowResultAsync(new LevelOutcomeArgs(true, 20));
            Assert.IsTrue(next.Instance.activeInHierarchy);
            Assert.IsTrue(next.TryReturn());
            await flow.GoHomeAsync();
        });

        [UnityTest]
        public IEnumerator Result_LateClaimCannotNavigateSupersededWindow() => UniTask.ToCoroutine(async () =>
        {
            var provider = new DeferredProvider();
            using var ads = VContainer.Unity.LifetimeScope.Enqueue(b => b.RegisterInstance<IAdProvider>(provider));
            var root = (await BootStarterAsync()).Container;
            var flow = root.Resolve<IGameFlowNavigator>();
            var first = new LevelOutcomeArgs(true, 10);
            await flow.ShowResultAsync(first);
            var popup = Object.FindObjectOfType<ResultPopupView>();
            var text = popup.RewardText.text;
            popup.ClaimX3AdButton.onClick.Invoke();
            popup.ClaimX3AdButton.onClick.Invoke();
            Assert.AreEqual(1, provider.Shows);
            root.Resolve<IEventBus>().Publish(new LocalSaveRecoveredEvent("unrelated"));
            var inFlightEnabled = popup.ClaimX3AdButton.interactable;
            var next = new LevelOutcomeArgs(true, 20);
            Assert.IsTrue((await root.Resolve<IProgressionService>().CompleteLevelAsync(next)).Succeeded);
            root.Resolve<IEventBus>().Publish(new LocalSaveRecoveredEvent("other-commit"));
            var staleButtonEnabled = popup.ClaimX3AdButton.interactable;
            provider.Response.TrySetResult(AdResult.Rewarded);
            await UniTask.Yield();
            Assert.IsTrue(root.Resolve<IAdRewardHistory>().HasRewardedOperation("result:" + first.OutcomeId));
            Assert.IsFalse(root.Resolve<IResultRewardService>().HasAdReward(next.OutcomeId));
            Assert.IsFalse(inFlightEnabled, "Recovery cannot unlock an in-flight claim.");
            Assert.IsFalse(staleButtonEnabled, "An unrelated recovery cannot reactivate the old reward.");
            Assert.AreEqual(text, popup.RewardText.text);
            Assert.IsTrue(popup.ContinueButton.interactable);
            popup.ContinueButton.onClick.Invoke();
            await WaitForHomeAsync(root.Resolve<IGameStateMachine>());
            await flow.ShowResultAsync(next);
            Assert.IsTrue(Object.FindObjectOfType<ResultPopupView>().ClaimX3AdButton.interactable);
            Assert.AreEqual(1, provider.Shows);
        });

        [UnityTest]
        public IEnumerator RewardedAd_RecoversAfterLeavingResultWithoutAnotherClick()
            => LeaveResultDuringSettlement(new CountingProvider());

        [UnityTest]
        public IEnumerator RewardedAd_LateProviderAfterCloseSettlesOnce()
            => LeaveResultDuringSettlement(new DeferredProvider());

        private IEnumerator LeaveResultDuringSettlement(CountingProvider provider)
        {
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
            provider.OnShow = () => Storage.Status = SaveCommitStatus.NotCommitted;
            button.onClick.Invoke();
            while (provider.Shows == 0 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreEqual(1, provider.Shows);
            if (!(provider is DeferredProvider))
            {
                while (Storage.Writes.Count == writes && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.Greater(Storage.Writes.Count, writes);
            }
            Assert.IsFalse(rewards.HasAdReward(outcome.OutcomeId));
            var home = nav.GoHomeAsync();
            while (!home.Status.IsCompleted() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(home.Status.IsCompleted());
            home.GetAwaiter().GetResult();
            if (provider is DeferredProvider late)
            {
                Assert.IsTrue(ui.IsOpen<HomePresenter>());
                writes = Storage.Writes.Count;
                Assert.IsTrue(late.Response.TrySetResult(AdResult.Rewarded));
                Assert.IsFalse(late.Response.TrySetResult(AdResult.Rewarded));
                while (Storage.Writes.Count == writes && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.Greater(Storage.Writes.Count, writes);
            }
            Assert.IsFalse(rewards.HasAdReward(outcome.OutcomeId));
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
