using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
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
        UniTask<OperationResult> GrantAsync(ItemStack[] items, string source = "reward", CancellationToken ct = default);
        UniTask<OperationResult> SpendAsync(ItemStack[] costs, string sink = "spend", CancellationToken ct = default);
        void PrepareGrant(SaveBatch batch, ItemStack[] items, string source = "reward");
        bool PrepareSpend(SaveBatch batch, ItemStack[] costs, string sink = "spend");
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

        public void PrepareGrant(SaveBatch batch, ItemStack[] items, string source = "reward")
        {
            _inventory.PrepareGrant(batch, items);
            Notify(batch, items, 1, source);
        }
        public bool PrepareSpend(SaveBatch batch, ItemStack[] costs, string sink = "spend")
        {
            if (!_inventory.PrepareSpend(batch, costs)) return false;
            Notify(batch, costs, -1, sink);
            return true;
        }
        private void Notify(SaveBatch batch, ItemStack[] changes, int sign, string source)
        {
            foreach (var pair in InventoryModel.Aggregate(changes))
            {
                if (pair.Value == 0) continue;
                var id = pair.Key; var delta = sign * pair.Value;
                var balance = batch.Edit(_inventory).items.Find(x => x.id == id)?.amount ?? 0;
                batch.NotifyAfterCommit(() => _bus.Publish(new ItemChangedEvent(id, delta, balance, source)));
            }
        }
        public UniTask<OperationResult> GrantAsync(ItemStack[] items, string source = "reward", CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (!_save.IsLoaded || _save.RecoveryRequired) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "save_not_ready"));
            var batch = _save.BeginBatch(); PrepareGrant(batch, items, source);
            return UniTask.FromResult(_save.Commit(batch).ToOperationResult());
        }
        public UniTask<OperationResult> SpendAsync(ItemStack[] costs, string sink = "spend", CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return UniTask.FromResult(new OperationResult(OperationStatus.Cancelled));
            if (!_save.IsLoaded || _save.RecoveryRequired) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable, "save_not_ready"));
            var batch = _save.BeginBatch();
            return UniTask.FromResult(PrepareSpend(batch, costs, sink) ? _save.Commit(batch).ToOperationResult() :
                new OperationResult(OperationStatus.Rejected, "insufficient_balance"));
        }
        // Local-only convenience APIs. They never stand in for a remote authority operation.
        public void Grant(string itemId, long amount, string source = "gameplay") => GrantBundle(new[] { new ItemStack(itemId, amount) }, source);
        public void GrantBundle(ItemStack[] items, string source = "reward")
        {
            var batch = _save.BeginBatch(); PrepareGrant(batch, items, source); RequireCommitted(_save.Commit(batch));
        }
        public bool TrySpend(string itemId, long cost, string sink = "upgrade") => TrySpendBundle(new[] { new ItemStack(itemId, cost) }, sink);
        public bool TrySpendBundle(ItemStack[] costs, string sink = "upgrade")
        {
            var batch = _save.BeginBatch();
            if (!PrepareSpend(batch, costs, sink)) return false;
            RequireCommitted(_save.Commit(batch)); return true;
        }
        private static void RequireCommitted(SaveCommitResult result)
        {
            if (result.Status != HCGF.Core.Storage.SaveCommitStatus.Committed)
                throw new InvalidOperationException("Local operation requires recovery or retry: " + result.Status + ", " + result.CommitId);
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
