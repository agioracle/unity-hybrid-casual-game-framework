using HCGF.Core.Modules;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.LiveOps
{
    /// <summary>Installs only the policy-free Daily Check-In state machine.</summary>
    public sealed class CheckInInstaller : IInstaller
    {
        private readonly CheckInSettings _settings;

        public CheckInInstaller(CheckInSettings settings = null) => _settings = settings ?? new CheckInSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<DailyCheckInModel>();
            builder.RegisterModule("hcgf.template.checkin", new[] { typeof(ICheckInService) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.ITimeService), typeof(HCGF.Core.Events.IEventBus) });
            builder.Register<CheckInService>(Lifetime.Singleton).As<ICheckInService>().AsSelf();
        }
    }

    /// <summary>Installs only the policy-free Daily Quest tracker kernel.</summary>
    public sealed class QuestInstaller : IInstaller
    {
        private readonly QuestSettings _settings;

        public QuestInstaller(QuestSettings settings = null) => _settings = settings ?? new QuestSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<QuestTrackerModel>();
            builder.RegisterModule("hcgf.template.quests", new[] { typeof(IQuestService) }, new[] { typeof(HCGF.Save.ISaveService), typeof(HCGF.Core.ITimeService), typeof(HCGF.Core.Events.IEventBus) });
            builder.Register<QuestService>(Lifetime.Singleton).As<IQuestService>().AsSelf();
        }
    }
}
