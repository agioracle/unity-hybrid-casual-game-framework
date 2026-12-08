#if HCGF_DOUYIN_MINIGAME
using HCGF.Core.Storage;
using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform.Douyin
{
    public sealed class DouyinPlatformInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.platform.douyin", new[] { typeof(IPlatformService), typeof(IKeyValueStorage) }, replaceProviders: true);
#if UNITY_WEBGL && !UNITY_EDITOR
            builder.Register<ISaveSnapshotStore>(_ => new MiniGameSnapshotStore(), Lifetime.Singleton);
#endif
            builder.Register<DouyinStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<DouyinPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            if (builder.Exists(typeof(IAdsService), true))
            {
                builder.RegisterModule("hcgf.ads.douyin", new[] { typeof(IAdProvider) }, replaceProviders: true);
                builder.Register<DouyinAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            }
            builder.Register<DouyinGameRecorderService>(Lifetime.Singleton).As<IGameRecorderService>();
            builder.Register<DouyinSidebarService>(Lifetime.Singleton).As<ISidebarService>();
        }
    }
}
#endif
