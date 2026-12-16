using UnityEngine;
using VContainer;

namespace Game.Bootstrap
{
    public sealed partial class GameLifetimeScope
    {
        private const bool EnableAds = false;
        [SerializeField] private Game.Core.Configs.ConfigManifest configManifest;
        private TextAsset ResolveTable(string location) => configManifest.ResolveByLocation(location);

        private void InstallSelection(IContainerBuilder builder)
        {
            new HCGF.Config.ConfigInstaller().Install(builder);
            GameConfigBootStep.Register(builder, configManifest);
        }
    }
}
