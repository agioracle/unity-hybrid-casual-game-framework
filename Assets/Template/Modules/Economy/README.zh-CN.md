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
