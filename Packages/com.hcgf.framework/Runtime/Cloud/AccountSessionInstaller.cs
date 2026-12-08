using System;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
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
            builder.RegisterModule("hcgf.account-session", new[] { typeof(AccountSessionCoordinator) }, new[] { typeof(ISaveService), typeof(IPlayerSessionController) });
            InstallBinding(builder);
            builder.RegisterInstance<IAccountAuthenticator>(_authenticator);
            builder.Register<AccountSessionCoordinator>(Lifetime.Singleton);
            builder.Register(r => new ShutdownStep("hcgf.account-session", 960, r.Resolve<AccountSessionCoordinator>().StopAccepting,
                r.Resolve<AccountSessionCoordinator>().DrainAsync), Lifetime.Transient);
        }
        internal static void InstallBinding(IContainerBuilder builder)
        {
            if (builder.Exists(typeof(ActiveAccountBinding))) return;
            builder.Register<ActiveAccountBinding>(Lifetime.Singleton);
            builder.Register<AccountBindingBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }
}
