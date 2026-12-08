# HCGF.Template.Economy

[English](README.md) | 简体中文

无策略耦合、零跨套件依赖的商业化经济模板套件，提供字符串 ID 驱动的通用持久化背包、原子组合扣费与多资源离线/在线恢复。

## 核心组件

- **`InventoryModel`（`SaveableModel<InventorySaveDto>`）**：
  - 按 `string` ID 存储任意货币、消耗品、碎片与门票（内置 `ItemIds.Coin / Gem / Energy / Ticket`，业务层可直接扩展任意自定义字符串 ID，无需修改框架枚举）。
  - 基于 R3 提供 `ReadOnlyReactiveProperty<long> Observe(string itemId)` 与倒计时 `ObserveSecondsToNextRegen(string itemId)`。
  - 支持配置多条独立的 `RegenRule`（体力、门票等同时恢复），并支持通过 `EconomySettings.maxCapacityProvider` 动态注入月卡/VIP 上限加成。
- **`IEconomyService` / `EconomyService`**：
  - 直观的领域服务方法：`Grant`、`GrantBundle`、`TrySpend` 与全有或全无的原子组合扣费 `TrySpendBundle`（自动合并重复项校验余额）。
  - 每次增减自动发布 `ItemChangedEvent(itemId, delta, balance, source)`，令每日任务、飞币动效与经济漏斗埋点完全解耦。
- **`ResourceRegenTicker`**：每秒基于 `OfflineRegenClock`（具备设备时间回拨保护）无 GC 驱动所有可恢复资源更新。
- **`EconomyInstaller`**：一键注册 `EconomySettings`、`InventoryModel`、`IEconomyService` 与 `ResourceRegenTicker`。

## 提交与输入规则

`GrantAsync` / `SpendAsync` 返回类型化结果，本地实现可立即完成。`PrepareGrant` / `PrepareSpend` 仅修改传入批次；由拥有业务的领域服务统一提交。DTO 为唯一权威，R3 只读投影在所有数据安装后刷新。同步便捷接口仅适用于本地经济，遇到未决持久化抛出错误，不能用于远端权威占位。

所有条目先校验：空 ID、负数、重复 ID 汇总溢出、余额溢出及 null bundle 在副作用前拒绝。免费操作使用显式空数组。零库存不会再次获得初始奖励。普通资源恢复通过受控 `Mutate` 自动标记 dirty；提交及有变化的恢复会分配 DTO，最低设备性能验收仍待执行。事件用于显示/分析，必须一致的任务进度直接加入批次。
