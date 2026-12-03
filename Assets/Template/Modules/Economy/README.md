# HCGF.Template.Economy

English | [简体中文](README.zh-CN.md)

Policy-free, zero-cross-kit-dependency Template Feature Kit providing a string-ID persistent inventory, atomic multi-item bundle debits, and multi-resource offline/online regeneration.

## Key Components

- **`InventoryModel` (`SaveableModel<InventorySaveDto>`)**:
  - Stores arbitrary currencies, consumables, keys, and shards keyed by `string` IDs (`ItemIds.Coin / Gem / Energy / Ticket`, extensible with any custom string ID without touching framework enums).
  - Exposes `ReadOnlyReactiveProperty<long> Observe(string itemId)` and `ReadOnlyReactiveProperty<int> ObserveSecondsToNextRegen(string itemId)` via R3.
  - Evaluates multiple independent `RegenRule` entries (`defaultMax`, `regenSeconds`) with optional dynamic VIP/pass overrides via `EconomySettings.maxCapacityProvider`.
- **`IEconomyService` / `EconomyService`**:
  - Direct, zero-generic-bloat domain methods: `Grant`, `GrantBundle`, `TrySpend`, and atomic `TrySpendBundle` (sums duplicate item IDs before deducting).
  - Publishes `ItemChangedEvent(itemId, delta, balance, source)` on every credit/debit so quests, flying-coin VFX, and analytics subscribe without coupling.
- **`ResourceRegenTicker`**: Allocation-free `ITickable` ticking `InventoryModel.TickAllRegens()` once per unscaled second via `OfflineRegenClock` (clock-rollback safe).
- **`EconomyInstaller`**: Registers `EconomySettings`, `InventoryModel`, `IEconomyService`, and `ResourceRegenTicker`.
