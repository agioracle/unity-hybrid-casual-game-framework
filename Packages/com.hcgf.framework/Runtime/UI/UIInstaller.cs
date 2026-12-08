using HCGF.Core.Modules;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.UI
{
    public sealed class UIInstaller : IInstaller
    {
        private readonly UISettings _settings;

        public UIInstaller(UISettings settings) => _settings = settings;

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.ui", new[] { typeof(IUIService), typeof(IPopupQueue) }, new[] { typeof(HCGF.Assets.IAssetService), typeof(HCGF.Core.Events.IEventBus) });
            builder.RegisterInstance(_settings);
            builder.Register<UIRegistry>(Lifetime.Singleton);
            builder.Register(r => UIRoot.Create(_settings, r.Resolve<HCGF.Core.Events.IEventBus>()), Lifetime.Singleton)
                .AsSelf()
                .As<System.IDisposable>();
            builder.Register<UIService>(Lifetime.Singleton).AsSelf().As<IUIService>();
            builder.Register(r => new HCGF.Core.Lifecycle.ShutdownStep("hcgf.ui", 900,
                r.Resolve<UIService>().StopAccepting, r.Resolve<UIService>().DrainAsync), Lifetime.Transient);
            builder.Register<RedDotService>(Lifetime.Singleton).As<IRedDotService>();
            builder.Register<PopupQueue>(Lifetime.Singleton).AsSelf().As<IPopupQueue>();
            builder.Register(r => new HCGF.Core.Lifecycle.ShutdownStep("hcgf.popups", 950,
                r.Resolve<PopupQueue>().StopAccepting, r.Resolve<PopupQueue>().ShutdownAsync), Lifetime.Transient);

#if (UNITY_ANDROID || UNITY_EDITOR) && ENABLE_LEGACY_INPUT_MANAGER
            builder.RegisterEntryPoint<UIBackButtonHandler>();
#endif
        }
    }

    /// <summary>Routes Android back / Escape to the top-most window.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class UIBackButtonHandler : ITickable
    {
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public UIBackButtonHandler(IUIService ui) => _ui = ui;

        public void Tick()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Escape)) _ui.HandleBack();
#endif
        }
    }

    public static class UIContainerBuilderExtensions
    {
        /// <summary>
        /// Registers a window: the presenter (transient, constructor-injected) and its view prefab/layer config.
        /// <code>builder.RegisterWindow&lt;HomePresenter&gt;(new UIWindowConfig("UI/HomeView", UILayer.Screen) { Fullscreen = true });</code>
        /// Windows must be registered in the root (framework) scope.
        /// </summary>
        public static void RegisterWindow<TPresenter>(this IContainerBuilder builder, UIWindowConfig config) where TPresenter : class, IPresenter
        {
            builder.Register<TPresenter>(Lifetime.Transient);
            builder.RegisterBuildCallback(r => r.Resolve<UIRegistry>().Register(config, () => r.Resolve<TPresenter>()));
        }
    }
}
