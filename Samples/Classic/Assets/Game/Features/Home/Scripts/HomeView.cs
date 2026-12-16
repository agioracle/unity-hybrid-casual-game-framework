using HCGF.UI;
using UnityEngine.UI;

namespace Game.Features.Home
{
    public sealed class HomeView : ViewBase
    {
        public Text TitleText;
        public Text CurrencyText;
        public Text EnergyRegenText;
        public Text PowerText;
        public Button PlayButton;
        public Button UpgradeButton;
        public Button BreakthroughButton;
        public Button DailyBonusButton;
        public Button QuestButton;
        public Button ShopButton;
        public Button SettingsButton;
        public Button SidebarButton;
        public Button LanguageButton;
        public RedDotViewBase DailyCheckInRedDotBadge;
        public RedDotViewBase QuestRedDotBadge;
        public RedDotViewBase LobbyRedDotBadge;
    }
}
