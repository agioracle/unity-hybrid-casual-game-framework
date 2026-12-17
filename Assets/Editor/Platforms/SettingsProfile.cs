using System;
using System.IO;
using HCGF.Editor;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    [InitializeOnLoad]
    internal static class SettingsProfile
    {
        [Serializable]
        private sealed class Profile
        {
            public string gameId = "";
            public string[] resolvedModules = Array.Empty<string>();
        }

        static SettingsProfile()
        {
            SettingsChecks.ProjectGameId = () => Read()?.gameId;
            SettingsChecks.ProjectModules = () => Read()?.resolvedModules;
        }

        private static Profile Read()
        {
            const string path = "game-profile.json";
            if (!File.Exists(path)) return null;
            var profile = JsonUtility.FromJson<Profile>(File.ReadAllText(path));
            if (string.IsNullOrWhiteSpace(profile?.gameId))
                throw new InvalidDataException("Missing gameId in " + path);
            return profile;
        }
    }
}
