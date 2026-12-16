using Game.Core.Configs;
using HCGF.Config;

namespace Game.Bootstrap
{
    public sealed class StartupMessage
    {
        private readonly IConfigService _configs;
        private readonly ILocalizationService _languages;

        [UnityEngine.Scripting.Preserve]
        public StartupMessage(IConfigService configs, ILocalizationService languages)
        {
            _configs = configs;
            _languages = languages;
        }

        public string Read() => _languages.Get(_configs.Get<ProjectSettingsTable>().FindByKey("startup").textKey);
    }
}
