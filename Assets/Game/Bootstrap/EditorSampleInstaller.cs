#if UNITY_EDITOR
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Features.Counter;
using Game.Features.Samples;
using HCGF.Config;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Session;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using HCGF.UI;
using VContainer;

namespace Game.Bootstrap
{
    internal static class EditorSampleInstaller
    {
        public static void InstallServices(IContainerBuilder builder, string sample)
        {
            var ads = sample == "runner" || sample == "idle";
            if (ads) new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0.35f }).Install(builder);
            else builder.Register<PlayerPrefsStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            new SessionInstaller(new SessionSettings("hcgf." + sample, "Editor")).Install(builder);
            new SaveInstaller(new SaveSettings()).Install(builder);
            if (ads)
            {
                builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
                new MonetizationInstaller().Install(builder);
            }
            if (sample == "idle")
                new EconomyInstaller(new EconomySettings
                {
                    initialItems = Array.Empty<ItemStack>(), regenRules = Array.Empty<RegenRule>()
                }).Install(builder);
        }

        public static void InstallGame(IContainerBuilder builder, string sample)
        {
            var config = new UIWindowConfig("UI/" + (sample == "counter" ? "Counter" : sample), UILayer.Screen)
                { Fullscreen = true, CloseOnBack = false };
            switch (sample)
            {
                case "counter":
                    builder.RegisterSaveable<CounterModel>();
                    builder.RegisterWindow<CounterPresenter>(config);
                    builder.Register<CounterEntry>(Lifetime.Singleton).As<IGameEntry>();
                    break;
                case "merge":
                    builder.RegisterSaveable<MergeBoard>();
                    Register<MergePresenter>(builder, config);
                    break;
                case "runner":
                    builder.RegisterSaveable<RelayRun>();
                    Register<RelayPresenter>(builder, config);
                    break;
                case "idle":
                    builder.RegisterSaveable<MillModel>();
                    builder.Register<MillService>(Lifetime.Singleton);
                    Register<MillPresenter>(builder, config);
                    break;
                default: throw new ArgumentException("Unknown sample: " + sample);
            }
        }

        private static void Register<T>(IContainerBuilder builder, UIWindowConfig config) where T : class, IPresenter
        {
            builder.RegisterWindow<T>(config);
            builder.Register<SampleEntry<T>>(Lifetime.Singleton).As<IGameEntry>();
        }

        private sealed class SampleEntry<T> : IGameEntry where T : class, IPresenter
        {
            private readonly IUIService _ui;
            [UnityEngine.Scripting.Preserve]
            public SampleEntry(IUIService ui) => _ui = ui;
            public async UniTask OnBootCompletedAsync(CancellationToken ct) => await _ui.OpenAsync<T>(ct);
        }
    }
}
#endif
