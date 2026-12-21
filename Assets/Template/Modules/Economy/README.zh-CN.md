# 经济套件（HCGF.Template.Economy）

[English](README.md)

基于字符串 ID 的持久化背包、原子组合扣费以及支持离线结算的资源恢复。游戏层可自由定义道具 ID、价格、掉落和界面，无需修改框架代码。

| | |
|---|---|
| Assembly | `HCGF.Template.Economy`（命名空间 `HCGF.Template.Economy`） |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md)、[HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)、UniTask、VContainer、R3.Unity |
| Installed by | `EconomyInstaller` / **HCGF → Create Game** 中的模块 ID `economy` |

## 适用场景

当游戏需要持久化货币、体力、消耗品、碎片或钥匙，并需要响应式 HUD 绑定或定时恢复时使用本套件。若游戏没有持久化钱包或背包，可不安装。

## 安装与配置

在 `GameLifetimeScope` 的 `ConfigureGame` 中注册 `EconomyInstaller`。它会注册 `EconomySettings`、`InventoryModel`（存档键 `tpl.economy.inventory`，schema 版本 `2`）、`IEconomyService`（`EconomyService`）和 `ResourceRegenTicker`（`ITickable`，每非缩放秒执行一次）。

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
    // 可选：返回 > 0 以动态覆盖 defaultMax（例如 VIP 上限加成）。
    maxCapacityProvider = itemId => 0L,
}).Install(builder);
```

## 用法

| 类型 | 用途 |
|---|---|
| `ItemIds` | 常用字符串常量（`Coin`、`Gem`、`Energy`、`Ticket`）；游戏可自由使用任意非空字符串 ID。 |
| `ItemStack` | 可序列化的 `(itemId, amount)` 结构，用于发放和扣费。 |
| `RegenRule` | 单道具恢复规则，包含 `defaultMax` 和 `regenSeconds`。 |
| `InventoryModel` | `SaveableModel<InventorySaveDto>`，提供 `Get`、`Observe`、`CanAfford`、`CanAffordBundle`、`GetMaxCapacity`、`ObserveSecondsToNextRegen` 和 `TickAllRegens`。 |
| `IEconomyService` | 提供 `GrantAsync`、`SpendAsync`、`PrepareGrant`、`PrepareSpend` 及本地便捷方法 `Grant`、`GrantBundle`、`TrySpend`、`TrySpendBundle`。 |
| `ItemChangedEvent` | 提交后通过 `IEventBus` 发布，包含 `ItemId`、`Delta`、`Balance` 和 `Source`。 |

将关联变更放入同一个 `SaveBatch`，确保背包、任务进度和领取状态原子提交：

```csharp
var batch = _save.BeginBatch();
if (!_economy.PrepareSpend(batch, new[] { new ItemStack(ItemIds.Coin, 50) }, "upgrade"))
    return new OperationResult(OperationStatus.Rejected, "insufficient_balance");

// 在同一批次中准备其他领域变更，然后统一提交一次。
var result = _save.Commit(batch).ToOperationResult();
```

在 Presenter 的 `OnOpenAsync` 中使用 `OpenBindings` 订阅余额和恢复倒计时：

```csharp
_inventory.Observe(ItemIds.Energy).Subscribe(v => View.SetEnergy(v)).AddTo(OpenBindings);
_inventory.ObserveSecondsToNextRegen(ItemIds.Energy).Subscribe(s => View.SetCountdown(s)).AddTo(OpenBindings);
```

## 规则

- 免费操作必须传入显式空 `ItemStack[]`；`null` 数组、空 ID、负数数量和 `long` 溢出会抛出异常。
- 凡是与领取、升级或任务进度联动的背包变更，必须在共享的 `SaveBatch` 中调用 `PrepareGrant` / `PrepareSpend`，禁止拆分成多次提交。
- 切勿在远程权威交易中使用 `Grant`、`GrantBundle`、`TrySpend` 或 `TrySpendBundle`；它们仅供本地操作，且存储未确认 `Committed` 时会抛出 `InvalidOperationException`。
- 禁止在 `ItemChangedEvent` 监听器中发放必需的玩法奖励；该事件仅用于界面表现、音效或埋点。
- 通过 `InventoryModel.Get` 或 `Observe` 读取余额，不要直接修改 `InventorySaveDto`。

## 测试

EditMode 测试位于 `Assets/Template/Tests/Editor/TemplateEditModeTests.cs`（组合原子扣费、重复 ID 汇总、多资源动态恢复与重置保留）和 `Samples/Assets/Game/Tests/Editor/DomainCommitTests.cs`。
