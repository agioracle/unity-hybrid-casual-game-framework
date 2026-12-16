using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    internal sealed class GameEconomyInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            var energyCapState = new DynamicEnergyCapState();
            builder.RegisterInstance(energyCapState);
            new EconomyInstaller(new EconomySettings
            {
                maxCapacityProvider = itemId => itemId == ItemIds.Energy && energyCapState.HasNoAdsBonus ? 50L : 0L,
            }).Install(builder);
            new MonetizationInstaller().Install(builder);
            new CheckInInstaller(new CheckInSettings
            {
                cycleDays = 7,
                loopAfterComplete = true,
            }).Install(builder);
            new QuestInstaller(new QuestSettings
            {
                dailyQuests = new[]
                {
                    new QuestDefinition { id = "win_levels", target = 2 },
                    new QuestDefinition { id = "spend_coins", target = 40 },
                    new QuestDefinition { id = "watch_ad", target = 1 },
                },
            }).Install(builder);
        }
    }
}
