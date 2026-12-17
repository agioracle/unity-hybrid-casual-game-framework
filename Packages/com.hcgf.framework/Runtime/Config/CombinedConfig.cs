using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Config
{
    /// <summary>Compatibility preset. Loads tables and fetches remote values together.</summary>
    public sealed class ConfigInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.config", new[] { typeof(IConfigService), typeof(IRemoteConfigService), typeof(ILocalizationService) }, new[] { typeof(HCGF.Assets.IAssetService), typeof(HCGF.Core.Events.IEventBus), typeof(HCGF.Core.Storage.IKeyValueStorage) });
            LocalConfigInstaller.RegisterServices(builder);
            builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            builder.Register<ConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ConfigBootStep : IBootStep
    {
        private readonly IConfigService _config;
        private readonly IRemoteConfigService _remoteConfig;

        [UnityEngine.Scripting.Preserve]
        public ConfigBootStep(IConfigService config, IRemoteConfigService remoteConfig)
        {
            _config = config;
            _remoteConfig = remoteConfig;
        }

        public int Order => BootOrder.Config;
        public string Description => "Loading configs";
        public float Weight => 1f;
        public bool Retryable => true;

        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
            => UniTask.WhenAll(_config.LoadAllAsync(progress, cancellationToken), _remoteConfig.FetchAsync(cancellationToken));
    }
}
