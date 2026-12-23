using System.Collections.Generic;
using Game.Core;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.Purchases;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class IdleTests
    {
        [System.Serializable]
        public sealed class MineData { public long anchor, start, produced; }

        // Paid production intervals must never rewind. Ordinary energy regen can reset its anchor.
        private sealed class Mine : SaveableModel<MineData>
        {
            public override string SaveKey => "idle.mine";
            public string ClaimId => "ore:" + Data.start;
            public long Produced => Data.produced;

            public void Collect(long now, ISaveService save, IEconomyService economy)
            {
                if (now <= Data.anchor) return;
                var tick = OfflineRegenClock.Evaluate(0, long.MaxValue, 60, Data.anchor, now);
                if (!tick.Changed) return;
                var batch = save.BeginBatch();
                var draft = batch.Edit(this);
                draft.start = Data.anchor;
                draft.anchor = tick.NewAnchorUtc;
                draft.produced = tick.NewAmount;
                if (draft.produced > 0)
                    economy.PrepareGrant(batch, new[] { new ItemStack("ore", draft.produced) });
                Assert.AreEqual(HCGF.Core.Storage.SaveCommitStatus.Committed, save.Commit(batch).Status);
            }
        }

        private static IObjectResolver Open(CompositionStore store, CompositionPurchaseAdapter channel, bool mine = false)
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0 }).Install(builder);
            CompositionSave.Install(builder, true, store);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.RegisterInstance<IPurchaseFulfillmentPlanner>(channel);
            new PurchaseInstaller(channel, channel, channel).Install(builder);
            new MonetizationInstaller().Install(builder);
            if (mine) builder.RegisterSaveable<Mine>();
            new EconomyInstaller(new EconomySettings {
                initialItems = new[] { new ItemStack("ore", 0) },
                regenRules = mine ? System.Array.Empty<RegenRule>() : new[] { new RegenRule { itemId = "ore", regenSeconds = 60, defaultMax = 100 } }
            }).Install(builder);
            var root = builder.Build();
            var save = root.Resolve<ISaveService>();
            save.LoadAll();
            channel.Model = root.Resolve<MonetizationModel>();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step.Order == BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            return root;
        }

        // The harvest supplies only its own operation ID and mutations to the same delivery path.
        private static OperationResult ClaimHarvest(IObjectResolver root, string id, long produced)
        {
            if (produced <= 0) return new OperationResult(OperationStatus.Rejected);
            var economy = root.Resolve<IEconomyService>();
            return root.Resolve<IMonetizationService>().ShowRewardedAsync("double", id, batch =>
            {
                economy.PrepareGrant(batch, new[] { new ItemStack("ore", produced) });
                return true;
            }).GetAwaiter().GetResult();
        }

        [Test]
        public void HarvestSurvivesClockRollbackAndRepeatedLogin()
        {
            var store = new CompositionStore();
            using (var root = Open(store, new CompositionPurchaseAdapter(), mine: true))
            {
                var mine = root.Resolve<Mine>();
                var economy = root.Resolve<IEconomyService>();
                economy.Grant("ore", 7);
                mine.Collect(10000, root.Resolve<ISaveService>(), economy);
                Assert.AreEqual(OperationStatus.Rejected, ClaimHarvest(root, mine.ClaimId, mine.Produced).Status);
                Assert.Zero(root.Resolve<IAdRewardHistory>().RewardedAdsWatched.CurrentValue);
                root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
            }
            using (var root = Open(store, new CompositionPurchaseAdapter(), mine: true))
            {
                var mine = root.Resolve<Mine>();
                var save = root.Resolve<ISaveService>();
                mine.Collect(10600, save, root.Resolve<IEconomyService>());
                Assert.AreEqual("ore:10000", mine.ClaimId);
                Assert.AreEqual(10, mine.Produced);
                Assert.AreEqual(17, root.Resolve<InventoryModel>().Get("ore"));
                var before = save.CommittedSnapshot.generation;
                Assert.IsTrue(ClaimHarvest(root, mine.ClaimId, mine.Produced).Succeeded);
                Assert.AreEqual(before + 1, save.CommittedSnapshot.generation);
                root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
            }
            using var again = Open(store, new CompositionPurchaseAdapter(), mine: true);
            var wallet = again.Resolve<InventoryModel>();
            var restored = again.Resolve<Mine>();
            foreach (var time in new[] { 10500, 10600, 10659 })
            {
                restored.Collect(time, again.Resolve<ISaveService>(), again.Resolve<IEconomyService>());
                Assert.AreEqual(27, wallet.Get("ore"));
                Assert.IsTrue(ClaimHarvest(again, restored.ClaimId, restored.Produced).Succeeded);
                Assert.AreEqual(27, wallet.Get("ore"));
            }
            Assert.AreEqual(1, again.Resolve<IAdRewardHistory>().RewardedAdsWatched.CurrentValue);
            restored.Collect(10660, again.Resolve<ISaveService>(), again.Resolve<IEconomyService>());
            Assert.AreEqual(28, wallet.Get("ore"));
            Assert.AreEqual("ore:10600", restored.ClaimId);
            again.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }

        [Test]
        public void OfflineProductionRewardedBonusAndPermanentNoAds()
        {
            var channel = new CompositionPurchaseAdapter();
            using var root = Open(new CompositionStore(), channel);
            var clock = root.Resolve<ITimeService>();
            var ore = root.Resolve<InventoryModel>();
            clock.SyncServerTime(10000);
            ore.TickAllRegens();
            clock.SyncServerTime(10600);
            ore.TickAllRegens();
            Assert.AreEqual(10, ore.Get("ore"));
            var monetization = root.Resolve<IMonetizationService>();
            // An offline harvest has no failed level or mandatory ad. Only positive production
            // offers a player-initiated double, and the harvest ID owns the claim.
            var history = root.Resolve<IAdRewardHistory>();
            ResultDecision Harvest(long produced)
            {
                var decision = ResultDecision.Choose(ResultMoment.Victory, tutorial: false,
                    claimed: history.HasRewardedOperation("ore:10000"), noAds: channel.Model.HasNoAds.CurrentValue,
                    enabled: true, eligible: produced > 0);
                if (decision.Action == ResultAction.Skip) return decision;
                return decision.WhenReady(new CapabilityReadiness(monetization.IsRewardedReady("double")
                    ? CapabilityState.Ready : CapabilityState.Unavailable));
            }
            Assert.AreEqual(ResultAction.Skip, Harvest(0).Action);
            var bonus = Harvest(ore.Get("ore"));
            Assert.AreEqual(ResultAction.RewardEntry, bonus.Action);
            Assert.AreEqual("result-v1", bonus.PolicyVersion);
            Assert.Zero(history.RewardedAdsWatched.CurrentValue);
            Assert.Zero(channel.Confirms);
            var produced = ore.Get("ore");
            for (var i = 0; i < 2; i++)
                Assert.IsTrue(ClaimHarvest(root, "ore:10000", produced).Succeeded);
            Assert.AreEqual(20, ore.Get("ore"));
            Assert.AreEqual(1, history.RewardedAdsWatched.CurrentValue);
            Assert.AreEqual("already_claimed", Harvest(10).Reason);
            Assert.IsTrue(monetization.PurchaseNoAdsAsync("sku.noads").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, channel.Confirms);
            Assert.AreEqual(AdResult.Dismissed, monetization.TryShowInterstitialAsync().GetAwaiter().GetResult());
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
