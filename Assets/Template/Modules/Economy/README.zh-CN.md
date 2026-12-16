# HCGF.Template.Economy

[English](README.md)

`EconomyInstaller` 注册 `EconomySettings`、`InventoryModel`、`IEconomyService` 和 `ResourceRegenTicker`。经济套件不依赖其他套件。库存规则由游戏定义。

## 读取余额与恢复时间

`InventoryModel` 继承 `SaveableModel<InventorySaveDto>`。货币、消耗品、钥匙和碎片都用字符串 ID。除 `ItemIds.Coin`、`Gem`、`Energy`、`Ticket` 外，游戏可以添加自己的 ID，无需修改框架枚举。

- `Observe(string itemId)` 返回 `ReadOnlyReactiveProperty<long>`，表示当前余额。
- `ObserveSecondsToNextRegen(string itemId)` 返回 `ReadOnlyReactiveProperty<int>`，表示距下次恢复的秒数。
- 为每条 `RegenRule` 设置 `defaultMax` 和 `regenSeconds`。通行证等动态上限使用 `EconomySettings.maxCapacityProvider`。
- `ResourceRegenTicker` 每隔 1 秒调用一次 `InventoryModel.TickAllRegens()`，不受游戏时间缩放影响。`OfflineRegenClock` 处理离线时间和时钟回拨。

## 修改库存

1. 修改余额前校验整个资源组。拒绝空 ID、负数、值为 null 的资源组，以及合计或余额溢出。免费操作显式传入空数组。
2. 本地变更可调用 `EconomyService` 的 `Grant`、`GrantBundle`、`TrySpend` 或 `TrySpendBundle`。最后一个方法先合并重复 ID，再一次性扣除。同步调用无法确认写入时会抛出异常。远端权威结果需另行核实。
3. 检查 `GrantAsync` 和 `SpendAsync` 返回的类型化结果。本地操作可能立即完成。关联变更使用 `PrepareGrant` 或 `PrepareSpend`，将必要的任务进度写入同一批次。领域服务只提交一次。

以 DTO 中的数据为准。服务应用全部变更后再更新 R3。增减资源后，界面和统计可订阅 `ItemChangedEvent(itemId, delta, balance, source)`。库存清空不会再次发放初始物品。

资源恢复通过 `Mutate` 递增版本并标记改动。提交和实际发生的恢复都会分配 DTO。最低配置设备上的性能仍需实测。
