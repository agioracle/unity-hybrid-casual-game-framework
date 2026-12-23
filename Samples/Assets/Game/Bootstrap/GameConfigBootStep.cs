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
            builder.Register<GameConfigBootStep>(Lifetime.Singleton).As<IBootStep>();
        }

        public int Order => BootOrder.Config - 1;
        public string Description => "Registering game configs & localization";
        public float Weight => 0.25f;
        public bool Retryable => false;

        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            if (_manifest != null)
            {
                if (_manifest.levelsJson != null)
                    _configs.Register(ConfigManifest.LevelsLocation, LevelConfigTable.Parse);
                if (_manifest.shopJson != null)
                    _configs.Register(ConfigManifest.ShopLocation, ShopConfigTable.Parse);
                if (_manifest.previewsJson != null)
                    _configs.Register(ConfigManifest.PreviewsLocation, RewardPreviewTable.Parse);
                if (_manifest.resultAdsJson != null)
                    _configs.Register(ConfigManifest.ResultAdsLocation, ResultAdTable.Parse);
                if (_manifest.locEnJson != null)
                    _loc.LoadLanguageTable("en", LocalizationTableDto.ParseToDictionary(_manifest.locEnJson));
                if (_manifest.locZhJson != null)
                    _loc.LoadLanguageTable("zh", LocalizationTableDto.ParseToDictionary(_manifest.locZhJson));
            }

            progress?.Report(1f);
            return UniTask.CompletedTask;
        }
    }
}
