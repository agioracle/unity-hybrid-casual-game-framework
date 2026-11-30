#if HCGF_DOUYIN_MINIGAME
using HCGF.Core.Storage;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform.Douyin
{
    public sealed class DouyinPlatformInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.Register<DouyinStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<DouyinPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            builder.Register<DouyinAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            builder.Register<DouyinGameRecorderService>(Lifetime.Singleton).As<IGameRecorderService>();
            builder.Register<DouyinSidebarService>(Lifetime.Singleton).As<ISidebarService>();
        }
    }
}
#endif
