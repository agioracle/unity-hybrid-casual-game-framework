using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.LiveOps
{
    public sealed class LiveOpsInstaller : IInstaller
    {
        private readonly LiveOpsSettings _settings;

        public LiveOpsInstaller(LiveOpsSettings settings = null) => _settings = settings ?? new LiveOpsSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<ProgressionModel>();
            builder.RegisterSaveable<QuestModel>();
            builder.Register<LiveOpsService>(Lifetime.Singleton).As<ILiveOpsService>().AsSelf();
        }
    }
}
