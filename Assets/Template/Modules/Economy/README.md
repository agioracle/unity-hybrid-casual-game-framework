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
- **`ResourceRegenTicker`**: `ITickable` ticking `InventoryModel.TickAllRegens()` once per unscaled second via `OfflineRegenClock` (clock-rollback safe).
- **`EconomyInstaller`**: Registers `EconomySettings`, `InventoryModel`, `IEconomyService`, and `ResourceRegenTicker`.

## Commit and input rules

`GrantAsync` / `SpendAsync` return typed results; local implementations may complete immediately. `PrepareGrant` / `PrepareSpend` only edit a supplied batch, committed by the owning domain service. DTOs are authoritative; R3 projections refresh after all data is installed. Synchronous convenience methods are local-only and throw on unresolved persistence; they cannot stand in for remote authority.

Validate all entries before effects: empty IDs, negatives, duplicate-ID sum overflow, balance overflow and null bundles are rejected. Use an explicit empty array for free operations. Empty inventories never receive initialization rewards again. Ordinary regeneration uses `Mutate` to advance revision/dirty automatically. Commits and changed regeneration allocate DTOs; minimum-device performance acceptance remains pending. Events are for presentation/analytics; consistency-critical quest progress joins the batch directly.
