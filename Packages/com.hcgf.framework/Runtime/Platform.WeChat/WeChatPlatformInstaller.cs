#if HCGF_WECHAT_MINIGAME
using HCGF.Core.Storage;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform.WeChat
{
    public sealed class WeChatPlatformInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.Register<WeChatStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<WeChatPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            builder.Register<WeChatHapticsService>(Lifetime.Singleton).As<IHapticsService>();
            builder.Register<WeChatAdProvider>(Lifetime.Singleton).As<IAdProvider>();
        }
    }
}
#endif
