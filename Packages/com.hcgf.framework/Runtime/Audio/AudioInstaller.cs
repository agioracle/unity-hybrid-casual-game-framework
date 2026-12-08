using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Audio
{
    public sealed class AudioInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.audio", new[] { typeof(IAudioService) }, new[] { typeof(HCGF.Assets.IAssetService), typeof(HCGF.Core.Events.IEventBus), typeof(HCGF.Core.Storage.IKeyValueStorage) });
            // Entry-point registration exposes IAudioService, IInitializable and IDisposable.
            builder.RegisterEntryPoint<AudioService>().AsSelf();
            builder.Register(r => new HCGF.Core.Lifecycle.ShutdownStep("hcgf.audio", 875,
                r.Resolve<AudioService>().StopAccepting, r.Resolve<AudioService>().DrainAsync), Lifetime.Transient);
        }
    }
}
