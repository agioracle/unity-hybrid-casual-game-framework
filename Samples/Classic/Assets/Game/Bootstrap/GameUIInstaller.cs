using Game.Features.Home;
using Game.Features.LiveOps;
using Game.Features.Result;
using Game.Features.Settings;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.UI;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    internal sealed class GameUIInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterWindow<HomePresenter>(new UIWindowConfig("UI/HomeView", UILayer.Screen)
                { CacheOnClose = true, Fullscreen = true, CloseOnBack = false });
            builder.RegisterWindow<GameplayHudPresenter>(new UIWindowConfig("UI/GameplayHudView", UILayer.Screen)
                { CacheOnClose = true, Fullscreen = true, CloseOnBack = false });
            builder.RegisterWindow<GameplayPausePopupPresenter>(new UIWindowConfig("UI/GameplayPausePopupView", UILayer.Popup)
                { CacheOnClose = true });
            builder.RegisterWindow<ResultPopupPresenter>(new UIWindowConfig("UI/ResultPopupView", UILayer.Popup)
                { CloseOnBack = false });
            builder.RegisterWindow<ShopPopupPresenter>(new UIWindowConfig("UI/ShopPopupView", UILayer.Popup));
            builder.RegisterWindow<SettingsPopupPresenter>(new UIWindowConfig("UI/SettingsPopupView", UILayer.Popup)
                { CacheOnClose = true });
            builder.RegisterWindow<CheckInPopupPresenter>(new UIWindowConfig("UI/CheckInPopupView", UILayer.Popup));
            builder.RegisterWindow<QuestPopupPresenter>(new UIWindowConfig("UI/QuestPopupView", UILayer.Popup));
        }
    }
}
