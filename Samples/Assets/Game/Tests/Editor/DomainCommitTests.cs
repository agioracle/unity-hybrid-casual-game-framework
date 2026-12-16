using System;
using System.Threading;
using Game.Core;
using Game.Features.HeroUpgrade;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using NUnit.Framework;
using VContainer;

namespace Game.Tests
{
    public sealed partial class GameEditModeTests
    {
        private IObjectResolver DomainScope(InMemoryKeyValueStorage storage)
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings()).Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(storage);
            builder.RegisterInstance<ISaveSnapshotStore>(storage);
            builder.RegisterInstance<HCGF.Core.Identity.IPlayerSession>(new TestPlayerSession());
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(builder);
            new EconomyInstaller(new EconomySettings { initialItems = new[] { new ItemStack(ItemIds.Coin, 100), new ItemStack(ItemIds.Gem, 5) }, regenRules = Array.Empty<RegenRule>() }).Install(builder);
            new CheckInInstaller().Install(builder);
            new QuestInstaller(new QuestSettings { dailyQuests = new[] { new QuestDefinition { id = "spend_coins", target = 40 } } }).Install(builder);
            builder.RegisterSaveable<HeroUpgradeModel>();
            builder.Register<HeroUpgradeService>(Lifetime.Singleton).As<IHeroUpgradeService>();
            var resolver = builder.Build(); resolver.Resolve<ISaveService>().LoadAll(); return resolver;
        }
        [Test]
        public void PendingCommit_DefersForegroundRolloverUntilConfirmed()
        {
            var storage = new InMemoryKeyValueStorage();
            using var root = DomainScope(storage);
            var save = root.Resolve<ISaveService>();
            var clock = root.Resolve<ITimeService>();
            var quests = root.Resolve<QuestTrackerModel>();
            root.Resolve<IQuestService>().Advance("spend_coins", 10);
            var batch = save.BeginBatch();
            root.Resolve<IEconomyService>().PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 1) });
            storage.NextWrite = SaveCommitStatus.Indeterminate;
            Assert.AreEqual(SaveCommitStatus.Indeterminate, save.Commit(batch).Status);
            clock.SyncServerTime(clock.UtcNowSeconds + 86400);
            root.Resolve<IEventBus>().Publish(new AppPauseEvent(false));
            Assert.AreEqual(10, quests.Quests[0].progress);
            storage.NextWrite = SaveCommitStatus.Committed;
            Assert.AreEqual(SaveCommitStatus.Committed, save.RecoverPending().Status);
            Assert.IsTrue(quests.IsDirty);
            Assert.AreEqual(0, quests.Quests[0].progress);
        }

        [Test]
        public void CancellingLocalObserver_DoesNotCancelTheOwnedWrite()
        {
            var storage = new InMemoryKeyValueStorage();
            using var root = DomainScope(storage);
            var save = root.Resolve<ISaveService>();
            var bus = root.Resolve<IEventBus>();
            var wallet = root.Resolve<InventoryModel>();
            var batch = save.BeginBatch();
            root.Resolve<IEconomyService>().PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 1) });
            storage.NextWrite = SaveCommitStatus.Indeterminate;
            var result = save.Commit(batch);
            Assert.AreEqual(SaveCommitStatus.Indeterminate, result.Status);
            using var cts = new CancellationTokenSource();
            var observer = LocalSaveRecoveredEvent.WaitAsync(bus, result.CommitId, cts.Token);
            cts.Cancel();
            Assert.Catch<OperationCanceledException>(() => observer.GetAwaiter().GetResult());
            storage.NextWrite = SaveCommitStatus.Committed;
            Assert.AreEqual(SaveCommitStatus.Committed, save.RecoverPending().Status);
            Assert.AreEqual(101, wallet.Get(ItemIds.Coin));
        }

        [TestCase(10)]
        [TestCase(100)]
        [TestCase(1000)]
        public void Inventory_BulkGrantRefreshesBalancesAndExistingObservers(int count)
        {
            using var root = DomainScope(new InMemoryKeyValueStorage());
            var inventory = root.Resolve<InventoryModel>();
            var observed = inventory.Observe("item0");
            var items = new ItemStack[count * 2];
            for (var i = 0; i < count; i++)
                items[i] = items[count + i] = new ItemStack("item" + i, 2);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = root.Resolve<IEconomyService>().GrantAsync(items).GetAwaiter().GetResult();
            watch.Stop();
            TestContext.WriteLine($"inventory={count} grant_ms={watch.Elapsed.TotalMilliseconds:F2}");
            Assert.IsTrue(result.Succeeded);
            Assert.AreEqual(4, observed.CurrentValue);
            for (var i = 0; i < count; i++) Assert.AreEqual(4, inventory.Get("item" + i));
        }

        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Domain_CheckInRewardAndFlagStayTogetherAcrossWriteFailure(SaveCommitStatus fault)
        {
            var storage = new InMemoryKeyValueStorage();
            using (var scope = DomainScope(storage))
            {
                var save = scope.Resolve<ISaveService>(); var wallet = scope.Resolve<InventoryModel>();
                var checkIn = scope.Resolve<ICheckInService>(); var before = storage.Writes;
                var batch = save.BeginBatch(); Assert.IsTrue(checkIn.PrepareClaim(batch, out var day));
                scope.Resolve<IEconomyService>().PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 50) });
                Assert.IsTrue(checkIn.CanClaim); Assert.AreEqual(100, wallet.Get(ItemIds.Coin));
                storage.NextWrite = fault;
                var result = save.Commit(batch);
                Assert.AreEqual(fault, result.Status); Assert.AreEqual(before + 1, storage.Writes);
                Assert.IsTrue(checkIn.CanClaim); Assert.AreEqual(100, wallet.Get(ItemIds.Coin));
                storage.NextWrite = SaveCommitStatus.Committed;
                if (fault == SaveCommitStatus.Indeterminate)
                {
                    Assert.Throws<InvalidOperationException>(() => save.BeginBatch());
                    var recovered = save.RecoverPending(); Assert.AreEqual(result.CommitId, recovered.CommitId);
                    Assert.IsFalse(checkIn.CanClaim); Assert.AreEqual(150, wallet.Get(ItemIds.Coin));
                }
            }
            using var restarted = DomainScope(storage);
            Assert.AreEqual(fault == SaveCommitStatus.Indeterminate ? 150 : 100, restarted.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.AreEqual(fault != SaveCommitStatus.Indeterminate, restarted.Resolve<ICheckInService>().CanClaim);
        }
        [Test]
        public void Domain_UpgradeCommitsCostLevelAndQuestBeforeAnyObserver()
        {
            var storage = new InMemoryKeyValueStorage(); using var scope = DomainScope(storage);
            var hero = scope.Resolve<IHeroUpgradeService>(); var wallet = scope.Resolve<InventoryModel>();
            var quest = scope.Resolve<QuestTrackerModel>(); var seen = 0;
            using var sub = scope.Resolve<IEventBus>().Subscribe<ItemChangedEvent>(_ =>
            {
                Assert.AreEqual(16, hero.AttackDamage); Assert.AreEqual(60, wallet.Get(ItemIds.Coin));
                Assert.AreEqual(40, quest.Quests[0].progress); seen++;
            });
            var writes = storage.Writes;
            var result = hero.UpgradeAsync().GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.Completed, result.Status); Assert.AreEqual(writes + 1, storage.Writes); Assert.AreEqual(1, seen);
            using var restarted = DomainScope(storage);
            Assert.AreEqual(16, restarted.Resolve<IHeroUpgradeService>().AttackDamage);
            Assert.AreEqual(40, restarted.Resolve<QuestTrackerModel>().Quests[0].progress);
        }
        [Test]
        public void Domain_InvalidBundleOverflowAndCancellationHaveNoEffects()
        {
            var storage = new InMemoryKeyValueStorage(); using var scope = DomainScope(storage);
            var economy = scope.Resolve<IEconomyService>(); var writes = storage.Writes;
            Assert.Throws<ArgumentException>(() => economy.GrantBundle(new[] { new ItemStack(ItemIds.Coin, 10), new ItemStack("", 5) }));
            Assert.Throws<OverflowException>(() => economy.TrySpendBundle(new[] { new ItemStack(ItemIds.Coin, long.MaxValue), new ItemStack(ItemIds.Coin, 1) }));
            Assert.Throws<ArgumentNullException>(() => economy.TrySpendBundle(null));
            using var cts = new CancellationTokenSource(); cts.Cancel();
            Assert.AreEqual(OperationStatus.Cancelled, scope.Resolve<IHeroUpgradeService>().UpgradeAsync(cts.Token).GetAwaiter().GetResult().Status);
            Assert.AreEqual(writes, storage.Writes); Assert.AreEqual(100, scope.Resolve<InventoryModel>().Get(ItemIds.Coin));
            Assert.IsTrue(economy.TrySpendBundle(Array.Empty<ItemStack>()));
        }
        [Test]
        public void Domain_QuestReadDoesNotExposeMutableSavedObjects()
        {
            using var scope = DomainScope(new InMemoryKeyValueStorage()); var model = scope.Resolve<QuestTrackerModel>();
            model.Quests[0].claimed = true; model.Quests[0].progress = 40;
            Assert.IsFalse(model.Quests[0].claimed); Assert.AreEqual(0, model.Quests[0].progress);
        }
    }
}
