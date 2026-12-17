using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Lifecycle;
using HCGF.Core.Modules;
using VContainer;
using VContainer.Unity;

namespace HCGF.Config
{
    /// <summary>Registration alone never fetches. A supplied provider stays owned by its caller.</summary>
    public sealed class RemoteConfigInstaller : IInstaller
    {
        private readonly IRemoteConfigService _provider;
        private readonly bool _fetchOnBoot;

        public RemoteConfigInstaller(IRemoteConfigService provider = null, bool fetchOnBoot = false)
        {
            _provider = provider;
            _fetchOnBoot = fetchOnBoot;
        }

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.remote-config", new[] { typeof(IRemoteConfigService) });
            if (_provider == null)
                builder.Register<RemoteConfigService>(Lifetime.Singleton).As<IRemoteConfigService>();
            else
                builder.RegisterInstance<IRemoteConfigService>(_provider);
            if (_fetchOnBoot)
                builder.Register<RemoteConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
        }
    }

    /// <summary>Opt-in required fetch. Failures go through the boot pipeline independently of local loading.</summary>
    public sealed class RemoteConfigBootStep : IBootStep
    {
        private readonly IRemoteConfigService _remote;

        [UnityEngine.Scripting.Preserve]
        public RemoteConfigBootStep(IRemoteConfigService remote) => _remote = remote;

        public int Order => BootOrder.Config + 1;
        public string Description => "Fetching remote parameters";
        public float Weight => 1f;
        public bool Retryable => true;
        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _remote.FetchAsync(cancellationToken);
        }
    }

    // ============================================================================================
    // Remote Config / A/B Testing Contract
    // ============================================================================================

    /// <summary>
    /// Remote configuration &amp; A/B experiment lookup (e.g., interstitial cooldown tuning, difficulty curves, feature flags).
    /// Backends (HTTP JSON endpoint, Firebase Remote Config, WeChat Cloud, ByteDance Rangers) push string overrides via
    /// <see cref="ApplyOverrides"/> or by replacing <see cref="IRemoteConfigService"/>.
    /// </summary>
    public interface IRemoteConfigService
    {
        bool IsFetched { get; }
        UniTask FetchAsync(CancellationToken cancellationToken = default);
        void ApplyOverrides(IReadOnlyDictionary<string, string> overrides);

        string GetString(string key, string defaultValue = "");
        int GetInt(string key, int defaultValue = 0);
        float GetFloat(string key, float defaultValue = 0f);
        bool GetBool(string key, bool defaultValue = false);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class RemoteConfigService : IRemoteConfigService
    {
        private readonly Remote.RemoteValues _values = new Remote.RemoteValues();

        public bool IsFetched { get; private set; }

        public UniTask FetchAsync(CancellationToken cancellationToken = default)
        {
            IsFetched = true;
            return UniTask.CompletedTask;
        }

        public void ApplyOverrides(IReadOnlyDictionary<string, string> overrides)
        {
            if (overrides == null) return;
            _values.ApplyOverrides(overrides);
            IsFetched = true;
        }

        public string GetString(string key, string defaultValue = "") => _values.GetString(key, defaultValue);
        public int GetInt(string key, int defaultValue = 0) => _values.GetInt(key, defaultValue);
        public float GetFloat(string key, float defaultValue = 0f) => _values.GetFloat(key, defaultValue);
        public bool GetBool(string key, bool defaultValue = false) => _values.GetBool(key, defaultValue);
    }
}
