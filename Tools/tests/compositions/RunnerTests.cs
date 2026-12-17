using System.Collections.Generic;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.Monetization;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class RunnerTests
    {
        [System.Serializable] public sealed class RunData { public int checkpoint; public int revives; }
        private sealed class RunModel : SaveableModel<RunData>
        {
            public override string SaveKey => "runner.current";
            public int Checkpoint => Data.checkpoint;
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

        [Test]
        public void CrashAndReviveOnceAtLastCheckpoint()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0 }).Install(builder);
            CompositionSave.Install(builder);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.RegisterSaveable<RunModel>();
            new MonetizationInstaller().Install(builder);
            using var root = builder.Build();
            var save = root.Resolve<ISaveService>();
            save.LoadAll();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step.Order == BootOrder.Platform + 1) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var runner = root.Resolve<RunModel>();
            var ads = root.Resolve<IMonetizationService>();
            var distance = 0;
            for (var frame = 0; frame < 137; frame++) distance++;
            var checkpoint = distance / 50 * 50;
            bool Revive(SaveBatch batch)
            {
                var run = batch.Edit(runner);
                run.checkpoint = checkpoint;
                run.revives++;
                return true;
            }
            var claim = "run-1:revive:" + checkpoint;
            for (var i = 0; i < 2; i++)
                Assert.IsTrue(ads.ShowRewardedAsync("revive", claim, Revive).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(100, runner.Checkpoint);
            Assert.AreEqual(1, runner.Revives);
            Assert.AreEqual(1, root.Resolve<MonetizationModel>().RewardedAdsWatched.CurrentValue);
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
