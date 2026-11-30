using VContainer;
using VContainer.Unity;

namespace HCGF.Audio
{
    public sealed class AudioInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            // Entry-point registration exposes IAudioService, IInitializable and IDisposable.
            builder.RegisterEntryPoint<AudioService>();
        }
    }
}
