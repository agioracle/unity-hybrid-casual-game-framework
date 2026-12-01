using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core.Configs
{
    [Serializable]
    public sealed class LevelConfigEntry
    {
        public int level = 1;
        public string bossNameKey = "boss.slime";
        public int bossHp = 85;
        public float timeLimitSeconds = 15f;
        public long rewardCoins = 50;
    }

    [Serializable]
    public sealed class LevelConfigTable
    {
        public LevelConfigEntry[] levels = Array.Empty<LevelConfigEntry>();

        public LevelConfigEntry GetLevel(int level)
        {
            if (levels != null && levels.Length > 0)
            {
                for (var i = 0; i < levels.Length; i++)
                {
                    if (levels[i].level == level) return levels[i];
                }

                // Infinite progression scaling beyond authored table rows
                var last = levels[levels.Length - 1];
                var extra = Math.Max(0, level - last.level);
                return new LevelConfigEntry
                {
                    level = level,
                    bossNameKey = last.bossNameKey,
                    bossHp = last.bossHp + extra * 35,
                    timeLimitSeconds = last.timeLimitSeconds,
                    rewardCoins = last.rewardCoins + extra * 20L,
                };
            }

            return new LevelConfigEntry
            {
                level = level,
                bossNameKey = "boss.slime",
                bossHp = 60 + level * 25,
                timeLimitSeconds = 15f,
                rewardCoins = 35L + level * 15L,
            };
        }

        public static LevelConfigTable Parse(TextAsset asset) =>
            asset != null && !string.IsNullOrEmpty(asset.text)
                ? JsonUtility.FromJson<LevelConfigTable>(asset.text) ?? new LevelConfigTable()
                : new LevelConfigTable();
    }

    [Serializable]
    public sealed class ShopOfferConfig
    {
        public string id = "";
        public string titleKey = "";
        public string costItemId = "";
        public long costAmount;
        public string rewardItemId = "";
        public long rewardAmount;
        public bool isNoAdsIap;
    }

    [Serializable]
    public sealed class ShopConfigTable
    {
        public ShopOfferConfig[] offers = Array.Empty<ShopOfferConfig>();

        public ShopOfferConfig FindById(string id)
        {
            if (offers == null || string.IsNullOrEmpty(id)) return null;
            for (var i = 0; i < offers.Length; i++)
            {
                if (string.Equals(offers[i].id, id, StringComparison.Ordinal)) return offers[i];
            }
            return null;
        }

        public static ShopConfigTable Parse(TextAsset asset) =>
            asset != null && !string.IsNullOrEmpty(asset.text)
                ? JsonUtility.FromJson<ShopConfigTable>(asset.text) ?? new ShopConfigTable()
                : new ShopConfigTable();
    }

    [Serializable]
    public sealed class LocalizationEntryDto
    {
        public string key = "";
        public string value = "";
    }

    [Serializable]
    public sealed class LocalizationTableDto
    {
        public LocalizationEntryDto[] entries = Array.Empty<LocalizationEntryDto>();

        public static Dictionary<string, string> ParseToDictionary(TextAsset asset)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (asset == null || string.IsNullOrEmpty(asset.text)) return dict;
            var dto = JsonUtility.FromJson<LocalizationTableDto>(asset.text);
            if (dto?.entries == null) return dict;
            for (var i = 0; i < dto.entries.Length; i++)
            {
                var e = dto.entries[i];
                if (!string.IsNullOrEmpty(e.key)) dict[e.key] = e.value ?? string.Empty;
            }
            return dict;
        }
    }
}
