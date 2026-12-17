using HCGF.Core.Modules;
using System;
using HCGF.Core.Lifecycle;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Config
{
    public sealed class TableInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.tables", new[] { typeof(IConfigService) }, new[] { typeof(HCGF.Assets.IAssetService) });
            builder.Register<ConfigService>(Lifetime.Singleton).As<IConfigService>();
            builder.Register<LocalConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    public sealed class LocalizationInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.localization", new[] { typeof(ILocalizationService) },
                new[] { typeof(HCGF.Core.Events.IEventBus), typeof(HCGF.Core.Storage.IKeyValueStorage) });
            builder.Register<LocalizationService>(Lifetime.Singleton).As<ILocalizationService>();
        }
    }

    /// <summary>Local tables and translations only. No remote provider or fetch.</summary>
    public sealed class LocalConfigInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.config", new[] { typeof(IConfigService), typeof(ILocalizationService) },
                new[] { typeof(HCGF.Assets.IAssetService), typeof(HCGF.Core.Events.IEventBus), typeof(HCGF.Core.Storage.IKeyValueStorage) });
            RegisterServices(builder);
            builder.Register<LocalConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
        }

        internal static void RegisterServices(IContainerBuilder builder)
        {
            builder.Register<ConfigService>(Lifetime.Singleton).As<IConfigService>();
            builder.Register<LocalizationService>(Lifetime.Singleton).As<ILocalizationService>();
        }
    }

    public static class ConfigContainerBuilderExtensions
    {
        /// <summary>
        /// Declares a config table loaded during boot and resolvable via <see cref="IConfigService.Get{T}"/>.
        /// Example (JSON): <c>builder.RegisterConfig("Config/levels", a =&gt; JsonUtility.FromJson&lt;LevelTable&gt;(a.text));</c>
        /// Example (Luban binary): <c>builder.RegisterConfig("Config/tables", a =&gt; new Tables(file =&gt; new ByteBuf(a.bytes)));</c>
        /// </summary>
        public static void RegisterConfig<T>(this IContainerBuilder builder, string location, Func<TextAsset, T> parser) where T : class
        {
            builder.RegisterBuildCallback(r => r.Resolve<IConfigService>().Register(location, parser));
        }
    }
}
