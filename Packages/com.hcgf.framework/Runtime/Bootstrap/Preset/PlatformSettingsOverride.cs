using System;
using HCGF.Platform;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Editor")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Tests")]

namespace HCGF.Bootstrap
{
    /// <summary>Optional target-specific values. Identity and save policy always come from the base preset.</summary>
    internal sealed class PlatformSettingsOverride : ScriptableObject
    {
        [Tooltip("Zero inherits the base frame rate.")]
        [Range(0, 120)] public int targetFrameRate;
        public bool overrideApi;
        public string baseUrl = "";
        public bool overrideCdn;
        public string hostServer = "";
        public string fallbackHostServer = "";
        [Tooltip("Replace both the default ID and all rewarded mappings. Empty values clear inherited IDs.")]
        public bool overrideRewarded;
        public string rewardedAdUnitId = "";
        public AdPlacementEntry[] rewardedPlacements = Array.Empty<AdPlacementEntry>();
        [Tooltip("Replace both the default ID and all interstitial mappings.")]
        public bool overrideInterstitial;
        public string interstitialAdUnitId = "";
        public AdPlacementEntry[] interstitialPlacements = Array.Empty<AdPlacementEntry>();

        internal FrameworkSettings CreateEffective(FrameworkSettings source)
        {
            var result = Instantiate(source);
            result.hideFlags = HideFlags.HideAndDontSave;
            // Unity cloning skips this non-serialized, explicit migration opt-in.
            result.save.importUnscopedGuestSaves = source.save.importUnscopedGuestSaves;
            if (targetFrameRate != 0) result.platform.targetFrameRate = Mathf.Clamp(targetFrameRate, 30, 120);
            if (overrideApi) result.network.baseUrl = baseUrl;
            if (overrideCdn)
            {
                result.assets.hostServer = hostServer;
                result.assets.fallbackHostServer = fallbackHostServer;
            }
            if (overrideRewarded)
            {
                result.platform.rewardedAdUnitId = rewardedAdUnitId;
                result.platform.rewardedPlacements = rewardedPlacements?.Clone() as AdPlacementEntry[] ?? Array.Empty<AdPlacementEntry>();
            }
            if (overrideInterstitial)
            {
                result.platform.interstitialAdUnitId = interstitialAdUnitId;
                result.platform.interstitialPlacements = interstitialPlacements?.Clone() as AdPlacementEntry[] ?? Array.Empty<AdPlacementEntry>();
            }
            return result;
        }
    }
}
