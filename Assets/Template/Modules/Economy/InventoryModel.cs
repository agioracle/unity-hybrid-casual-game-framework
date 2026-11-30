using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Save;
using R3;
using UnityEngine;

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
    public readonly struct ItemStack
    {
        public readonly string ItemId;
        public readonly long Amount;

        public ItemStack(string itemId, long amount)
        {
            ItemId = itemId;
            Amount = amount;
        }
    }

    [Serializable]
    public sealed class InventoryItemDto
    {
        public string id;
        public long amount;
    }

    [Serializable]
    public sealed class InventorySaveDto
    {
        public int version = 1;
        public List<InventoryItemDto> items = new List<InventoryItemDto>();
        public long lastEnergyAnchorUtc;
    }

    [Serializable]
    public sealed class EconomySettings
    {
        public long initialCoins = 100;
        public long initialGems = 10;
        public int maxEnergy = 30;
        public int energyRegenSeconds = 300;
    }

    /// <summary>
    /// Flexible, string-ID driven persistent inventory &amp; stamina model (MVP Model).
    /// Supports arbitrary currencies, shards, keys, and consumables without editing any framework enum.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class InventoryModel : SaveableModel<InventorySaveDto>, IDisposable
    {
        private readonly EconomySettings _settings;
        private readonly ITimeService _time;
        private readonly Dictionary<string, ReactiveProperty<long>> _items =
            new Dictionary<string, ReactiveProperty<long>>(16, StringComparer.Ordinal);
        private readonly ReactiveProperty<int> _secondsToNextEnergy = new ReactiveProperty<int>(0);

        [UnityEngine.Scripting.Preserve]
        public InventoryModel(EconomySettings settings, ITimeService time)
        {
            _settings = settings;
            _time = time;
        }

        public override string SaveKey => "tpl.economy.inventory";

        public int MaxEnergy => _settings.maxEnergy;
        public ReadOnlyReactiveProperty<int> SecondsToNextEnergy => _secondsToNextEnergy;

        public ReadOnlyReactiveProperty<long> Observe(string itemId) => GetOrCreate(itemId);
        public long Get(string itemId) => GetOrCreate(itemId).CurrentValue;
        public bool CanAfford(string itemId, long cost) => cost >= 0 && Get(itemId) >= cost;

        internal void AddInternal(string itemId, long delta)
        {
            if (string.IsNullOrEmpty(itemId) || delta <= 0) return;
            var prop = GetOrCreate(itemId);
            var next = prop.CurrentValue + delta;
            prop.Value = next;
            if (itemId == ItemIds.Energy && next >= _settings.maxEnergy)
            {
                Data.lastEnergyAnchorUtc = 0;
                _secondsToNextEnergy.Value = 0;
            }
            MarkDirty();
        }

        internal bool TrySpendInternal(string itemId, long cost)
        {
            if (string.IsNullOrEmpty(itemId) || cost < 0) return false;
            if (cost == 0) return true;
            var prop = GetOrCreate(itemId);
            if (prop.CurrentValue < cost) return false;

            var wasFullEnergy = itemId == ItemIds.Energy && prop.CurrentValue >= _settings.maxEnergy;
            prop.Value -= cost;
            if (wasFullEnergy && prop.Value < _settings.maxEnergy)
            {
                Data.lastEnergyAnchorUtc = _time.UtcNowSeconds;
            }
            MarkDirty();
            return true;
        }

        internal void TickEnergyRegen()
        {
            var energy = GetOrCreate(ItemIds.Energy);
            var eval = OfflineRegenClock.Evaluate(
                energy.CurrentValue,
                _settings.maxEnergy,
                _settings.energyRegenSeconds,
                Data.lastEnergyAnchorUtc,
                _time.UtcNowSeconds);

            if (eval.NewAmount != energy.CurrentValue) energy.Value = eval.NewAmount;
            if (eval.NewAnchorUtc != Data.lastEnergyAnchorUtc) Data.lastEnergyAnchorUtc = eval.NewAnchorUtc;
            if (eval.Changed) MarkDirty();
            _secondsToNextEnergy.Value = eval.SecondsToNext;
        }

        protected override void OnLoaded()
        {
            if (Data.items.Count == 0)
            {
                GetOrCreate(ItemIds.Coin).Value = _settings.initialCoins;
                GetOrCreate(ItemIds.Gem).Value = _settings.initialGems;
                GetOrCreate(ItemIds.Energy).Value = _settings.maxEnergy;
                MarkDirty();
            }
            else
            {
                foreach (var prop in _items.Values) prop.Value = 0;
                for (var i = 0; i < Data.items.Count; i++)
                {
                    var dto = Data.items[i];
                    if (!string.IsNullOrEmpty(dto.id)) GetOrCreate(dto.id).Value = dto.amount;
                }
            }

            TickEnergyRegen();
        }

        protected override void OnBeforeSave()
        {
            Data.items.Clear();
            foreach (var kv in _items)
            {
                Data.items.Add(new InventoryItemDto { id = kv.Key, amount = kv.Value.CurrentValue });
            }
        }

        public void Dispose()
        {
            foreach (var prop in _items.Values) prop.Dispose();
            _items.Clear();
            _secondsToNextEnergy.Dispose();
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
    }
}
