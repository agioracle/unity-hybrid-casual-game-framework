using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Save;
using R3;

namespace HCGF.Template.Economy
{
    /// <summary>Common item/currency IDs used by template kits. Games may define any additional string IDs freely.</summary>
    public static class ItemIds
    {
        public const string Coin = "coin";
        public const string Gem = "gem";
        public const string Energy = "energy";
        public const string Ticket = "ticket";
    }

    [Serializable]
    public struct ItemStack
    {
        public string itemId;
        public long amount;

        public string ItemId => itemId;
        public long Amount => amount;

        public ItemStack(string itemId, long amount)
        {
            this.itemId = itemId;
            this.amount = amount;
        }
    }

    [Serializable]
    public sealed class RegenRule
    {
        public string itemId;
        public long defaultMax = 30;
        public int regenSeconds = 300;
    }

    [Serializable]
    public sealed class InventoryItemDto
    {
        public string id;
        public long amount;
    }

    [Serializable]
    public sealed class RegenAnchorDto
    {
        public string id;
        public long anchorUtc;
    }

    [Serializable]
    public sealed class InventorySaveDto
    {
        public int version = 2;
        public List<InventoryItemDto> items = new List<InventoryItemDto>();
        public List<RegenAnchorDto> regenAnchors = new List<RegenAnchorDto>();
    }

    [Serializable]
    public sealed class EconomySettings
    {
        public ItemStack[] initialItems =
        {
            new ItemStack(ItemIds.Coin, 100),
            new ItemStack(ItemIds.Gem, 10),
            new ItemStack(ItemIds.Energy, 30),
        };

        public RegenRule[] regenRules =
        {
            new RegenRule { itemId = ItemIds.Energy, defaultMax = 30, regenSeconds = 300 },
        };

        /// <summary>
        /// Optional dynamic capacity provider (e.g. VIP/pass bonuses).
        /// Return a positive value to override <see cref="RegenRule.defaultMax"/>; return &lt;= 0 to use the rule default.
        /// </summary>
        [NonSerialized]
        public Func<string, long> maxCapacityProvider;
    }

    /// <summary>
    /// Flexible, string-ID driven persistent inventory &amp; configurable regeneration model (MVP Model).
    /// Supports arbitrary currencies, shards, keys, consumables, and multiple independent regenerating resources.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class InventoryModel : SaveableModel<InventorySaveDto>, IDisposable
    {
        private readonly EconomySettings _settings;
        private readonly ITimeService _time;
        private readonly Dictionary<string, ReactiveProperty<long>> _items =
            new Dictionary<string, ReactiveProperty<long>>(16, StringComparer.Ordinal);
        private readonly Dictionary<string, RegenRule> _regenRules =
            new Dictionary<string, RegenRule>(4, StringComparer.Ordinal);
        private readonly Dictionary<string, long> _regenAnchors =
            new Dictionary<string, long>(4, StringComparer.Ordinal);
        private readonly Dictionary<string, ReactiveProperty<int>> _secondsToNextRegen =
            new Dictionary<string, ReactiveProperty<int>>(4, StringComparer.Ordinal);

        [UnityEngine.Scripting.Preserve]
        public InventoryModel(EconomySettings settings, ITimeService time)
        {
            _settings = settings ?? new EconomySettings();
            _time = time;

            if (_settings.regenRules != null)
            {
                for (var i = 0; i < _settings.regenRules.Length; i++)
                {
                    var rule = _settings.regenRules[i];
                    if (rule == null || string.IsNullOrEmpty(rule.itemId) || rule.regenSeconds <= 0) continue;
                    _regenRules[rule.itemId] = rule;
                }
            }
        }

        public override string SaveKey => "tpl.economy.inventory";

        public int MaxEnergy => (int)GetMaxCapacity(ItemIds.Energy);
        public ReadOnlyReactiveProperty<int> SecondsToNextEnergy => ObserveSecondsToNextRegen(ItemIds.Energy);

        public long GetMaxCapacity(string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || !_regenRules.TryGetValue(itemId, out var rule)) return 0;
            if (_settings.maxCapacityProvider != null)
            {
                var dynamicMax = _settings.maxCapacityProvider(itemId);
                if (dynamicMax > 0) return dynamicMax;
            }
            return rule.defaultMax;
        }

        public ReadOnlyReactiveProperty<int> ObserveSecondsToNextRegen(string itemId) => GetOrCreateRegenCountdown(itemId);

        public ReadOnlyReactiveProperty<long> Observe(string itemId) => GetOrCreate(itemId);
        public long Get(string itemId) => GetOrCreate(itemId).CurrentValue;
        public bool CanAfford(string itemId, long cost) => cost >= 0 && Get(itemId) >= cost;

        public bool CanAffordBundle(ItemStack[] costs)
        {
            if (costs == null || costs.Length == 0) return true;
            for (var i = 0; i < costs.Length; i++)
            {
                var id = costs[i].itemId;
                var amount = costs[i].amount;
                if (string.IsNullOrEmpty(id) || amount < 0) return false;
                if (amount == 0) continue;

                // Sum duplicate itemIds in the bundle without heap allocation.
                var required = amount;
                var seenEarlier = false;
                for (var j = 0; j < i; j++)
                {
                    if (costs[j].itemId == id)
                    {
                        seenEarlier = true;
                        break;
                    }
                }
                if (seenEarlier) continue;

                for (var k = i + 1; k < costs.Length; k++)
                {
                    if (costs[k].itemId == id) required += costs[k].amount;
                }

                if (Get(id) < required) return false;
            }
            return true;
        }

        internal void AddInternal(string itemId, long delta)
        {
            if (string.IsNullOrEmpty(itemId) || delta <= 0) return;
            var prop = GetOrCreate(itemId);
            var next = prop.CurrentValue + delta;
            prop.Value = next;

            if (_regenRules.ContainsKey(itemId))
            {
                var maxCap = GetMaxCapacity(itemId);
                if (maxCap > 0 && next >= maxCap)
                {
                    _regenAnchors[itemId] = 0;
                    GetOrCreateRegenCountdown(itemId).Value = 0;
                }
            }
            MarkDirty();
        }

        internal bool TrySpendInternal(string itemId, long cost)
        {
            if (string.IsNullOrEmpty(itemId) || cost < 0) return false;
            if (cost == 0) return true;
            var prop = GetOrCreate(itemId);
            if (prop.CurrentValue < cost) return false;

            DeductUnchecked(itemId, cost, prop);
            MarkDirty();
            return true;
        }

        // Atomic multi-item spend: validates the entire bundle before mutating any balance.
        internal bool TrySpendBundleInternal(ItemStack[] costs)
        {
            if (!CanAffordBundle(costs)) return false;
            if (costs == null || costs.Length == 0) return true;

            var anyChanged = false;
            for (var i = 0; i < costs.Length; i++)
            {
                var id = costs[i].itemId;
                var cost = costs[i].amount;
                if (cost <= 0) continue;
                DeductUnchecked(id, cost, GetOrCreate(id));
                anyChanged = true;
            }

            if (anyChanged) MarkDirty();
            return true;
        }

        public void TickAllRegens()
        {
            foreach (var kv in _regenRules)
            {
                var itemId = kv.Key;
                var rule = kv.Value;
                var maxCap = GetMaxCapacity(itemId);
                if (maxCap <= 0) continue;

                var prop = GetOrCreate(itemId);
                _regenAnchors.TryGetValue(itemId, out var anchorUtc);

                var eval = OfflineRegenClock.Evaluate(
                    prop.CurrentValue,
                    maxCap,
                    rule.regenSeconds,
                    anchorUtc,
                    _time.UtcNowSeconds);

                if (eval.NewAmount != prop.CurrentValue) prop.Value = eval.NewAmount;
                if (eval.NewAnchorUtc != anchorUtc) _regenAnchors[itemId] = eval.NewAnchorUtc;
                if (eval.Changed) MarkDirty();
                GetOrCreateRegenCountdown(itemId).Value = eval.SecondsToNext;
            }
        }

        protected override void OnLoaded()
        {
            _regenAnchors.Clear();
            if (Data.regenAnchors != null)
            {
                for (var i = 0; i < Data.regenAnchors.Count; i++)
                {
                    var a = Data.regenAnchors[i];
                    if (!string.IsNullOrEmpty(a.id)) _regenAnchors[a.id] = a.anchorUtc;
                }
            }

            foreach (var prop in _items.Values) prop.Value = 0;

            if (Data.items == null || Data.items.Count == 0)
            {
                if (_settings.initialItems != null)
                {
                    for (var i = 0; i < _settings.initialItems.Length; i++)
                    {
                        var item = _settings.initialItems[i];
                        if (!string.IsNullOrEmpty(item.itemId) && item.amount > 0)
                        {
                            GetOrCreate(item.itemId).Value = item.amount;
                        }
                    }
                }
            }
            else
            {
                for (var i = 0; i < Data.items.Count; i++)
                {
                    var dto = Data.items[i];
                    if (!string.IsNullOrEmpty(dto.id)) GetOrCreate(dto.id).Value = dto.amount;
                }
            }

            TickAllRegens();
        }

        protected override void OnBeforeSave()
        {
            Data.items.Clear();
            foreach (var kv in _items)
            {
                Data.items.Add(new InventoryItemDto { id = kv.Key, amount = kv.Value.CurrentValue });
            }

            Data.regenAnchors.Clear();
            foreach (var kv in _regenAnchors)
            {
                if (kv.Value > 0)
                {
                    Data.regenAnchors.Add(new RegenAnchorDto { id = kv.Key, anchorUtc = kv.Value });
                }
            }
        }

        public void Dispose()
        {
            foreach (var prop in _items.Values) prop.Dispose();
            _items.Clear();
            foreach (var prop in _secondsToNextRegen.Values) prop.Dispose();
            _secondsToNextRegen.Clear();
        }

        private void DeductUnchecked(string itemId, long cost, ReactiveProperty<long> prop)
        {
            var hasRegen = _regenRules.ContainsKey(itemId);
            var maxCap = hasRegen ? GetMaxCapacity(itemId) : 0;
            var wasFull = hasRegen && maxCap > 0 && prop.CurrentValue >= maxCap;

            prop.Value -= cost;

            // Start the regen timer only when dropping from full -> below cap so an active timer is never reset.
            if (wasFull && prop.CurrentValue < maxCap)
            {
                _regenAnchors[itemId] = _time.UtcNowSeconds;
            }
        }

        private ReactiveProperty<long> GetOrCreate(string itemId)
        {
            if (!_items.TryGetValue(itemId, out var prop))
            {
                prop = new ReactiveProperty<long>(0);
                _items.Add(itemId, prop);
            }
            return prop;
        }

        private ReactiveProperty<int> GetOrCreateRegenCountdown(string itemId)
        {
            if (!_secondsToNextRegen.TryGetValue(itemId, out var prop))
            {
                prop = new ReactiveProperty<int>(0);
                _secondsToNextRegen.Add(itemId, prop);
            }
            return prop;
        }
    }
}
