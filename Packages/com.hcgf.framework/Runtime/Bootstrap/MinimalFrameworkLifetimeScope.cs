using HCGF.Core;
using HCGF.Core.Modules;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Bootstrap
{
    /// <summary>Core and boot only. Games explicitly install every optional module.</summary>
    public abstract class MinimalFrameworkLifetimeScope : LifetimeScope
    {
        private bool _shutdownCompleted;
        protected virtual BootSettings BootConfiguration => new BootSettings();

        protected override void Awake()
        {
            DontDestroyOnLoad(gameObject);
            base.Awake();
        }

        protected sealed override void Configure(IContainerBuilder builder)
        {
            new CoreInstaller().Install(builder);
            builder.RegisterInstance(BootConfiguration);
            InstallFrameworkModules(builder);
            ConfigureGame(builder);
            builder.ValidateModules();
            builder.RegisterBuildCallback(r =>
            {
                if (!r.TryResolve<IGameEntry>(out _))
                    throw new System.InvalidOperationException(
                        $"{BootPipeline.MissingGameEntryMessage} (Scope: {GetType().Name})");
            });
            builder.RegisterEntryPoint<BootPipeline>().AsSelf();
            builder.Register(r => new ShutdownStep("hcgf.boot", 1100,
                r.Resolve<BootPipeline>().StopAccepting, r.Resolve<BootPipeline>().DrainAsync), Lifetime.Transient);
        }

        /// <summary>Normal scope replacement must await this before destroying the root. Cancellation only stops waiting.</summary>
        public async UniTask ShutdownAsync(CancellationToken waitCancellation = default)
        {
            if (_shutdownCompleted) return;
            if (Container == null) throw new System.InvalidOperationException("Scope was disposed before asynchronous shutdown.");
            await Container.Resolve<IShutdownCoordinator>().ShutdownAsync(waitCancellation);
            if (_shutdownCompleted) return;
            _shutdownCompleted = true;
            Dispose();
        }

#if UNITY_EDITOR
        /// <summary>Editor-only inspection of actual composition. Does not build a container, invoke callbacks or start entry points.</summary>
        public System.Collections.Generic.IReadOnlyList<Registration> InspectBuildRegistrations()
        {
            var builder = new ContainerBuilder();
            Configure(builder);
            var registrations = new System.Collections.Generic.List<Registration>();
            for (var i = 0; i < builder.Count; i++) registrations.Add(builder[i].Build());
            return registrations.AsReadOnly();
        }
#endif

        protected virtual void InstallFrameworkModules(IContainerBuilder builder) { }
        protected abstract void ConfigureGame(IContainerBuilder builder);
    }
}
