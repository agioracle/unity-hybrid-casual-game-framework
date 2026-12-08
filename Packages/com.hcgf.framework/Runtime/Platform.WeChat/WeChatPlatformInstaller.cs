#if HCGF_WECHAT_MINIGAME
using HCGF.Core.Storage;
using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform.WeChat
{
    public sealed class WeChatPlatformInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.platform.wechat", new[] { typeof(IPlatformService), typeof(IKeyValueStorage) }, replaceProviders: true);
#if UNITY_WEBGL && !UNITY_EDITOR
            builder.Register<ISaveSnapshotStore>(_ => new MiniGameSnapshotStore(), Lifetime.Singleton);
#endif
            builder.Register<WeChatStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<WeChatPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            builder.Register<WeChatHapticsService>(Lifetime.Singleton).As<IHapticsService>();
            if (builder.Exists(typeof(IAdsService), true))
            {
                builder.RegisterModule("hcgf.ads.wechat", new[] { typeof(IAdProvider) }, replaceProviders: true);
                builder.Register<WeChatAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            }
        }
    }
}
#endif
