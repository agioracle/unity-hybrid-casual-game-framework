using HCGF.Core.Modules;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Cloud
{
    public sealed class AccountMigrationInstaller : IInstaller
    {
        private readonly IAccountMigrationTransport _transport;
        public AccountMigrationInstaller(IAccountMigrationTransport transport) => _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.account-migration", new[] { typeof(AccountMigrationCoordinator) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.Identity.IPlayerSessionController) });
            builder.RegisterInstance<IAccountMigrationTransport>(_transport);
            builder.Register(r => new AccountMigrationCoordinator(r.Resolve<HCGF.Save.SaveService>(), r.Resolve<HCGF.Core.Identity.IPlayerSessionController>(),
                r.Resolve<HCGF.Core.Storage.ISaveSnapshotStore>(), r.Resolve<IAccountMigrationTransport>(), r.Resolve<HCGF.Save.SaveSettings>(),
                r.Resolve<ActiveAccountBinding>(), r.Resolve<System.Collections.Generic.IEnumerable<HCGF.Core.IPurchaseHistoryGuard>>()), Lifetime.Singleton);
            AccountSessionInstaller.InstallBinding(builder);
            builder.Register(r => new ShutdownStep("hcgf.account-migration", 950, r.Resolve<AccountMigrationCoordinator>().StopAccepting,
                r.Resolve<AccountMigrationCoordinator>().DrainAsync), Lifetime.Transient);
        }
    }
    public sealed class AccountBindingBootStep : IBootStep
    {
        private readonly ActiveAccountBinding _binding;
        private readonly HCGF.Core.Identity.IPlayerSessionController _session;
        private readonly HCGF.Save.SaveService _save;
        [UnityEngine.Scripting.Preserve]
        public AccountBindingBootStep(ActiveAccountBinding binding, HCGF.Core.Identity.IPlayerSessionController session, HCGF.Save.SaveService save)
        { _binding = binding; _session = session; _save = save; }
        public int Order => BootOrder.Platform + 20;
        public string Description => "Restoring durable account binding";
        public float Weight => 0.1f;
        public bool Retryable => false;
        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); _binding.Restore(_session, _save); return UniTask.CompletedTask; }
    }
}
