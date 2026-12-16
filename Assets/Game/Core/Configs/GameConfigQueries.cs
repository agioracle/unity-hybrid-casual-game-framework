using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core.Configs
{
    // Hand-authored query/policy; DTO fields are generated from Sources/ConfigSource/schema.json.
    public sealed partial class LevelConfigTable
    {
        static partial void ValidateParsed(LevelConfigTable table)
        {
            var previous = 0;
            foreach (var row in table._rows)
            {
                if (row.level <= previous || row.bossHp <= 0 || row.rewardCoins < 0 || string.IsNullOrWhiteSpace(row.bossNameKey) ||
                    row.timeLimitSeconds <= 0 || float.IsNaN(row.timeLimitSeconds) || float.IsInfinity(row.timeLimitSeconds))
                    throw new ArgumentException("Invalid or unordered level configuration.");
                previous = row.level;
            }
        }
        public LevelConfigEntry GetLevel(int level)
        {
            if (_rows.Length > 0)
            {
                var authored = FindByKey(level);
                if (authored != null) return authored;

                // Infinite progression scaling beyond authored table rows
                var last = _rows[_rows.Length - 1];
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
    }

    // Hand-authored query/policy; DTO fields are generated from Sources/ConfigSource/schema.json.
    public sealed partial class ShopConfigTable
    {
        static partial void ValidateParsed(ShopConfigTable table)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in table._rows)
            {
                if (string.IsNullOrWhiteSpace(row.id) || !ids.Add(row.id) || string.IsNullOrWhiteSpace(row.titleKey) || row.costAmount < 0 || row.rewardAmount < 0)
                    throw new ArgumentException("Invalid or duplicate shop offer.");
                if (!row.isNoAdsIap && (row.rewardAmount <= 0 || !KnownItem(row.rewardItemId) ||
                    (row.costAmount == 0 ? !row.isFree : row.isFree || !KnownItem(row.costItemId))))
                    throw new ArgumentException("Shop offers require a valid reward and an explicit free/paid price.");
            }
        }
        private static bool KnownItem(string id) => id == "coin" || id == "gem" || id == "energy";
        public ShopOfferConfig FindById(string id)
        {
            return string.IsNullOrEmpty(id) ? null : FindByKey(id);
        }
    }

    public sealed partial class RewardPreviewTable
    {
        static partial void ValidateParsed(RewardPreviewTable table)
        {
            foreach (var row in table._rows)
            {
                if (row.items.Length == 0) throw new ArgumentException("Empty reward preview.");
                foreach (var item in row.items)
                    if (string.IsNullOrWhiteSpace(item.itemId) || item.amount <= 0)
                        throw new ArgumentException("Invalid reward preview.");
            }
        }
    }

    // Hand-authored query/policy; DTO fields are generated from Sources/ConfigSource/schema.json.
    public sealed partial class LocalizationTableDto
    {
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
