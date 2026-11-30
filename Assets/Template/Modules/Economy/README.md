# HCGF.Template.Economy

English | [简体中文](README.zh-CN.md)

Pluggable Game Template kit providing a flexible, string-ID driven persistent inventory, reward bundles, and offline/online energy regeneration with zero generic CommandBus bloat.

## Key Components

- **`InventoryModel` (`SaveableModel<InventorySaveDto>`)**: Stores arbitrary item/currency balances by `string` ID (`ItemIds.Coin / Gem / Energy / Ticket`, or any custom ID like `"hero_shard"`), exposing `ReadOnlyReactiveProperty<long> Observe(string itemId)` via R3.
- **`IEconomyService` / `EconomyService`**: Direct, transparent domain methods (`Grant`, `GrantBundle`, `TrySpend`) that mutate `InventoryModel` and publish `ItemChangedEvent` so `Template.LiveOps`, `Template.Monetization`, and `Template.UI` stay 100% decoupled.
- **Offline/Online Energy Regen**: Powered by `OfflineRegenClock` + `ITimeService` and ticked once per second by `EnergyRegenTicker`.
- **`EconomyInstaller`**: Installs `EconomySettings`, `InventoryModel`, `EconomyService`, and `EnergyRegenTicker`.

## Quick Usage

```csharp
new EconomyInstaller(new EconomySettings { initialCoins = 100, maxEnergy = 30 }).Install(builder);

if (_economy.TrySpend(ItemIds.Coin, 50, "upgrade"))
    _economy.Grant("hero_shard", 3, "chest");
```
