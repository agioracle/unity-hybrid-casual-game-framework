using HCGF.Core.Events;
using HCGF.Save;
using UnityEngine;
using VContainer.Unity;

namespace HCGF.Template.Economy
{
    /// <summary>Published on every inventory credit/debit so Quests, Feedback (flying coins), and Analytics stay decoupled.</summary>
    public readonly struct ItemChangedEvent
    {
        public readonly string ItemId;
        public readonly long Delta;
        public readonly long Balance;
        public readonly string Source;

        public ItemChangedEvent(string itemId, long delta, long balance, string source)
        {
            ItemId = itemId;
            Delta = delta;
            Balance = balance;
            Source = source;
        }
    }

    public interface IEconomyService
    {
        void Grant(string itemId, long amount, string source = "gameplay");
        void GrantBundle(ItemStack[] items, string source = "reward");
        bool TrySpend(string itemId, long cost, string sink = "upgrade");
        bool TrySpendBundle(ItemStack[] costs, string sink = "upgrade");
    }

    /// <summary>
    /// Direct, zero-generic-bloat domain service for item/currency credits &amp; debits.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class EconomyService : IEconomyService
    {
        private readonly InventoryModel _inventory;
        private readonly IEventBus _bus;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public EconomyService(InventoryModel inventory, IEventBus bus, ISaveService save)
        {
            _inventory = inventory;
            _bus = bus;
            _save = save;
        }

        public void Grant(string itemId, long amount, string source = "gameplay")
        {
            if (amount <= 0 || string.IsNullOrEmpty(itemId)) return;
            _inventory.AddInternal(itemId, amount);
            _bus.Publish(new ItemChangedEvent(itemId, amount, _inventory.Get(itemId), source));
        }

        public void GrantBundle(ItemStack[] items, string source = "reward")
        {
            if (items == null || items.Length == 0) return;
            for (var i = 0; i < items.Length; i++)
            {
                Grant(items[i].ItemId, items[i].Amount, source);
            }
            _save.SaveDirty();
        }

        public bool TrySpend(string itemId, long cost, string sink = "upgrade")
        {
            if (!_inventory.TrySpendInternal(itemId, cost)) return false;
            if (cost > 0)
            {
                _bus.Publish(new ItemChangedEvent(itemId, -cost, _inventory.Get(itemId), sink));
            }
            return true;
        }

        public bool TrySpendBundle(ItemStack[] costs, string sink = "upgrade")
        {
            if (!_inventory.TrySpendBundleInternal(costs)) return false;
            if (costs != null)
            {
                for (var i = 0; i < costs.Length; i++)
                {
                    var id = costs[i].ItemId;
                    var cost = costs[i].Amount;
                    if (cost > 0)
                    {
                        _bus.Publish(new ItemChangedEvent(id, -cost, _inventory.Get(id), sink));
                    }
                }
            }
            return true;
        }
    }

    [UnityEngine.Scripting.Preserve]
    internal sealed class ResourceRegenTicker : ITickable
    {
        private readonly InventoryModel _inventory;
        private float _accum;

        [UnityEngine.Scripting.Preserve]
        public ResourceRegenTicker(InventoryModel inventory) => _inventory = inventory;

        public void Tick()
        {
            _accum += Time.unscaledDeltaTime;
            if (_accum < 1f) return;
            _accum = 0f;
            _inventory.TickAllRegens();
        }
    }
}
