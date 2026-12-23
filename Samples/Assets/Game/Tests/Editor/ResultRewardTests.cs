using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.Progression;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;

namespace Game.Tests
{
    public sealed partial class GameEditModeTests
    {
        private sealed class RewardRecorder : IGameRecorderService
        {
            public int Shares;
            public UniTaskCompletionSource<bool> Delayed;
            public bool IsSupported => true;
            public bool IsRecording => false;
            public bool HasRecordedClip => true;
            public void StartRecording(int maxDurationSeconds = 120) { }
            public void StopRecording() { }
            public UniTask<bool> ShareRecordingAsync(string title, string[] topics = null, CancellationToken cancellationToken = default)
            { Shares++; return Delayed?.Task ?? UniTask.FromResult(true); }
        }
        private sealed class DelayedResultAds : IAdsService
        {
            public UniTaskCompletionSource<AdResult> Delayed;
            public int Shows;
            public Action Probe, OnShow;
            public AdResult Response = AdResult.Rewarded;
            public bool IsRewardedReady(string p = "default") { Probe?.Invoke(); return true; }
            public UniTask<AdResult> ShowRewardedAsync(string p = "default", CancellationToken cancellationToken = default)
            { Shows++; OnShow?.Invoke(); return Delayed?.Task ?? UniTask.FromResult(Response); }
            public UniTask<AdResult> ShowInterstitialAsync(string p = "default", CancellationToken cancellationToken = default) => UniTask.FromResult(AdResult.Dismissed);
            public UniTask<AdResult> TryShowInterstitialAsync(string p = "default", CancellationToken cancellationToken = default) => ShowInterstitialAsync(p, cancellationToken);
            public void ShowBanner(string p = "default") { }
            public void HideBanner() { }
        }
        private IObjectResolver ResultScope(InMemoryKeyValueStorage storage, RewardRecorder recorder, IAdsService ads = null, IPlayerSession session = null, bool installQuests = true, IRemoteConfigService config = null)
        {
            var b = new ContainerBuilder(); new CoreInstaller().Install(b);
            var platform = new PlatformSettings { mockAdDelaySeconds = 0 };
            new PlatformInstaller(platform).Install(b);
            b.Register<HCGF.Platform.IAdsService>(r => new AdsService(new MockAdProvider(platform), r.Resolve<HCGF.Core.Events.IEventBus>(), r.Resolve<IAnalyticsService>(), platform), Lifetime.Singleton);
            if (ads != null) b.RegisterInstance<IAdsService>(ads);
            b.RegisterInstance<IKeyValueStorage>(storage); b.RegisterInstance<ISaveSnapshotStore>(storage);
            b.RegisterInstance<IPlayerSession>(session ?? new TestPlayerSession()); b.RegisterInstance<IGameRecorderService>(recorder);
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(b);
            new EconomyInstaller(new EconomySettings { initialItems = Array.Empty<ItemStack>(), regenRules = Array.Empty<RegenRule>() }).Install(b);
            if (installQuests) new QuestInstaller(new QuestSettings { dailyQuests = new[] { new QuestDefinition { id = "watch_ad", target = 3 } } }).Install(b);
            if (config == null) b.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            else b.RegisterInstance<IRemoteConfigService>(config);
            new MonetizationInstaller().Install(b); b.RegisterSaveable<ProgressionModel>();
            b.RegisterSaveable<ResultAdDispatchModel>();
            b.RegisterBuildCallback(r => r.Resolve<ProgressionModel>().BindDispatches(r.Resolve<ResultAdDispatchModel>()));
            b.Register<ProgressionService>(Lifetime.Singleton).As<IProgressionService>();
            b.RegisterInstance<IConfigService>(new ConfigService(null));
            b.Register<ResultDecisions>(Lifetime.Singleton).As<IResultDecisions>();
            b.Register<ResultRewardService>(Lifetime.Singleton).As<IResultRewardService>();
            var root = b.Build();
            root.Resolve<ISaveService>().LoadAll();
            root.Resolve<MonetizationSettings>().captureAdGuard = ((ResultDecisions)root.Resolve<IResultDecisions>()).CaptureAdGuard;
            return root;
        }
        [TestCase(ResultMoment.Victory, true, true, true, ResultAction.RewardEntry, "bonus")]
        [TestCase(ResultMoment.Victory, false, false, true, ResultAction.Skip, "disabled")]
        [TestCase(ResultMoment.Defeat, false, false, true, ResultAction.Skip, "disabled")]
        [TestCase(ResultMoment.Defeat, false, true, false, ResultAction.Skip, "ineligible")]
        [TestCase(ResultMoment.Defeat, false, true, true, ResultAction.OfferEntry, "remove_ads")]
        [TestCase(ResultMoment.Defeat, true, true, true, ResultAction.Skip, "already_owned")]
        [TestCase(ResultMoment.Continue, true, false, false, ResultAction.Skip, "no_ads")]
        [TestCase(ResultMoment.Continue, false, true, true, ResultAction.Interstitial, "continue")]
        public void Decision_SelectsOneActionWithoutFallback(ResultMoment moment, bool owned, bool enabled,
            bool eligible, ResultAction action, string reason)
        {
            var candidate = ResultDecision.Choose(moment, tutorial: false, claimed: false, owned, enabled, eligible);
            var selected = candidate.WhenReady(new CapabilityReadiness(CapabilityState.Ready));
            Assert.AreEqual(action, selected.Action);
            Assert.AreEqual(reason, selected.Reason);
            Assert.AreEqual("result-v1", selected.PolicyVersion);
            var denied = candidate.WhenReady(new CapabilityReadiness(CapabilityState.Unavailable, "offline"));
            Assert.AreEqual(ResultAction.Skip, denied.Action);
            Assert.AreEqual(action == ResultAction.Skip ? reason : "offline", denied.Reason);
            Assert.AreEqual("result-v1", denied.PolicyVersion);
        }

        [Test]
        public void Decision_RejectsChangedOwnerResetAndStaleResult()
        {
            var session = new DecisionSession();
            var ads = new DelayedResultAds();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads, session);
            var progress = root.Resolve<IProgressionService>();
            var save = root.Resolve<ISaveService>();
            var decisions = root.Resolve<IResultDecisions>();
            var outcome = new LevelOutcomeArgs(true, 10, "same-id");
            Assert.IsTrue(progress.CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
            var original = decisions.ForResult(outcome);
            Assert.AreEqual("tutorial", original(true).Reason);
            Assert.AreEqual(ResultAction.RewardEntry, original(false).Action);
            Assert.AreEqual("stale_result", decisions.ForResult(new LevelOutcomeArgs(true, 11, "same-id"))(false).Reason);
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(session.Current.Scope, save.CommittedSnapshot.epoch).Status);
            Assert.IsTrue(progress.CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual("stale_result", original(false).Reason);
            var fresh = decisions.ForResult(outcome);
            var next = new LevelOutcomeArgs(true, 10);
            Assert.IsTrue(progress.CompleteLevelAsync(next).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual("stale_result", fresh(false).Reason);
            var reopened = decisions.ForResult(next);
            Assert.AreEqual(ResultAction.RewardEntry, reopened(false).Action);
            ads.Probe = () => session.Generation++;
            Assert.AreEqual("stale_result", reopened(false).Reason);
            ads.Probe = null;
            Assert.AreEqual("stale_result", reopened(false).Reason);
            Assert.Zero(ads.Shows);
        }

        private sealed class DecisionSession : IPlayerSession
        {
            public long Generation = 1;
            public PlayerSessionSnapshot Current => new PlayerSessionSnapshot(new TestPlayerSession().Current.Scope,
                Generation, false, PlayerSessionState.Ready);
            public bool IsCurrent(PlayerSessionSnapshot captured) =>
                captured.Generation == Generation && captured.Scope == Current.Scope;
        }

        [Test]
        public void Policy_PreviousLegacyClaimKeepsFirstIssuedTicket()
        {
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), new DelayedResultAds());
            var progress = root.Resolve<IProgressionService>();
            var model = root.Resolve<ProgressionModel>();
            var rewards = root.Resolve<IResultRewardService>();
            model.BindAdPolicy(root.Resolve<IPlayerSession>(), root.Resolve<ISaveService>(),
                () => ResultAdPolicy.Resolve(4, null, "", 100));
            var previous = new LevelOutcomeArgs(true, 10, "legacy");
            Assert.IsTrue(progress.CompleteLevelAsync(previous).GetAwaiter().GetResult().Succeeded);
            var current = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
            Assert.IsTrue(rewards.ClaimAdAsync(previous.OutcomeId).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(4, model.AttemptAdPolicy?.Multiplier);
            Assert.IsTrue(progress.CompleteLevelAsync(current).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(4, rewards.AdMultiplier);
        }

        [Test]
        public void Policy_ReloadedPromiseIgnoresLiveQuoteAndNeverRepeatsClaim()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds();
            string id;
            using (var first = ResultScope(storage, new RewardRecorder(), ads))
            {
                var model = first.Resolve<ProgressionModel>();
                model.BindAdPolicy(first.Resolve<IPlayerSession>(), first.Resolve<ISaveService>(),
                    () => ResultAdPolicy.Resolve(5, null, "", 100));
                id = model.BeginAttempt();
                Assert.IsTrue(first.Resolve<IProgressionService>().CompleteLevelAsync(
                    new LevelOutcomeArgs(true, 10, id)).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(5, first.Resolve<IResultRewardService>().AdMultiplier);
            }
            using (var loaded = ResultScope(storage, new RewardRecorder(), ads))
            {
                var rewards = loaded.Resolve<IResultRewardService>();
                var remote = loaded.Resolve<IRemoteConfigService>();
                void Set(string value) => remote.ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                    { [GameRemoteKeys.ResultAdMultiplier] = value });
                Assert.AreEqual(5, loaded.Resolve<ProgressionModel>().LastAdPolicy?.Multiplier);
                Set("5\0");
                Assert.AreEqual(5, rewards.AdMultiplier);
                Set("2147483647");
                Assert.AreEqual(5, rewards.AdMultiplier);
                Set("v1:7:9:253402300799");
                Assert.AreEqual(5, rewards.AdMultiplier);
                Set("4");
                Assert.AreEqual(5, rewards.AdMultiplier);
                Assert.IsTrue(rewards.ClaimAdAsync(id).GetAwaiter().GetResult().Succeeded);
            }
            using var again = ResultScope(storage, new RewardRecorder(), ads);
            Assert.IsTrue(again.Resolve<IResultRewardService>().ClaimAdAsync(id).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, ads.Shows);
            Assert.AreEqual(50, again.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }

        [Test]
        public void Policy_LegacyReadFailureDoesNotBypassStop()
        {
            var config = new CallbackConfig { ReadMultiplier = () => throw new InvalidOperationException("offline") };
            var ads = new DelayedResultAds();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads, config: config);
            var rewards = root.Resolve<IResultRewardService>();
            var result = new LevelOutcomeArgs(true, 10, "external");
            Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(3, rewards.AdMultiplier);
            config.ReadSwitch = () => throw new InvalidOperationException("offline");
            Assert.IsFalse(rewards.ClaimAdAsync(result.OutcomeId).GetAwaiter().GetResult().Succeeded);
            Assert.Zero(ads.Shows);
            Assert.AreEqual(10, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }

        [Test]
        public void Policy_IndeterminateSettlementPublishesOriginalRateOnlyOnRecovery()
        {
            var storage = new InMemoryKeyValueStorage();
            using var root = ResultScope(storage, new RewardRecorder(), new DelayedResultAds());
            var save = root.Resolve<ISaveService>();
            var model = root.Resolve<ProgressionModel>();
            int rate = 6;
            model.BindAdPolicy(root.Resolve<IPlayerSession>(), save, () => ResultAdPolicy.Resolve(rate, null, "", 100));
            var result = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
            storage.NextWrite = SaveCommitStatus.Indeterminate;
            Assert.AreEqual(OperationStatus.PendingRecovery, root.Resolve<IProgressionService>()
                .CompleteLevelAsync(result).GetAwaiter().GetResult().Status);
            Assert.IsNull(model.LastAdPolicy);
            Assert.Throws<InvalidOperationException>(() => model.BeginAttempt());
            rate = 2;
            storage.NextWrite = SaveCommitStatus.Committed;
            Assert.AreEqual(SaveCommitStatus.Committed, save.RecoverPending().Status);
            Assert.AreEqual(6, model.LastAdPolicy?.Multiplier);
            Assert.IsNull(model.AttemptAdPolicy);
            Assert.IsTrue(root.Resolve<IResultRewardService>().ClaimAdAsync(result.OutcomeId).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(60, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }

        [Test]
        public void Policy_CaptureRejectsProgressReplacementAndSupportsTypedAdapters()
        {
            var config = new CallbackConfig { TypedMultiplier = 7 };
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), config: config);
            var model = root.Resolve<ProgressionModel>();
            var progress = root.Resolve<IProgressionService>();
            model.BindAdPolicy(root.Resolve<IPlayerSession>(), root.Resolve<ISaveService>(),
                () => ResultAdPolicy.Resolve(3, 4, ResultAdPolicy.ReadOverride(config), 100));
            config.ReadMultiplier = () =>
            {
                config.ReadMultiplier = null;
                Assert.IsTrue(progress.CompleteLevelAsync(
                    new LevelOutcomeArgs(true, 10, "changed")).GetAwaiter().GetResult().Succeeded);
            };
            Assert.Throws<InvalidOperationException>(() => model.BeginAttempt());
            Assert.IsNull(model.AttemptAdPolicy);
            Assert.AreEqual(2, model.CurrentLevel.CurrentValue);
            model.BeginAttempt();
            Assert.AreEqual(7, model.AttemptAdPolicy?.Multiplier);
            config.ReadMultiplier = () => throw new InvalidOperationException("offline");
            model.BeginAttempt();
            Assert.AreEqual(4, model.AttemptAdPolicy?.Multiplier);
            Assert.AreEqual("unavailable", model.AttemptAdPolicy?.Fallback);
        }

        [Test]
        public void Policy_RejectsChangedOwnerDuringAndAfterCapture()
        {
            var session = new DecisionSession();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), session: session);
            var model = root.Resolve<ProgressionModel>();
            bool change = false;
            model.BindAdPolicy(session, root.Resolve<ISaveService>(), () =>
            {
                if (change) session.Generation++;
                return ResultAdPolicy.Resolve(4, 6, "", 100);
            });
            var id = model.BeginAttempt();
            Assert.AreEqual(6, model.AttemptAdPolicy.Value.Multiplier);
            change = true;
            Assert.Throws<InvalidOperationException>(() => model.BeginAttempt());
            Assert.IsNull(model.AttemptAdPolicy);
            Assert.IsFalse(root.Resolve<IProgressionService>().CompleteLevelAsync(
                new LevelOutcomeArgs(true, 10, id)).GetAwaiter().GetResult().Succeeded);
            Assert.IsNull(model.LastAdPolicy);
        }

        [Test]
        public void Decision_PreservedReceiptBlocksRewardAndInterstitialAfterReset()
        {
            var ads = new DelayedResultAds();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads);
            var progress = root.Resolve<IProgressionService>();
            var save = root.Resolve<ISaveService>();
            var reward = root.Resolve<IResultRewardService>();
            var win = new LevelOutcomeArgs(true, 10, "stable-result");
            Assert.IsTrue(progress.CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(reward.ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult().Succeeded);
            var owner = root.Resolve<IPlayerSession>().Current;
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(owner.Scope, save.CommittedSnapshot.epoch).Status);
            progress.CompleteLevel(true, 1);
            Assert.IsTrue(progress.CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(root.Resolve<IAdRewardHistory>().HasRewardedOperation("result:" + win.OutcomeId));
            var decide = root.Resolve<IResultDecisions>().ForResult(win);
            Assert.AreEqual("already_claimed", decide(false).Reason);
            Assert.AreEqual("already_claimed", decide(true).Reason);
            Assert.AreEqual(1, ads.Shows);
        }

        [TestCase(0L)]
        [TestCase(long.MaxValue / 2)]
        public void Decision_UnfulfillableBonusDoesNotDispatch(long coins)
        {
            var ads = new DelayedResultAds();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads);
            var win = new LevelOutcomeArgs(true, coins);
            Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
            var decide = root.Resolve<IResultDecisions>().ForResult(win);
            Assert.AreEqual(ResultAction.Skip, decide(false).Action);
            var result = root.Resolve<IResultRewardService>().ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.Rejected, result.Status);
            Assert.Zero(ads.Shows);
            Assert.AreEqual(coins, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }

        [Test]
        public void Decision_UnknownInterstitialReadinessCannotDispatch()
        {
            var ads = new DelayedResultAds();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads);
            var progress = root.Resolve<IProgressionService>();
            progress.CompleteLevel(true, 10);
            var loss = new LevelOutcomeArgs(false, 0);
            Assert.IsTrue(progress.CompleteLevelAsync(loss).GetAwaiter().GetResult().Succeeded);
            var decide = root.Resolve<IResultDecisions>().ForResult(loss);
            Assert.AreEqual("readiness_unknown", decide(true).Reason);
            Assert.AreEqual(ResultAction.Skip, decide(false).Action);
            root.Resolve<IMonetizationService>().ResetInterstitialCooldown();
            Assert.AreEqual("cooldown", decide(true).Reason);
            Assert.Zero(ads.Shows);
        }

        [Test]
        public void PostLevel_UsesSettledStageAndSkipsClaimedOutcomeAcrossRestart()
        {
            var storage = new InMemoryKeyValueStorage();
            using (var root = ResultScope(storage, new RewardRecorder(), new DelayedResultAds()))
            {
                var gate = (ResultRewardService)root.Resolve<IResultRewardService>();
                var progress = root.Resolve<IProgressionService>();
                Assert.IsFalse(gate.AllowsInterstitial("post_level"));
                Assert.IsTrue(gate.AllowsInterstitial("other"));
                progress.CompleteLevel(false, 0);
                Assert.IsFalse(gate.AllowsInterstitial("post_level"));
                progress.CompleteLevel(true, 10);
                Assert.IsFalse(gate.AllowsInterstitial("post_level"));
                progress.CompleteLevel(false, 0);
                Assert.IsTrue(gate.AllowsInterstitial("post_level"));
                var win = new LevelOutcomeArgs(true, 10);
                Assert.IsTrue(progress.CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
                Assert.IsTrue(gate.AllowsInterstitial("post_level"));
                Assert.IsTrue(gate.ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult().Succeeded);
                Assert.IsFalse(gate.AllowsInterstitial("post_level"));
                Assert.IsTrue(gate.AllowsInterstitial("other"));
            }
            using var restarted = ResultScope(storage, new RewardRecorder());
            var restored = (ResultRewardService)restarted.Resolve<IResultRewardService>();
            Assert.IsFalse(restored.AllowsInterstitial("post_level"));
            restarted.Resolve<IProgressionService>().CompleteLevel(true, 10);
            Assert.IsTrue(restored.AllowsInterstitial("post_level"));
        }

        [Test]
        public void Result_RunTicketSurvivesFailedCommitButCannotCrossRestartResetOrReplacement()
        {
            var storage = new InMemoryKeyValueStorage();
            string id;
            using (var root = ResultScope(storage, new RewardRecorder()))
            {
                var progress = root.Resolve<IProgressionService>();
                var model = root.Resolve<ProgressionModel>();
                int rate = 4;
                model.BindAdPolicy(root.Resolve<IPlayerSession>(), root.Resolve<ISaveService>(),
                    () => ResultAdPolicy.Resolve(rate, null, "", 100));
                var abandoned = model.BeginAttempt();
                rate = 5;
                id = model.BeginAttempt();
                Assert.AreEqual(OperationStatus.Rejected, progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, abandoned)).GetAwaiter().GetResult().Status);
                storage.NextWrite = SaveCommitStatus.NotCommitted;
                var result = new LevelOutcomeArgs(true, 50, id);
                Assert.IsFalse(progress.CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
                rate = 6;
                Assert.IsNull(model.LastAdPolicy);
                Assert.AreEqual(5, model.AttemptAdPolicy.Value.Multiplier);
                storage.NextWrite = SaveCommitStatus.Committed;
                Assert.IsTrue(progress.CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
                Assert.IsTrue(progress.CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(5, model.LastAdPolicy.Value.Multiplier);
                var next = new LevelOutcomeArgs(false, 0, model.BeginAttempt());
                Assert.AreEqual(6, model.AttemptAdPolicy.Value.Multiplier);
                Assert.AreEqual(5, model.LastAdPolicy.Value.Multiplier);
                Assert.IsTrue(progress.CompleteLevelAsync(next).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(50, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            }
            using var restarted = ResultScope(storage, new RewardRecorder());
            var service = restarted.Resolve<IProgressionService>();
            Assert.AreEqual(OperationStatus.Rejected, service.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, id)).GetAwaiter().GetResult().Status);
            var loaded = restarted.Resolve<ProgressionModel>();
            Assert.IsNull(loaded.LastAdPolicy);
            loaded.BindAdPolicy(restarted.Resolve<IPlayerSession>(), restarted.Resolve<ISaveService>(),
                () => ResultAdPolicy.Resolve(3, null, "", 100));
            var old = loaded.BeginAttempt();
            var save = restarted.Resolve<ISaveService>();
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(restarted.Resolve<IPlayerSession>().Current.Scope, save.CommittedSnapshot.epoch).Status);
            Assert.AreEqual(OperationStatus.Rejected, service.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, old)).GetAwaiter().GetResult().Status);
            Assert.IsNull(loaded.AttemptAdPolicy);
            Assert.AreNotEqual(old, restarted.Resolve<ProgressionModel>().BeginAttempt());
        }

        private InMemoryKeyValueStorage OldResult(int version, string fields = "", bool includeHistory = true)
        {
            var storage = new InMemoryKeyValueStorage();
            using (ResultScope(storage, new RewardRecorder())) { }
            var journal = new SnapshotJournal(storage, new TestPlayerSession().Current.Scope, SaveSettings.DefaultIntegritySalt);
            journal.Load();
            var snapshot = journal.CreateCandidate();
            var entry = snapshot.entries.Find(e => e.saveKey == "game.progression");
            entry.schemaVersion = version;
            entry.payload = "{\"version\":" + version + ",\"currentLevel\":2,\"highestUnlockedLevel\":2," +
                "\"lastOutcomeId\":\"old\",\"lastOutcomeWon\":true,\"lastOutcomeCoins\":10," +
                "\"externalOutcomes\":" + (includeHistory ? "[\"old\"]" : "null") + fields + "}";
            Assert.AreEqual(SaveCommitStatus.Committed, journal.Commit(snapshot).Status);
            return storage;
        }

        [Test]
        public void Promise_PartialLegacyHistoryDoesNotReopenAnOldId()
        {
            foreach (var version in new[] { 4, 5 })
            {
                var storage = OldResult(version, ",\"adRewardClaimed\":true", includeHistory: false);
                using (var root = ResultScope(storage, new RewardRecorder()))
                {
                    Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(
                        new LevelOutcomeArgs(true, 7, "new")).GetAwaiter().GetResult().Succeeded);
                }
                using var restart = ResultScope(storage, new RewardRecorder());
                var replay = restart.Resolve<IProgressionService>().CompleteLevelAsync(
                    new LevelOutcomeArgs(true, 10, "old")).GetAwaiter().GetResult();
                Assert.AreEqual(OperationStatus.Rejected, replay.Status);
                Assert.AreEqual(7, restart.Resolve<InventoryModel>().Get(ItemIds.Coin));
            }
        }

        [Test]
        public void Promise_FailedProviderCannotAuthorizeReplay()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds { Response = AdResult.Failed };
            var win = new LevelOutcomeArgs(true, 10, "ambiguous");
            OperationResult first;
            using (var root = ResultScope(storage, new RewardRecorder(), ads))
            {
                Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
                first = root.Resolve<IResultRewardService>().ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult();
            }
            ads.Response = AdResult.Rewarded;
            using var restart = ResultScope(storage, new RewardRecorder(), ads);
            var retry = restart.Resolve<IResultRewardService>().ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult();
            Assert.AreEqual(1, ads.Shows);
            Assert.AreEqual(OperationStatus.PendingRecovery, first.Status);
            Assert.AreEqual(OperationStatus.PendingRecovery, retry.Status);
            Assert.AreEqual("result:ambiguous", retry.Receipt);
            Assert.AreEqual(ResultAction.Skip, restart.Resolve<IResultDecisions>().ForResult(win)(false).Action);
            Assert.AreEqual(10, restart.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.Zero(restart.Resolve<QuestTrackerModel>().Quests[0].progress);
        }

        [Test]
        public void Promise_DefiniteRefusalCanRetryButCannotReprice()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds { Response = AdResult.Dismissed };
            using (var first = ResultScope(storage, new RewardRecorder(), ads))
            {
                var win = new LevelOutcomeArgs(true, 10, "declined");
                Assert.IsTrue(first.Resolve<IProgressionService>().CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
                var confirm = (IResultAdConfirmation)first.Resolve<IResultRewardService>();
                Assert.AreEqual(OperationStatus.Rejected, confirm.ConfirmAdAsync(win.OutcomeId, 3, default).GetAwaiter().GetResult().Status);
                Assert.AreEqual(10, first.Resolve<InventoryModel>().Get(ItemIds.Coin));
            }
            using var restart = ResultScope(storage, new RewardRecorder(), ads);
            restart.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "8" });
            var rewards = restart.Resolve<IResultRewardService>();
            Assert.AreEqual(3, rewards.AdMultiplier);
            ads.Response = AdResult.Rewarded;
            Assert.IsTrue(rewards.ClaimAdAsync("declined").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(2, ads.Shows);
            Assert.AreEqual(30, restart.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(1, restart.Resolve<QuestTrackerModel>().Quests[0].progress);
        }

        [Test]
        public void Promise_RecoveryWorksWhenAnotherSaveBlockedTheFirstDraft()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds { Delayed = new UniTaskCompletionSource<AdResult>() };
            using var root = ResultScope(storage, new RewardRecorder(), ads);
            var rewards = root.Resolve<IResultRewardService>();
            Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(
                new LevelOutcomeArgs(true, 10, "waiting")).GetAwaiter().GetResult().Succeeded);
            var claim = rewards.ClaimAdAsync("waiting");
            storage.NextWrite = SaveCommitStatus.Indeterminate;
            var other = root.Resolve<IEconomyService>().GrantAsync(new[] { new ItemStack(ItemIds.Gem, 1) }).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, other.Status);
            ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.AreEqual(OperationStatus.PendingRecovery, claim.GetAwaiter().GetResult().Status);
            storage.NextWrite = SaveCommitStatus.Committed;
            Assert.AreEqual(SaveCommitStatus.Committed, root.Resolve<ISaveService>().RecoverPending().Status);
            Assert.IsTrue(rewards.ClaimAdAsync("waiting").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, ads.Shows);
            Assert.AreEqual(30, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(1, root.Resolve<InventoryModel>().Get(ItemIds.Gem));
            Assert.AreEqual(1, root.Resolve<QuestTrackerModel>().Quests[0].progress);
        }

        [Test]
        public void Promise_OriginalIdCanRecoverAfterReplacementAndStop()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds { OnShow = () => storage.NextWrite = SaveCommitStatus.NotCommitted };
            using var root = ResultScope(storage, new RewardRecorder(), ads);
            var progress = root.Resolve<IProgressionService>();
            var rewards = root.Resolve<IResultRewardService>();
            Assert.IsTrue(progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 10, "prior")).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(OperationStatus.PendingRecovery, rewards.ClaimAdAsync("prior").GetAwaiter().GetResult().Status);
            storage.NextWrite = SaveCommitStatus.Committed;
            Assert.IsTrue(progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, "next")).GetAwaiter().GetResult().Succeeded);
            root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultRewardEnabled] = "false", [GameRemoteKeys.ResultAdMultiplier] = "9" });
            Assert.IsTrue(rewards.ClaimAdAsync("prior").GetAwaiter().GetResult().Succeeded);
            var writes = storage.Writes;
            Assert.IsTrue(rewards.ClaimAdAsync("prior").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(writes, storage.Writes);
            Assert.IsFalse(rewards.HasAdReward("next"));
            Assert.IsTrue(root.Resolve<IAdRewardHistory>().HasRewardedOperation("result:prior"));
            Assert.AreEqual(80, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(1, root.Resolve<QuestTrackerModel>().Quests[0].progress);
            Assert.AreEqual(1, ads.Shows);
        }

        [Test]
        public void Promise_StaleSessionCannotReadOrReservePreviousOwnersQuote()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds();
            var session = new DecisionSession();
            using var root = ResultScope(storage, new RewardRecorder(), ads, session);
            var model = root.Resolve<ProgressionModel>();
            model.BindAdPolicy(session, root.Resolve<ISaveService>(), () => ResultAdPolicy.Resolve(5, null, "", 100));
            var win = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
            Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
            var rewards = root.Resolve<IResultRewardService>();
            var writes = storage.Writes;
            session.Generation++;
            var claim = rewards.ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.Unavailable, claim.Status);
            Assert.IsNull(model.LastAdPolicy);
            Assert.Zero(rewards.AdMultiplier);
            Assert.AreEqual(ResultAction.Skip, root.Resolve<IResultDecisions>().ForResult(win)(false).Action);
            Assert.AreEqual(writes, storage.Writes);
            Assert.Zero(ads.Shows);
        }

        [Test]
        public void Promise_UnpricedV5MustNotRedispatch()
        {
            var ads = new DelayedResultAds();
            foreach (var v in new[] { 3, 4, 5 })
            {
                using var root = ResultScope(OldResult(v), new RewardRecorder(), ads);
                var rewards = root.Resolve<IResultRewardService>();
                var args = new LevelOutcomeArgs(true, 10, "old");
                Assert.AreEqual(OperationStatus.PendingRecovery, rewards.ClaimAdAsync("old").GetAwaiter().GetResult().Status);
                Assert.Zero(rewards.AdMultiplier);
                Assert.AreEqual(ResultAction.Skip, root.Resolve<IResultDecisions>().ForResult(args)(false).Action);
            }
            Assert.Zero(ads.Shows);
        }

        [Test]
        public void Promise_ReceiptWithoutProjectionCannotInventPriceOrPayAgain()
        {
            var storage = OldResult(5);
            var ads = new DelayedResultAds();
            using (var first = ResultScope(storage, new RewardRecorder(), ads))
            {
                var save = first.Resolve<ISaveService>();
                var batch = save.BeginBatch();
                first.Resolve<IAdRewardHistory>().PrepareRewarded(batch, "result:old");
                first.Resolve<IEconomyService>().PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 40) }, "previous");
                Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
            }
            using var root = ResultScope(storage, new RewardRecorder(), ads);
            var rewards = root.Resolve<IResultRewardService>();
            var outcome = new LevelOutcomeArgs(true, 10, "old");
            Assert.IsTrue(rewards.HasAdReward("old"));
            Assert.IsNull(((IClaimedResultMultiplier)rewards).GetClaimedMultiplier(outcome));
            Assert.Zero(rewards.AdMultiplier);
            Assert.AreEqual("already_claimed", root.Resolve<IResultDecisions>().ForResult(outcome)(false).Reason);
            Assert.IsTrue(rewards.ClaimAdAsync("old").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(40, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.Zero(ads.Shows);
        }

        [Test]
        public void Promise_RestartReplayAndRefusalUseIndependentSnapshots()
        {
            var storage = new InMemoryKeyValueStorage();
            LevelOutcomeArgs outcome;
            var rate = 3;
            using (var first = ResultScope(storage, new RewardRecorder()))
            {
                first.Resolve<IEconomyService>().Grant(ItemIds.Coin, 90);
                var model = first.Resolve<ProgressionModel>();
                var save = first.Resolve<ISaveService>();
                model.BindAdPolicy(first.Resolve<IPlayerSession>(), save,
                    () => ResultAdPolicy.Resolve(rate, null, "bad", 100));
                outcome = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
                rate = 5;
                var generation = save.CommittedSnapshot.generation;
                Assert.IsTrue(first.Resolve<IProgressionService>().CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(generation + 1, save.CommittedSnapshot.generation);
                Assert.AreEqual(100, first.Resolve<InventoryModel>().Get(ItemIds.Coin));
            }
            foreach (var success in new[] { false, true })
            {
                var ads = new DelayedResultAds { Response = success ? AdResult.Rewarded : AdResult.Dismissed };
                using var root = ResultScope(storage.CopySnapshot(), new RewardRecorder(), ads);
                var model = root.Resolve<ProgressionModel>();
                var save = root.Resolve<ISaveService>();
                model.BindAdPolicy(root.Resolve<IPlayerSession>(), save, () => ResultAdPolicy.Resolve(rate, null, "", 100));
                var progress = root.Resolve<IProgressionService>();
                var rewards = root.Resolve<IResultRewardService>();
                var wallet = root.Resolve<InventoryModel>();
                var generation = save.CommittedSnapshot.generation;
                for (int i = 0; i < 2; i++)
                    Assert.IsTrue(progress.CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(OperationStatus.Rejected, progress.CompleteLevelAsync(
                    new LevelOutcomeArgs(true, 11, outcome.OutcomeId)).GetAwaiter().GetResult().Status);
                Assert.AreEqual(generation, save.CommittedSnapshot.generation);
                Assert.AreEqual(30, outcome.BaseCoins * rewards.AdMultiplier);
                Assert.AreEqual("table", model.LastAdPolicy?.Source);
                Assert.AreEqual(1, model.LastAdPolicy?.Revision);
                Assert.AreEqual("invalid_format", model.LastAdPolicy?.Fallback);
                Assert.AreEqual(success, rewards.ClaimAdAsync(outcome.OutcomeId).GetAwaiter().GetResult().Succeeded);
                if (success) Assert.IsTrue(rewards.ClaimAdAsync(outcome.OutcomeId).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(1, ads.Shows);
                Assert.AreEqual(success ? 120 : 100, wallet.Get(ItemIds.Coin));
                Assert.AreEqual(success ? 1 : 0, root.Resolve<QuestTrackerModel>().Quests[0].progress);
                if (!success) continue;
                var next = new LevelOutcomeArgs(true, 10, model.BeginAttempt());
                Assert.IsTrue(progress.CompleteLevelAsync(next).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(130, wallet.Get(ItemIds.Coin));
                Assert.IsTrue(rewards.ClaimAdAsync(next.OutcomeId).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(170, wallet.Get(ItemIds.Coin));
            }
        }

        [Test]
        public void Promise_ImportsRespectAmountThenRateThenKnownRevision()
        {
            void Check(string fields, long extra, int shows)
            {
                var storage = OldResult(5, ",\"adTerms\":{\"neverDispatched\":true," + fields + "}");
                var ads = new DelayedResultAds();
                using (var root = ResultScope(storage, new RewardRecorder(), ads))
                {
                    var rewards = root.Resolve<IResultRewardService>();
                    var claim = rewards.ClaimAdAsync("old").GetAwaiter().GetResult();
                    Assert.AreEqual(shows > 0, claim.Succeeded);
                    Assert.AreEqual(extra, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
                }
                using var again = ResultScope(storage, new RewardRecorder(), ads);
                Assert.AreEqual(shows > 0, again.Resolve<IResultRewardService>().ClaimAdAsync("old").GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(shows, ads.Shows);
                Assert.AreEqual(extra, again.Resolve<InventoryModel>().Get(ItemIds.Coin));
            }
            Check("\"hasExtra\":true,\"extra\":40,\"multiplier\":3", 40, 1);
            Check("\"hasExtra\":true,\"extra\":0,\"multiplier\":5", 0, 0);
            Check("\"multiplier\":5,\"source\":\"code\",\"revision\":1", 40, 1);
            Check("\"source\":\"code\",\"revision\":1", 20, 1);
            var provider = new DelayedResultAds();
            using var claimed = ResultScope(OldResult(5, ",\"adRewardClaimed\":true"), new RewardRecorder(), provider);
            Assert.IsTrue(claimed.Resolve<IResultRewardService>().ClaimAdAsync("old").GetAwaiter().GetResult().Succeeded);
            Assert.Zero(claimed.Resolve<IResultRewardService>().AdMultiplier);
            Assert.Zero(provider.Shows);
        }

        [Test]
        public void Promise_ConfirmationMustMatchAndCommitBeforeDisplay()
        {
            foreach (var fault in new[] { SaveCommitStatus.NotCommitted, SaveCommitStatus.Indeterminate })
            {
                var storage = OldResult(5, ",\"adTerms\":{\"neverDispatched\":true}");
                var ads = new DelayedResultAds();
                using var root = ResultScope(storage, new RewardRecorder(), ads);
                var rewards = root.Resolve<IResultRewardService>();
                var confirm = (IResultAdConfirmation)rewards;
                Assert.AreEqual(3, rewards.AdMultiplier);
                root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                    { [GameRemoteKeys.ResultAdMultiplier] = "5" });
                Assert.AreEqual("confirmation_required", rewards.ClaimAdAsync("old").GetAwaiter().GetResult().Reason);
                Assert.AreEqual("offer_changed", confirm.ConfirmAdAsync("old", 3, default).GetAwaiter().GetResult().Reason);
                Assert.AreEqual(5, rewards.AdMultiplier);
                storage.NextWrite = fault;
                Assert.IsFalse(confirm.ConfirmAdAsync("old", 5, default).GetAwaiter().GetResult().Succeeded);
                storage.NextWrite = SaveCommitStatus.Committed;
                Assert.Zero(ads.Shows);
                Assert.Zero(root.Resolve<InventoryModel>().Get(ItemIds.Coin));
                if (fault == SaveCommitStatus.Indeterminate)
                {
                    Assert.AreEqual(SaveCommitStatus.Committed, root.Resolve<ISaveService>().RecoverPending().Status);
                    Assert.AreEqual(OperationStatus.PendingRecovery, rewards.ClaimAdAsync("old").GetAwaiter().GetResult().Status);
                    Assert.Zero(ads.Shows);
                }
                else
                {
                    Assert.IsTrue(confirm.ConfirmAdAsync("old", 5, default).GetAwaiter().GetResult().Succeeded);
                    Assert.AreEqual(1, ads.Shows);
                    Assert.AreEqual(40, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
                }
            }
        }

        [Test]
        public void Promise_InterruptedDispatchIsNotProofAndCannotReplayAfterReset()
        {
            var ads = new DelayedResultAds { Delayed = new UniTaskCompletionSource<AdResult>() };
            var storage = new InMemoryKeyValueStorage();
            var win = new LevelOutcomeArgs(true, 10, "interrupted");
            using var root = ResultScope(storage, new RewardRecorder(), ads);
            var progress = root.Resolve<IProgressionService>();
            Assert.IsTrue(progress.CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
            var claim = root.Resolve<IResultRewardService>().ClaimAdAsync(win.OutcomeId);
            Assert.AreEqual(1, ads.Shows);
            var copy = storage.CopySnapshot();
            Assert.IsTrue(progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 20)).GetAwaiter().GetResult().Succeeded);
            var dispatch = root.Resolve<ISaveService>().CommittedSnapshot.entries.Find(e => e.saveKey == "game.result_dispatches");
            Assert.IsFalse(dispatch.syncEligible);
            var saved = UnityEngine.JsonUtility.FromJson<ResultDispatches>(dispatch.payload).pending[0];
            Assert.AreEqual("result:interrupted", saved.operationId);
            Assert.AreEqual(20, saved.terms.extra);
            root.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "9", [GameRemoteKeys.ResultRewardEnabled] = "false" });
            ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.IsTrue(claim.GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(50, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            using var crash = ResultScope(copy, new RewardRecorder(), ads);
            var rewards = crash.Resolve<IResultRewardService>();
            var save = crash.Resolve<ISaveService>();
            Assert.IsFalse(((ResultDecisions)crash.Resolve<IResultDecisions>()).CaptureAdGuard("result_x3")());
            Assert.AreEqual(OperationStatus.PendingRecovery, rewards.ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult().Status);
            Assert.AreEqual(10, crash.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(crash.Resolve<IPlayerSession>().Current.Scope,
                save.CommittedSnapshot.epoch).Status);
            Assert.IsTrue(crash.Resolve<IProgressionService>().CompleteLevelAsync(win).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(OperationStatus.PendingRecovery, rewards.ClaimAdAsync(win.OutcomeId).GetAwaiter().GetResult().Status);
            crash.Resolve<IRemoteConfigService>().ApplyOverrides(new System.Collections.Generic.Dictionary<string, string>
                { [GameRemoteKeys.ResultAdMultiplier] = "9" });
            Assert.Zero(rewards.AdMultiplier, "An unresolved external ID cannot advertise a fresh price after reset.");
            Assert.AreEqual(ResultAction.Skip, crash.Resolve<IResultDecisions>().ForResult(win)(false).Action);
            Assert.AreEqual(1, ads.Shows);
        }

        [Test]
        public void Promise_AdapterExceptionLeavesOriginalOperationPending()
        {
            var ads = new DelayedResultAds { OnShow = () => throw new InvalidOperationException("lost response") };
            var storage = new InMemoryKeyValueStorage();
            using (var root = ResultScope(storage, new RewardRecorder(), ads))
            {
                Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(
                    new LevelOutcomeArgs(true, 10, "lost")).GetAwaiter().GetResult().Succeeded);
                var result = root.Resolve<IResultRewardService>().ClaimAdAsync("lost").GetAwaiter().GetResult();
                Assert.AreEqual(OperationStatus.PendingRecovery, result.Status);
                Assert.AreEqual("result:lost", result.Receipt);
            }
            using var restart = ResultScope(storage, new RewardRecorder(), ads);
            Assert.AreEqual(OperationStatus.PendingRecovery, restart.Resolve<IResultRewardService>()
                .ClaimAdAsync("lost").GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, ads.Shows);
            Assert.AreEqual(10, restart.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.Zero(restart.Resolve<QuestTrackerModel>().Quests[0].progress);
        }

        [Test]
        public void Promise_OverflowKeepsBaseAndDisablesBonusAcrossRestart()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds();
            const long coins = long.MaxValue / 2;
            string id;
            using (var root = ResultScope(storage, new RewardRecorder(), ads))
            {
                var model = root.Resolve<ProgressionModel>();
                model.BindAdPolicy(root.Resolve<IPlayerSession>(), root.Resolve<ISaveService>(),
                    () => ResultAdPolicy.Resolve(3, null, "", 100));
                id = model.BeginAttempt();
                Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(
                    new LevelOutcomeArgs(true, coins, id)).GetAwaiter().GetResult().Succeeded);
            }
            using var restart = ResultScope(storage, new RewardRecorder(), ads);
            var entry = restart.Resolve<ISaveService>().CommittedSnapshot.entries.Find(e => e.saveKey == "game.progression");
            Assert.AreEqual(6, entry.schemaVersion);
            Assert.AreEqual("bonus_overflow", UnityEngine.JsonUtility.FromJson<ProgressionSaveDto>(entry.payload).adTerms.reason);
            Assert.AreEqual(OperationStatus.Rejected, restart.Resolve<IResultRewardService>().ClaimAdAsync(id).GetAwaiter().GetResult().Status);
            Assert.AreEqual(coins, restart.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.Zero(ads.Shows);
        }

        [Test]
        public void Result_V3UpgradePreservesLastClaimAndRejectsReplayAfterAnotherResult()
        {
            var storage = new InMemoryKeyValueStorage();
            using (ResultScope(storage, new RewardRecorder())) { }
            var journal = new SnapshotJournal(storage, new TestPlayerSession().Current.Scope, SaveSettings.DefaultIntegritySalt);
            journal.Load();
            var snapshot = journal.CreateCandidate();
            var entry = snapshot.entries.Find(e => e.saveKey == "game.progression");
            entry.schemaVersion = 3;
            entry.payload = @"{""version"":3,""currentLevel"":2,""highestUnlockedLevel"":2,""lastOutcomeId"":""old"",""lastOutcomeWon"":true,""lastOutcomeCoins"":5,""adRewardClaimed"":true}";
            Assert.AreEqual(SaveCommitStatus.Committed, journal.Commit(snapshot).Status);
            using var root = ResultScope(storage, new RewardRecorder());
            Assert.IsTrue(root.Resolve<IResultRewardService>().HasAdReward("old"));
            var progress = root.Resolve<IProgressionService>();
            Assert.IsTrue(progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 7, "new")).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(OperationStatus.Rejected, progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 5, "old")).GetAwaiter().GetResult().Status);
            Assert.AreEqual(7, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }

        [Test]
        public void Admission_RestartRetainsOnePaidEntryUntilGameplayAcceptsIt()
        {
            var storage = new InMemoryKeyValueStorage();
            string ticket;
            using (var root = ResultScope(storage, new RewardRecorder()))
            {
                root.Resolve<IEconomyService>().Grant(ItemIds.Energy, 10);
                var admission = (ILevelAdmission)root.Resolve<IProgressionService>();
                Assert.IsTrue(admission.Reserve(5).Succeeded);
                ticket = admission.PendingEntry;
                Assert.IsNotEmpty(ticket);
            }
            using var restarted = ResultScope(storage, new RewardRecorder());
            var resumed = (ILevelAdmission)restarted.Resolve<IProgressionService>();
            Assert.AreEqual(ticket, resumed.PendingEntry);
            Assert.IsTrue(resumed.Reserve(8).Succeeded);
            Assert.IsFalse(resumed.Consume("stale").Succeeded);
            var model = restarted.Resolve<ProgressionModel>();
            var attempt = model.BeginAttempt();
            Assert.IsTrue(resumed.Consume(ticket).Succeeded);
            Assert.IsFalse(resumed.Consume(ticket).Succeeded);
            Assert.AreEqual(5, restarted.Resolve<InventoryModel>().Get(ItemIds.Energy));
            Assert.IsTrue(restarted.Resolve<IProgressionService>().CompleteLevelAsync(
                new LevelOutcomeArgs(true, 20, attempt)).GetAwaiter().GetResult().Succeeded);
        }

        [Test]
        public void Result_InterleavedReplayAfterRestartCannotPayOrReplaceLatestOutcome()
        {
            var storage = new InMemoryKeyValueStorage();
            var a = new LevelOutcomeArgs(true, 50, "A");
            var b = new LevelOutcomeArgs(true, 50, "B");
            using (var root = ResultScope(storage, new RewardRecorder()))
            {
                var progress = root.Resolve<IProgressionService>();
                Assert.IsTrue(progress.CompleteLevelAsync(a).GetAwaiter().GetResult().Succeeded);
                Assert.IsTrue(progress.CompleteLevelAsync(b).GetAwaiter().GetResult().Succeeded);
            }
            using var restarted = ResultScope(storage, new RewardRecorder());
            var writes = storage.Writes;
            var service = restarted.Resolve<IProgressionService>();
            Assert.AreEqual(OperationStatus.Rejected, service.CompleteLevelAsync(a).GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.Rejected, service.CompleteLevelAsync(new LevelOutcomeArgs(true, 99, "A")).GetAwaiter().GetResult().Status);
            Assert.AreEqual(100, restarted.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(3, restarted.Resolve<ProgressionModel>().CurrentLevel.CurrentValue);
            Assert.IsTrue(service.CompleteLevelAsync(b).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(writes, storage.Writes);
        }

        [Test]
        public void Result_ConfirmedAdSurvivesWriteRejectionAndNextOutcome()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds();
            using var root = ResultScope(storage, new RewardRecorder(), ads);
            var progress = root.Resolve<IProgressionService>();
            var rewards = root.Resolve<IResultRewardService>();
            Assert.IsTrue(progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, "A")).GetAwaiter().GetResult().Succeeded);
            ads.OnShow = () => { ads.OnShow = null; storage.NextWrite = SaveCommitStatus.NotCommitted; };
            Assert.IsFalse(rewards.ClaimAdAsync("A").GetAwaiter().GetResult().Succeeded);
            storage.NextWrite = SaveCommitStatus.Committed;
            Assert.IsTrue(progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 80, "B")).GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(rewards.ClaimAdAsync("B").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(390, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(2, ads.Shows);
            Assert.AreEqual(2, root.Resolve<QuestTrackerModel>().Quests[0].progress);
            Assert.IsTrue(rewards.HasAdReward("B"));
            Assert.IsTrue(root.Resolve<MonetizationModel>().HasRewardedOperation("result:A"));
        }

        [Test]
        public void Result_LateAdForPreviousOutcomeStillCommitsOnceWithoutBlockingNextReward()
        {
            var ads = new DelayedResultAds { Delayed = new UniTaskCompletionSource<AdResult>() };
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads);
            var progress = root.Resolve<IProgressionService>(); var rewards = root.Resolve<IResultRewardService>();
            var first = new LevelOutcomeArgs(true, 50); var second = new LevelOutcomeArgs(true, 50);
            Assert.IsTrue(progress.CompleteLevelAsync(first).GetAwaiter().GetResult().Succeeded);
            var late = rewards.ClaimAdAsync(first.OutcomeId);
            Assert.IsTrue(progress.CompleteLevelAsync(second).GetAwaiter().GetResult().Succeeded);
            ads.Delayed.TrySetResult(AdResult.Rewarded); Assert.IsTrue(late.GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(200, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.IsFalse(rewards.HasAdReward(second.OutcomeId));
            ads.Delayed = null;
            Assert.IsTrue(rewards.ClaimAdAsync(second.OutcomeId).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(300, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(2, root.Resolve<QuestTrackerModel>().Quests[0].progress);
        }
        private sealed class CallbackConfig : IRemoteConfigService
        {
            public Action ReadMultiplier, ReadSwitch;
            public int? TypedMultiplier;
            public bool IsFetched => true;
            public UniTask FetchAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
            public void ApplyOverrides(System.Collections.Generic.IReadOnlyDictionary<string, string> overrides) { }
            public string GetString(string key, string defaultValue = "") => defaultValue;
            public float GetFloat(string key, float defaultValue = 0f) => defaultValue;
            public int GetInt(string key, int defaultValue = 0) { ReadMultiplier?.Invoke(); return TypedMultiplier ?? defaultValue; }
            public bool GetBool(string key, bool defaultValue = false) { ReadSwitch?.Invoke(); return defaultValue; }
        }

        [TestCase("replacement")]
        [TestCase("reset")]
        [TestCase("guard")]
        public void Result_ClaimCannotMoveToAnotherOutcomeDuringPolicyRead(string change)
        {
            var config = new CallbackConfig();
            var ads = new DelayedResultAds();
            using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads, config: config);
            var save = root.Resolve<ISaveService>();
            var progress = root.Resolve<IProgressionService>();
            var first = new LevelOutcomeArgs(true, 10, "first");
            Assert.IsTrue(progress.CompleteLevelAsync(first).GetAwaiter().GetResult().Succeeded);
            void Replace()
            {
                config.ReadMultiplier = config.ReadSwitch = null;
                if (change == "reset")
                {
                    var owner = root.Resolve<IPlayerSession>().Current;
                    Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(owner.Scope, save.CommittedSnapshot.epoch).Status);
                }
                var next = change == "reset" ? first : new LevelOutcomeArgs(true, 20, "second");
                Assert.IsTrue(progress.CompleteLevelAsync(next).GetAwaiter().GetResult().Succeeded);
            }
            var switchReads = 0;
            if (change == "guard") config.ReadSwitch = () => { if (++switchReads == 2) Replace(); };
            else config.ReadMultiplier = Replace;
            var result = root.Resolve<IResultRewardService>().ClaimAdAsync(first.OutcomeId).GetAwaiter().GetResult();
            Assert.Zero(ads.Shows);
            Assert.IsFalse(result.Succeeded);
            if (change == "guard") Assert.AreEqual(2, switchReads, "Replacement must occur inside the final guard.");
            // Progress resets preserve the wallet. Both base settlements remain, without a bonus.
            Assert.AreEqual(change == "reset" ? 20 : 30, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.Zero(root.Resolve<QuestTrackerModel>().Quests[0].progress);
            Assert.Zero(root.Resolve<IAdRewardHistory>().RewardedAdsWatched.CurrentValue);
        }

        [Test]
        public void Result_LostAcknowledgementRestartsWithOneCompleteReward()
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds();
            const string id = "lost-ack";
            InMemoryKeyValueStorage interrupted;
            OperationStatus retry;
            using (var root = ResultScope(storage, new RewardRecorder(), ads))
            {
                var outcome = new LevelOutcomeArgs(true, 50, id);
                Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
                ads.OnShow = () => storage.NextWrite = SaveCommitStatus.Indeterminate;
                var rewards = root.Resolve<IResultRewardService>();
                var pending = rewards.ClaimAdAsync(id).GetAwaiter().GetResult();
                storage.NextWrite = SaveCommitStatus.Committed;
                Assert.AreEqual(OperationStatus.PendingRecovery, pending.Status);
                retry = rewards.ClaimAdAsync(id).GetAwaiter().GetResult().Status;
                Assert.AreEqual(50, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
                Assert.Zero(root.Resolve<QuestTrackerModel>().Quests[0].progress);
                // Copy before normal disposal can recover or flush the original store.
                interrupted = storage.CopySnapshot();
                Assert.AreEqual(SaveCommitStatus.Committed, root.Resolve<ISaveService>().RecoverPending().Status);
            }
            using var restart = ResultScope(interrupted, new RewardRecorder(), ads);
            var writes = interrupted.Writes;
            var service = restart.Resolve<IResultRewardService>();
            Assert.IsTrue(service.HasAdReward(id));
            Assert.IsTrue(service.ClaimAdAsync(id).GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(restart.Resolve<IAdRewardHistory>().HasRewardedOperation("result:" + id));
            Assert.AreEqual(150, restart.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(1, restart.Resolve<QuestTrackerModel>().Quests[0].progress);
            Assert.AreEqual(writes, interrupted.Writes);
            Assert.AreEqual(1, ads.Shows);
            Assert.AreEqual(OperationStatus.PendingRecovery, retry);
        }

        [Test]
        public void Result_MissingQuestDependencyFailsBeforeDispatch()
        {
            var ads = new DelayedResultAds();
            var error = Assert.Throws<VContainerException>(() =>
            {
                using var root = ResultScope(new InMemoryKeyValueStorage(), new RewardRecorder(), ads, installQuests: false);
                root.Resolve<IResultRewardService>();
            });
            StringAssert.Contains(nameof(IQuestService), error.Message);
            Assert.Zero(ads.Shows);
        }

        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Result_ClaimRecoversAsOneBatchAcrossRestart(SaveCommitStatus fault)
        {
            var storage = new InMemoryKeyValueStorage();
            var ads = new DelayedResultAds();
            const string id = "atomic";
            void Check(IObjectResolver root, bool claimed)
            {
                Assert.AreEqual(claimed, root.Resolve<IResultRewardService>().HasAdReward(id));
                Assert.AreEqual(claimed, root.Resolve<IAdRewardHistory>().HasRewardedOperation("result:" + id));
                Assert.AreEqual(claimed ? 150 : 50, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
                Assert.AreEqual(claimed ? 1 : 0, root.Resolve<QuestTrackerModel>().Quests[0].progress);
                Assert.AreEqual(1, ads.Shows);
            }

            using (var root = ResultScope(storage, new RewardRecorder(), ads))
            {
                var save = root.Resolve<ISaveService>();
                var service = root.Resolve<IResultRewardService>();
                var outcome = new LevelOutcomeArgs(true, 50, id);
                Assert.IsTrue(root.Resolve<IProgressionService>().CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
                var generation = save.CommittedSnapshot.generation;
                ads.OnShow = () => storage.NextWrite = fault;
                var pending = service.ClaimAdAsync(id).GetAwaiter().GetResult();
                Assert.AreEqual(OperationStatus.PendingRecovery, pending.Status);
                Assert.AreEqual(generation + 1, save.CommittedSnapshot.generation);
                Check(root, false);
                storage.NextWrite = SaveCommitStatus.Committed;
                if (fault == SaveCommitStatus.Indeterminate)
                {
                    Assert.IsTrue(save.RecoveryRequired);
                    Assert.IsFalse(service.ClaimAdAsync(id).GetAwaiter().GetResult().Succeeded);
                    Assert.AreEqual(SaveCommitStatus.Committed, save.RecoverPending().Status);
                }
                else
                {
                    Assert.IsTrue(service.ClaimAdAsync(id).GetAwaiter().GetResult().Succeeded);
                }
                Assert.AreEqual(generation + 2, save.CommittedSnapshot.generation);
                Check(root, true);
            }

            using var reopened = ResultScope(storage, new RewardRecorder(), ads);
            var writes = storage.Writes;
            Assert.IsTrue(reopened.Resolve<IResultRewardService>().ClaimAdAsync(id).GetAwaiter().GetResult().Succeeded);
            Check(reopened, true);
            Assert.AreEqual(writes, storage.Writes);
        }

        [Test]
        public void Result_AdClaimAndQuestPersistOnceAcrossWindowReopenAndRestart()
        {
            var storage = new InMemoryKeyValueStorage(); var outcome = new LevelOutcomeArgs(true, 50);
            using (var root = ResultScope(storage, new RewardRecorder()))
            {
                var progress = root.Resolve<IProgressionService>();
                Assert.IsTrue(progress.CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
                Assert.IsTrue(progress.CompleteLevelAsync(outcome).GetAwaiter().GetResult().Succeeded);
                var rewards = root.Resolve<IResultRewardService>();
                Assert.IsTrue(rewards.ClaimAdAsync(outcome.OutcomeId).GetAwaiter().GetResult().Succeeded);
                Assert.IsTrue(rewards.ClaimAdAsync(outcome.OutcomeId).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(150, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
                Assert.AreEqual(1, root.Resolve<QuestTrackerModel>().Quests[0].progress);
            }
            using var restarted = ResultScope(storage, new RewardRecorder());
            Assert.IsTrue(restarted.Resolve<IResultRewardService>().HasAdReward(outcome.OutcomeId));
            Assert.AreEqual(150, restarted.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Result_ShareRewardAndClaimRecoverTogetherWithoutAnotherShare(SaveCommitStatus fault)
        {
            var storage = new InMemoryKeyValueStorage(); var recorder = new RewardRecorder();
            using var root = ResultScope(storage, recorder); var outcome = new LevelOutcomeArgs(true, 50);
            root.Resolve<IProgressionService>().CompleteLevelAsync(outcome).GetAwaiter().GetResult();
            var rewards = root.Resolve<IResultRewardService>(); storage.NextWrite = fault;
            Assert.IsFalse(rewards.ShareAsync(outcome.OutcomeId, "test").GetAwaiter().GetResult().Succeeded);
            Assert.IsFalse(rewards.HasShareReward(outcome.OutcomeId)); Assert.AreEqual(50, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            storage.NextWrite = SaveCommitStatus.Committed;
            if (root.Resolve<ISaveService>().RecoveryRequired) root.Resolve<ISaveService>().RecoverPending();
            Assert.IsTrue(rewards.ShareAsync(outcome.OutcomeId, "test").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, recorder.Shares); Assert.AreEqual(80, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
        }
        [Test]
        public void Result_LateShareAfterResetCannotRewardNewEpoch()
        {
            var recorder = new RewardRecorder { Delayed = new UniTaskCompletionSource<bool>() };
            using var root = ResultScope(new InMemoryKeyValueStorage(), recorder); var outcome = new LevelOutcomeArgs(true, 50);
            root.Resolve<IProgressionService>().CompleteLevelAsync(outcome).GetAwaiter().GetResult();
            var pending = root.Resolve<IResultRewardService>().ShareAsync(outcome.OutcomeId, "test");
            var save = root.Resolve<ISaveService>();
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(root.Resolve<IPlayerSession>().Current.Scope, save.CommittedSnapshot.epoch).Status);
            recorder.Delayed.TrySetResult(true);
            Assert.AreEqual(OperationStatus.Unavailable, pending.GetAwaiter().GetResult().Status);
            Assert.IsFalse(root.Resolve<IResultRewardService>().HasShareReward(outcome.OutcomeId));
        }
    }
}
