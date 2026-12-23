using System;
using Game.Features.Startup;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Session;
using HCGF.UI;
using UnityEngine;
using VContainer;

namespace Game.Bootstrap
{
    public sealed partial class GameLifetimeScope : FrameworkLifetimeScope
    {
        [SerializeField] private Font uiFont;

        protected override void InstallFrameworkModules(IContainerBuilder builder)
        {
            var cfg = Settings;
            builder.RegisterInstance(cfg);
            new PlatformInstaller(cfg.platform, installAds: EnableAds).Install(builder);
            InstallPlatformOverrides(builder, cfg.platform);
            builder.Register(r => new SessionSettings(cfg.gameId, SessionPlatformId(r.Resolve<IPlatformService>().Kind)), Lifetime.Singleton);
            SessionInstaller.InstallWithRegisteredSettings(builder);
            new SaveInstaller(cfg.save).Install(builder);
            InstallAssets(builder, cfg.assets);
            new UIInstaller(cfg.ui).Install(builder);
            builder.Register(r => new SafeAreaBootStep(r.Resolve<IPlatformService>().GetSafeArea), Lifetime.Singleton)
                .As<IBootStep>().As<IDisposable>();
            RegisterMemoryResponders(builder);
        }

        protected override bool RegisterCustomAssetBackend(IContainerBuilder builder, AssetSettings settings)
        {
            builder.Register(_ => new LocalAssets("UI/Startup", () => StartupView.Create(uiFont), ResolveTable),
                Lifetime.Singleton).As<IAssetService>();
            return true;
        }

        protected override void ConfigureGame(IContainerBuilder builder)
        {
            InstallSelection(builder);
            builder.Register<StartupMessage>(Lifetime.Singleton);
            builder.RegisterWindow<StartupPresenter>(new UIWindowConfig("UI/Startup", UILayer.Screen)
                { Fullscreen = true, CloseOnBack = false });
            builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
        }
    }
}
