using System.Collections.Generic;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class RunnerTests
    {
        [System.Serializable] public sealed class RunData { public string id; public int checkpoint; public int distance; public int revives; }
        private sealed class RunModel : SaveableModel<RunData>
        {
            public override string SaveKey => "runner.current";
            public string ReviveId => Data.id + ":revive:" + Data.checkpoint;
            public int Checkpoint => Data.checkpoint;
            public int Distance => Data.distance;
            public int Revives => Data.revives;
        }

        [Test]
        public void LocalAdsResolveWithoutRemoteParameters()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings()).Install(builder);
            CompositionSave.Install(builder);
            new MonetizationInstaller().Install(builder);
            builder.ValidateModules();
            using var root = builder.Build();
            Assert.IsFalse(root.TryResolve<IRemoteConfigService>(out _));
            Assert.IsNotNull(root.Resolve<IMonetizationService>());
            Assert.IsFalse(root.TryResolve<IEntitlementWriter>(out _));
            Assert.AreSame(root.Resolve<MonetizationModel>(), root.Resolve<IAdRewardHistory>());
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }

        private static IObjectResolver Open(CompositionStore store, AdResult outcome)
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0, mockRewardedResult = outcome }).Install(builder);
            CompositionSave.Install(builder, store: store);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.RegisterSaveable<RunModel>();
            new MonetizationInstaller().Install(builder);
            var root = builder.Build();
            var save = root.Resolve<ISaveService>();
            save.LoadAll();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step.Order == BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            return root;
        }

        [Test]
        public void CrashAndReviveOnceAtLastCheckpoint()
        {
            var store = new CompositionStore();
            var distance = 137;
            var checkpoint = distance / 50 * 50;
            var preparations = 0;
            OperationResult Revive(IObjectResolver root)
            {
                var runner = root.Resolve<RunModel>();
                return root.Resolve<IMonetizationService>().ShowRewardedAsync("revive", runner.ReviveId, batch =>
                {
                    preparations++;
                    var run = batch.Edit(runner);
                    run.distance = run.checkpoint;
                    run.revives++;
                    return true;
                }).GetAwaiter().GetResult();
            }

            using (var root = Open(store, AdResult.Dismissed))
            {
                var save = root.Resolve<ISaveService>();
                var runner = root.Resolve<RunModel>();
                var batch = save.BeginBatch();
                var run = batch.Edit(runner);
                run.id = "run-1";
                run.checkpoint = checkpoint;
                run.distance = distance;
                Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(batch).Status);
                Assert.AreEqual(OperationStatus.Rejected, Revive(root).Status);
                Assert.Zero(runner.Revives);
                Assert.AreEqual(137, runner.Distance);
                Assert.Zero(preparations);
                root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
            }
            using (var retry = Open(store, AdResult.Rewarded))
            {
                Assert.AreEqual(100, retry.Resolve<RunModel>().Checkpoint);
                Assert.AreEqual("run-1:revive:100", retry.Resolve<RunModel>().ReviveId);
                Assert.IsTrue(Revive(retry).Succeeded);
                Assert.IsTrue(Revive(retry).Succeeded);
                retry.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
            }
            using var reopened = Open(store, AdResult.Dismissed);
            Assert.IsTrue(Revive(reopened).Succeeded);
            Assert.AreEqual(1, preparations);
            Assert.AreEqual(1, reopened.Resolve<RunModel>().Revives);
            Assert.AreEqual(100, reopened.Resolve<RunModel>().Distance);
            Assert.AreEqual(1, reopened.Resolve<IAdRewardHistory>().RewardedAdsWatched.CurrentValue);
            // Reusing the same checkpoint in a new run must not replay the first receipt.
            var saveAgain = reopened.Resolve<ISaveService>();
            var next = saveAgain.BeginBatch();
            var nextRun = next.Edit(reopened.Resolve<RunModel>());
            nextRun.id = "run-2";
            nextRun.distance = 137;
            nextRun.revives = 0;
            Assert.AreEqual(SaveCommitStatus.Committed, saveAgain.Commit(next).Status);
            Assert.AreEqual(OperationStatus.Rejected, Revive(reopened).Status);
            Assert.AreEqual(137, reopened.Resolve<RunModel>().Distance);
            Assert.Zero(reopened.Resolve<RunModel>().Revives);
            reopened.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
