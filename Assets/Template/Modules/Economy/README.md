# Economy kit (HCGF.Template.Economy)

[简体中文](README.zh-CN.md)

Persistent string-ID inventory, atomic bundle spending and offline-aware resource regeneration. Games define their own item IDs, prices, drop tables and UI without modifying framework code.

| | |
|---|---|
| Assembly | `HCGF.Template.Economy` (namespace `HCGF.Template.Economy`) |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.md), [HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.md), UniTask, VContainer, R3.Unity |
| Installed by | `EconomyInstaller` / module ID `economy` in **HCGF → Create Game** |

## When to use

Use this kit for currencies, energy/stamina, consumables, shards or keys that persist in the player's save and need reactive HUD bindings or timed regeneration. Omit it if your game has no persistent wallet or inventory.

## Setup

Register `EconomyInstaller` in `ConfigureGame` inside your `GameLifetimeScope`. It registers `EconomySettings`, `InventoryModel` (save key `tpl.economy.inventory`, schema version `2`), `IEconomyService` (`EconomyService`) and `ResourceRegenTicker` (`ITickable`, ticks once per unscaled second).

```csharp
new EconomyInstaller(new EconomySettings
{
    initialItems = new[]
    {
        new ItemStack(ItemIds.Coin, 100),
        new ItemStack(ItemIds.Gem, 10),
        new ItemStack(ItemIds.Energy, 30),
    },
    regenRules = new[]
    {
        new RegenRule { itemId = ItemIds.Energy, defaultMax = 30, regenSeconds = 300 },
    },
    // Optional: return > 0 to override defaultMax dynamically (e.g. VIP cap bonus).
    maxCapacityProvider = itemId => 0L,
}).Install(builder);
```

## Usage

| Type | Purpose |
|---|---|
| `ItemIds` | Common string constants (`Coin`, `Gem`, `Energy`, `Ticket`); games may use any non-empty string ID. |
| `ItemStack` | Serializable `(itemId, amount)` pair used for grants and costs. |
| `RegenRule` | Per-item `defaultMax` and `regenSeconds` regeneration settings. |
| `InventoryModel` | `SaveableModel<InventorySaveDto>` with `Get`, `Observe`, `CanAfford`, `CanAffordBundle`, `GetMaxCapacity`, `ObserveSecondsToNextRegen` and `TickAllRegens`. |
| `IEconomyService` | `GrantAsync`, `SpendAsync`, `PrepareGrant`, `PrepareSpend`, and local convenience methods `Grant`, `GrantBundle`, `TrySpend`, `TrySpendBundle`. |
| `ItemChangedEvent` | Published on `IEventBus` after commit with `ItemId`, `Delta`, `Balance` and `Source`. |

Prepare related changes in one `SaveBatch` so inventory, quest progress and claims commit atomically:

```csharp
var batch = _save.BeginBatch();
if (!_economy.PrepareSpend(batch, new[] { new ItemStack(ItemIds.Coin, 50) }, "upgrade"))
    return new OperationResult(OperationStatus.Rejected, "insufficient_balance");

// Prepare other domain mutations on the same batch, then commit once.
var result = _save.Commit(batch).ToOperationResult();
```

Observe balances and regeneration countdowns in a presenter's `OnOpenAsync` using `OpenBindings`:

```csharp
_inventory.Observe(ItemIds.Energy).Subscribe(v => View.SetEnergy(v)).AddTo(OpenBindings);
_inventory.ObserveSecondsToNextRegen(ItemIds.Energy).Subscribe(s => View.SetCountdown(s)).AddTo(OpenBindings);
```

## Rules

- Always pass an explicit empty `ItemStack[]` for a zero-cost operation; `null` bundles, empty IDs, negative amounts and `long` overflows throw.
- Use `PrepareGrant` / `PrepareSpend` inside a shared `SaveBatch` whenever an inventory change is coupled to a claim, upgrade or quest update; never commit them separately.
- Never use `Grant`, `GrantBundle`, `TrySpend` or `TrySpendBundle` for remote-authority transactions; they are local-only helpers and throw `InvalidOperationException` if storage does not confirm `Committed`.
- Never grant mandatory gameplay rewards from `ItemChangedEvent` listeners; use the event only for UI feedback, audio or analytics.
- Read balances via `InventoryModel.Get` or `Observe`; do not mutate `InventorySaveDto` directly.

## Tests

EditMode coverage lives in `Assets/Template/Tests/Editor/TemplateEditModeTests.cs` (atomic bundle spend, duplicate-ID aggregation, multi-resource dynamic regeneration and progress-reset preservation) and `Samples/Assets/Game/Tests/Editor/DomainCommitTests.cs`.
