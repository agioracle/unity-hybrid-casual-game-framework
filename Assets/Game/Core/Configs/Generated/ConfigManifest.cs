using UnityEngine;

namespace Game.Core.Configs
{
    /// <summary>
    /// In-package configuration manifest referenced directly by <c>GameLifetimeScope</c> (replacing <c>Assets/Resources/</c>).
    /// Auto-refreshed via <c>Game -> Refresh Config Manifest</c>.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Config Manifest", fileName = "ConfigManifest")]
    public sealed class ConfigManifest : ScriptableObject
    {
        public const string LevelsLocation = "Configs/Tables/levels";
        public const string ShopLocation = "Configs/Tables/shop";

        [Header("Design Tables (Assets/Game/Data/Configs/Tables/)")]
        public TextAsset levelsJson;
        public TextAsset shopJson;

        [Header("Localization Tables (Assets/Game/Data/Configs/Localization/)")]
        public TextAsset locEnJson;
        public TextAsset locZhJson;

        public TextAsset ResolveByLocation(string location)
        {
            switch (location)
            {
                case LevelsLocation: return levelsJson;
                case ShopLocation: return shopJson;
                default: return null;
            }
        }
    }
}
