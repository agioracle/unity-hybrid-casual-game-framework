using System;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
using HCGF.Core.Storage;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Cloud
{
    public sealed class AccountSessionInstaller : IInstaller
    {
        private readonly IAccountAuthenticator _authenticator;
        public AccountSessionInstaller(IAccountAuthenticator authenticator) => _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
        public void Install(IContainerBuilder builder)
        {
            InstallBinding(builder, "hcgf.account-session", typeof(AccountSessionCoordinator));
            builder.RegisterInstance<IAccountAuthenticator>(_authenticator);
            builder.Register(r => new AccountSessionCoordinator(AccountSave(r, "hcgf.account-session"),
                r.Resolve<IPlayerSessionController>(), r.Resolve<ActiveAccountBinding>(), r.Resolve<IAccountAuthenticator>()), Lifetime.Singleton);
            builder.Register(r => new ShutdownStep("hcgf.account-session", 960, r.Resolve<AccountSessionCoordinator>().StopAccepting,
                r.Resolve<AccountSessionCoordinator>().DrainAsync), Lifetime.Transient);
        }
        internal static void InstallBinding(IContainerBuilder builder, string module, Type coordinator)
        {
            var existing = builder.Exists(typeof(ActiveAccountBinding));
            // Migration also uses the store and settings directly, even with a prebuilt binding.
            var requires = existing && coordinator == typeof(AccountSessionCoordinator)
                ? new[] { typeof(ISaveService), typeof(IPlayerSessionController) }
                : new[] { typeof(ISaveService), typeof(IPlayerSessionController),
                          typeof(ISaveSnapshotStore), typeof(SaveSettings) };
            builder.RegisterModule(module, new[] { coordinator }, requires);
            // ValidateModules is read-only. Only a built container can identify an interface override.
            if (!existing) builder.Register<ActiveAccountBinding>(Lifetime.Singleton);
            builder.RegisterBuildCallback(r =>
            {
                var selected = AccountSave(r, module);
                if (!ReferenceEquals(selected, r.Resolve<ISaveService>()) ||
                    (r.TryResolve<IAccountSaveService>(out var other) && !ReferenceEquals(selected, other)) ||
                    (r.TryResolve<SaveService>(out var legacy) && !ReferenceEquals(selected, legacy)))
                    throw new InvalidOperationException(module + " requires one shared account save singleton.");
            });
            if (builder.Exists(typeof(AccountBindingBootStep))) return;
            builder.Register(r => new AccountBindingBootStep(r.Resolve<ActiveAccountBinding>(),
                r.Resolve<IPlayerSessionController>(), AccountSave(r, module)), Lifetime.Singleton).AsSelf().As<IBootStep>();
        }

        internal static IAccountSaveService AccountSave(IObjectResolver resolver, string module)
        {
            return resolver.Resolve<ISaveService>() as IAccountSaveService ??
                throw new InvalidOperationException(module + " requires ISaveService to implement IAccountSaveService.");
        }
    }
}
