# HCGF.Template.Economy

[English](README.md) | 简体中文

可插拔游戏模板套件，提供基于字符串 ID 驱动的通用持久化背包、奖励包发放与离线/在线体力恢复服务（采用直观的领域服务方法，零泛型 Command 膨胀）。

## 核心组件

- **`InventoryModel`（`SaveableModel<InventorySaveDto>`）**：按 `string` ID 存储任意货币与道具（内置 `ItemIds.Coin / Gem / Energy / Ticket`，可零改动扩展 `"hero_shard"` 等任意业务道具），通过 R3 提供 `ReadOnlyReactiveProperty<long> Observe(string itemId)`。
- **`IEconomyService` / `EconomyService`**：直观的领域方法（`Grant`、`GrantBundle`、`TrySpend`），`F12` 一键直达实现；每次变更自动发布 `ItemChangedEvent`，让任务、埋点与飞金币动效保持完全解耦。
- **离线/在线体力恢复**：基于框架 `OfflineRegenClock` + `ITimeService`（防设备时钟回拨），由 `EnergyRegenTicker` 每秒无 GC 更新。
- **`EconomyInstaller`**：一键注册 `EconomySettings`、`InventoryModel`、`EconomyService` 与 `EnergyRegenTicker`。
