using System;
using System.Collections.Generic;
using HCGF.Assets;
using HCGF.Platform;
using UnityEditor;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Project.Editor")]

namespace HCGF.Editor
{
    internal static class SettingsChecks
    {
        // The host owns profile metadata. Standalone package consumers need no project files.
        internal static Func<string> ProjectGameId;
        internal static Func<string[]> ProjectModules;

        internal static void Identity(string gameId, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(gameId) || gameId.Length > 256)
                errors.Add("[Session] Game ID must contain 1..256 nonblank characters.");
            else if (ProjectGameId?.Invoke() is string expected && expected != gameId)
                errors.Add("[Session] Boot game ID differs from game-profile.json. Restore the original ID or migrate saves explicitly.");
        }

        internal static bool ProductionUrl(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
               !uri.IsLoopback && !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo) &&
               string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

        internal static void Resources(Dictionary<Type, Type> selected, List<object> installed,
            BuildTarget target, List<string> issues)
        {
            if (!selected.TryGetValue(typeof(IAssetService), out var backend) || backend != typeof(YooAssetService))
                return;
            // A custom factory can supply its own file system and origin.
            if (!selected.TryGetValue(typeof(IYooInitParametersFactory), out var factory) ||
                factory != typeof(DefaultYooInitParametersFactory)) return;
            if (!(installed.Find(x => x is AssetSettings) is AssetSettings assets))
            {
                issues.Add("[Assets] Register the selected YooAsset settings as an instance.");
                return;
            }
            var mode = target == BuildTarget.WebGL ? assets.webPlayMode : assets.appPlayMode;
            if (mode == AssetPlayMode.Offline) return;
            if (mode != AssetPlayMode.Host && mode != AssetPlayMode.Web)
                issues.Add("[Assets] Select a player-compatible YooAsset mode.");
            else if (!ProductionUrl(assets.hostServer) ||
                     (!string.IsNullOrEmpty(assets.fallbackHostServer) && !ProductionUrl(assets.fallbackHostServer)))
                issues.Add("[Assets] Remote YooAsset requires a non-local HTTPS CDN and an optional HTTPS fallback.");
        }

        internal static void Ads(PlatformSettings platform, List<string> issues)
        {
            if (!MiniGameAssetValidator.HasAdConfiguration(platform))
                issues.Add("[Ads] Configure a rewarded or interstitial unit. Banner IDs alone are unsupported.");
            CheckMappings("rewarded", platform.rewardedPlacements);
            CheckMappings("interstitial", platform.interstitialPlacements);

            CheckRequired("rewarded", platform.requiredRewardedPlacements, platform.ResolveRewardedUnitId);
            CheckRequired("interstitial", platform.requiredInterstitialPlacements, platform.ResolveInterstitialUnitId);

            void CheckRequired(string format, string[] placements, Func<string, string> resolve)
            {
                foreach (var placement in placements ?? Array.Empty<string>())
                    if (string.IsNullOrWhiteSpace(placement) || string.IsNullOrWhiteSpace(resolve(placement)))
                        issues.Add($"[Ads] Missing {format} unit for required placement '{placement}'.");
            }

            void CheckMappings(string format, AdPlacementEntry[] entries)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entries ?? Array.Empty<AdPlacementEntry>())
                    if (string.IsNullOrWhiteSpace(entry.placement) || string.IsNullOrWhiteSpace(entry.adUnitId) ||
                        !seen.Add(entry.placement))
                        issues.Add($"[Ads] Empty or duplicate {format} placement or missing unit ID.");
            }
        }
    }
}
