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
            public bool IsRewardedReady(string p = "default") => true;
            public UniTask<AdResult> ShowRewardedAsync(string p = "default", CancellationToken cancellationToken = default)
            { Shows++; return Delayed?.Task ?? UniTask.FromResult(AdResult.Rewarded); }
            public UniTask<AdResult> ShowInterstitialAsync(string p = "default", CancellationToken cancellationToken = default) => UniTask.FromResult(AdResult.Dismissed);
            public UniTask<AdResult> TryShowInterstitialAsync(string p = "default", CancellationToken cancellationToken = default) => ShowInterstitialAsync(p, cancellationToken);
            public void ShowBanner(string p = "default") { }
            public void HideBanner() { }
        }
        private IObjectResolver ResultScope(InMemoryKeyValueStorage storage, RewardRecorder recorder, IAdsService ads = null)
        {
            var b = new ContainerBuilder(); new CoreInstaller().Install(b);
            var platform = new PlatformSettings { mockAdDelaySeconds = 0 };
            new PlatformInstaller(platform).Install(b);
            b.Register<HCGF.Platform.IAdsService>(r => new AdsService(new MockAdProvider(platform), r.Resolve<HCGF.Core.Events.IEventBus>(), r.Resolve<IAnalyticsService>(), platform), Lifetime.Singleton);
            if (ads != null) b.RegisterInstance<IAdsService>(ads);
            b.RegisterInstance<IKeyValueStorage>(storage); b.RegisterInstance<ISaveSnapshotStore>(storage);
            b.RegisterInstance<IPlayerSession>(new TestPlayerSession()); b.RegisterInstance<IGameRecorderService>(recorder);
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(b);
            new EconomyInstaller(new EconomySettings { initialItems = Array.Empty<ItemStack>(), regenRules = Array.Empty<RegenRule>() }).Install(b);
            new QuestInstaller(new QuestSettings { dailyQuests = new[] { new QuestDefinition { id = "watch_ad", target = 3 } } }).Install(b);
            b.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            new MonetizationInstaller().Install(b); b.RegisterSaveable<ProgressionModel>();
            b.Register<ProgressionService>(Lifetime.Singleton).As<IProgressionService>();
            b.Register<ResultRewardService>(Lifetime.Singleton).As<IResultRewardService>();
            var root = b.Build(); root.Resolve<ISaveService>().LoadAll(); return root;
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
                var abandoned = model.BeginAttempt();
                id = model.BeginAttempt();
                Assert.AreEqual(OperationStatus.Rejected, progress.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, abandoned)).GetAwaiter().GetResult().Status);
                storage.NextWrite = SaveCommitStatus.NotCommitted;
                var result = new LevelOutcomeArgs(true, 50, id);
                Assert.IsFalse(progress.CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
                storage.NextWrite = SaveCommitStatus.Committed;
                Assert.IsTrue(progress.CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
                Assert.IsTrue(progress.CompleteLevelAsync(result).GetAwaiter().GetResult().Succeeded);
                var next = new LevelOutcomeArgs(false, 0, model.BeginAttempt());
                Assert.IsTrue(progress.CompleteLevelAsync(next).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(50, root.Resolve<InventoryModel>().Get(ItemIds.Coin));
            }
            using var restarted = ResultScope(storage, new RewardRecorder());
            var service = restarted.Resolve<IProgressionService>();
            Assert.AreEqual(OperationStatus.Rejected, service.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, id)).GetAwaiter().GetResult().Status);
            var old = restarted.Resolve<ProgressionModel>().BeginAttempt();
            var save = restarted.Resolve<ISaveService>();
            Assert.AreEqual(SaveCommitStatus.Committed, save.ResetProgress(restarted.Resolve<IPlayerSession>().Current.Scope, save.CommittedSnapshot.epoch).Status);
            Assert.AreEqual(OperationStatus.Rejected, service.CompleteLevelAsync(new LevelOutcomeArgs(true, 50, old)).GetAwaiter().GetResult().Status);
            Assert.AreNotEqual(old, restarted.Resolve<ProgressionModel>().BeginAttempt());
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
            storage.NextWrite = SaveCommitStatus.NotCommitted;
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
