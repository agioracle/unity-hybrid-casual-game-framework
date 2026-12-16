# HCGF.Template.Economy

[简体中文](README.zh-CN.md)

`EconomyInstaller` registers `EconomySettings`, `InventoryModel`, `IEconomyService` and `ResourceRegenTicker`. The kit requires no other kit. The game sets the inventory rules.

## Read balances and regeneration times

`InventoryModel` derives from `SaveableModel<InventorySaveDto>`. Use string IDs for currencies, consumables, keys and shards. Extend `ItemIds.Coin`, `Gem`, `Energy` and `Ticket` with game IDs without changing framework enums.

- `Observe(string itemId)` returns `ReadOnlyReactiveProperty<long>`.
- `ObserveSecondsToNextRegen(string itemId)` returns `ReadOnlyReactiveProperty<int>`.
- Set `defaultMax` and `regenSeconds` for each `RegenRule`. Use `EconomySettings.maxCapacityProvider` for dynamic limits such as pass benefits.
- Once per unscaled second, `ResourceRegenTicker` calls `InventoryModel.TickAllRegens()`. `OfflineRegenClock` accounts for offline time and clock rollback.

## Change an inventory

1. Validate the entire bundle before changing balances. Reject empty IDs, negative amounts, null bundles and overflows in totals or balances. Use an explicit empty array for a free operation.
2. For local changes, `EconomyService` provides `Grant`, `GrantBundle`, `TrySpend` and `TrySpendBundle`. The last method sums duplicate IDs before one atomic debit. Synchronous calls throw if storage cannot confirm the write. They cannot establish remote authority.
3. Inspect the typed results from `GrantAsync` and `SpendAsync`. A local operation can finish immediately. For linked changes, use `PrepareGrant` or `PrepareSpend` on the same batch as required quest progress. The domain service commits once.

The DTO holds the authoritative state. R3 updates after the service installs all changes. Use `ItemChangedEvent(itemId, delta, balance, source)` for presentation and analytics after credits or debits. An empty inventory does not trigger another initial grant.

Regeneration uses `Mutate` to advance the revision and mark changes. Commits and regeneration changes allocate DTOs. Performance on minimum devices still requires measurement.
