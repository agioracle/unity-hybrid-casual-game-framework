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
        public override string ModuleId => "hcgf.template.economy";
        public override int SchemaVersion => 2;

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
        public long Get(string itemId) => Amount(Data, itemId);
        public bool CanAfford(string itemId, long cost) => !string.IsNullOrWhiteSpace(itemId) && cost >= 0 && Get(itemId) >= cost;
        public bool CanAffordBundle(ItemStack[] costs)
        {
            var totals = Aggregate(costs);
            foreach (var pair in totals) if (Get(pair.Key) < pair.Value) return false;
            return true;
        }
        internal static Dictionary<string, long> Aggregate(ItemStack[] items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items), "Use an explicit empty bundle for a free operation.");
            var totals = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.itemId) || item.amount < 0) throw new ArgumentException("Bundle requires valid IDs and nonnegative amounts.");
                totals.TryGetValue(item.itemId, out var amount);
                totals[item.itemId] = checked(amount + item.amount);
            }
            return totals;
        }
        internal bool PrepareSpend(SaveBatch batch, ItemStack[] costs)
        {
            var totals = Aggregate(costs);
            var data = batch.Edit(this);
            foreach (var pair in totals) if (Amount(data, pair.Key) < pair.Value) return false;
            foreach (var pair in totals) Change(data, pair.Key, -pair.Value);
            return true;
        }
        internal void PrepareGrant(SaveBatch batch, ItemStack[] items)
        {
            var totals = Aggregate(items);
            var data = batch.Edit(this);
            // Validate every balance before editing the draft, including overflow.
            foreach (var pair in totals) checked { _ = Amount(data, pair.Key) + pair.Value; }
            foreach (var pair in totals) Change(data, pair.Key, pair.Value);
        }
        private static long Amount(InventorySaveDto data, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Item ID is required.", nameof(id));
            return data.items.Find(x => x.id == id)?.amount ?? 0;
        }
        private void Change(InventorySaveDto data, string id, long delta)
        {
            var item = data.items.Find(x => x.id == id);
            if (item == null) { item = new InventoryItemDto { id = id }; data.items.Add(item); }
            var before = item.amount;
            item.amount = checked(before + delta);
            var cap = GetMaxCapacity(id);
            if (cap <= 0) return;
            if (item.amount >= cap) SetAnchor(data, id, 0);
            else if (before >= cap) SetAnchor(data, id, _time.UtcNowSeconds);
        }
        private static void SetAnchor(InventorySaveDto data, string id, long time)
        {
            var anchor = data.regenAnchors.Find(x => x.id == id);
            if (anchor == null) { anchor = new RegenAnchorDto { id = id }; data.regenAnchors.Add(anchor); }
            anchor.anchorUtc = time;
        }
        public void TickAllRegens()
        {
            if (!HasSnapshot) return;
            foreach (var pair in _regenRules)
            {
                var id = pair.Key;
                var cap = GetMaxCapacity(id);
                if (cap <= 0) continue;
                var amount = Get(id);
                var anchor = Data.regenAnchors.Find(x => x.id == id)?.anchorUtc ?? 0;
                var eval = OfflineRegenClock.Evaluate(amount, cap, pair.Value.regenSeconds, anchor, _time.UtcNowSeconds);
                if (eval.Changed) Mutate(data =>
                {
                    var item = data.items.Find(x => x.id == id);
                    if (item == null) { item = new InventoryItemDto { id = id }; data.items.Add(item); }
                    item.amount = eval.NewAmount;
                    SetAnchor(data, id, eval.NewAnchorUtc);
                });
                GetOrCreateRegenCountdown(id).Value = eval.SecondsToNext;
            }
        }

        protected override InventorySaveDto CreateDefaultData()
        {
            var result = new InventorySaveDto();
            if (_settings.initialItems != null)
                foreach (var item in _settings.initialItems)
                {
                    if (string.IsNullOrWhiteSpace(item.itemId) || item.amount < 0)
                        throw new InvalidOperationException("Initial inventory entries require valid IDs and nonnegative amounts.");
                    var existing = result.items.Find(x => x.id == item.itemId);
                    if (existing == null) result.items.Add(new InventoryItemDto { id = item.itemId, amount = item.amount });
                    else existing.amount = checked(existing.amount + item.amount);
                }
            return result;
        }

        protected override void Validate(InventorySaveDto data)
        {
            if (data.version > SchemaVersion) throw new NotSupportedException("Future inventory schema.");
            if (data.items == null || data.regenAnchors == null) throw new InvalidOperationException("Inventory lists are required.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in data.items)
                if (item == null || string.IsNullOrWhiteSpace(item.id) || item.amount < 0 || !ids.Add(item.id))
                    throw new InvalidOperationException("Invalid or duplicate inventory entry.");
            ids.Clear();
            foreach (var anchor in data.regenAnchors)
                if (anchor == null || string.IsNullOrWhiteSpace(anchor.id) || anchor.anchorUtc < 0 || !ids.Add(anchor.id))
                    throw new InvalidOperationException("Invalid or duplicate regeneration anchor.");
        }
        protected override void OnLoaded()
        {
            foreach (var pair in _items) pair.Value.Value = Get(pair.Key);
            foreach (var item in Data.items) GetOrCreate(item.id).Value = item.amount;
        }

        public void Dispose()
        {
            foreach (var prop in _items.Values) prop.Dispose();
            _items.Clear();
            foreach (var prop in _secondsToNextRegen.Values) prop.Dispose();
            _secondsToNextRegen.Clear();
        }

        private ReactiveProperty<long> GetOrCreate(string itemId)
        {
            if (!_items.TryGetValue(itemId, out var prop))
            {
                prop = new ReactiveProperty<long>(Get(itemId));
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
