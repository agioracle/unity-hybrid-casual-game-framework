using HCGF.Core.Modules;
using System;
using HCGF.Core.Lifecycle;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Config
{
    public sealed class ConfigInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.config", new[] { typeof(IConfigService), typeof(IRemoteConfigService), typeof(ILocalizationService) }, new[] { typeof(HCGF.Assets.IAssetService), typeof(HCGF.Core.Events.IEventBus), typeof(HCGF.Core.Storage.IKeyValueStorage) });
            builder.Register<ConfigService>(Lifetime.Singleton).As<IConfigService>();
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.Register<LocalizationService>(Lifetime.Singleton).As<ILocalizationService>();
            builder.Register<ConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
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
