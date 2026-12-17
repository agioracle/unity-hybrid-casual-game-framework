using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using HCGF.Config;
using VContainer;
using HCGF.Core.Lifecycle;

namespace Game.Bootstrap
{
    /// <summary>
    /// Boot step executing just before local table loading to register strongly-typed game tables
    /// into <see cref="IConfigService"/> and load localization dictionaries into <see cref="ILocalizationService"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameConfigBootStep : IBootStep
    {
        private readonly IConfigService _configs;
        private readonly ILocalizationService _loc;
        private readonly ConfigManifest _manifest;

        [UnityEngine.Scripting.Preserve]
        public GameConfigBootStep(IConfigService configs, ILocalizationService loc, ConfigManifest manifest)
        {
            _configs = configs;
            _loc = loc;
            _manifest = manifest;
        }

        public static void Register(IContainerBuilder builder, ConfigManifest manifest)
        {
            builder.RegisterInstance(manifest);
            builder.Register(r => new GameConfigBootStep(
                r.TryResolve<IConfigService>(out var tables) ? tables : null,
                r.TryResolve<ILocalizationService>(out var languages) ? languages : null,
                manifest), Lifetime.Singleton).As<IBootStep>();
        }

        public int Order => BootOrder.Config - 1;
        public string Description => "Registering game configs & localization";
        public float Weight => 0.25f;
        public bool Retryable => false;

        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            _manifest.Register(_configs, _loc);
            progress?.Report(1f);
            return UniTask.CompletedTask;
        }
    }
}
