using System.Collections.Generic;
using System.Linq;
using Game.Core.Configs;
using HCGF.Config;

namespace Game.Bootstrap
{
    public sealed class StartupMessage
    {
        private readonly IConfigService _configs;
        private readonly ILocalizationService _languages;

        [UnityEngine.Scripting.Preserve]
        public StartupMessage(IEnumerable<IConfigService> configs, IEnumerable<ILocalizationService> languages)
        {
            _configs = configs.SingleOrDefault();
            _languages = languages.SingleOrDefault();
        }

        public string Read()
        {
            var key = _configs == null ? "startup.ready" : _configs.Get<ProjectSettingsTable>().FindByKey("startup").textKey;
            return _languages == null ? "Framework ready" : _languages.Get(key);
        }
    }
}
