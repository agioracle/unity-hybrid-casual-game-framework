# HCGF.Core

[English](README.md) | 简体中文

所有框架与业务模块共享的业务无关核心底座，零 `R3` 与 `YooAsset` 依赖。

## 核心组件

| 类型 | 设计模式 | 职责说明 |
|---|---|---|
| `IEventBus` / `EventBus` | 观察者模式 | `O(1)` 静态槽位数组索引的零分配 `struct` 发布/订阅总线，支持在派发过程中安全退订。 |
| `ICommandBus` / `CommandBus` | 命令模式 (CQRS-lite) | 作用域化命令总线（`Lifetime.Scoped`），自动同时解析场景子作用域与根容器处理器，支持 `ICommandInterceptor`。 |
| `CommandHistory` | 命令模式 (GoF) | 有界撤销/重做栈，适用于消除、合成、排序类的「撤回一步」道具。 |
| `AsyncCommandQueue` | 命令队列 | 严格串行执行 `IAsyncCommand`（新手引导步骤、结算多步演出）。 |
| `IGameStateMachine` / `GameStateMachine` | 状态模式 | 队列化异步宏观游戏流状态机，由 VContainer 构造注入，支持可选 `ITickableState`。 |
| `ITimeService` / `OfflineRegenClock` | 策略 / 工具 | 服务端校时单调 UTC 时钟 + 防时钟回拨的通用离线点数恢复算法。 |
| `ITimerService` / `TimerService` | 调度器 | 结构体槽位管理的逻辑计时器，支持 `TimeScale` 与 `unscaled` 双模式。 |
| `Pool<T>` / `ListPool<T>` | 对象池模式 | 纯 C# 对象池，支持 `IPoolable` 复用生命周期回调。 |
| `IKeyValueStorage` / `PlayerPrefsStorage` | 策略模式 | 跨平台键值对存储契约（由原生 App、微信与抖音各自实现）。 |
| `Log` | 外观模式 | 基于 `[Conditional]` 的零开销日志，Release 下自动剔除调用与字符串拼接（定义 `HCGF_LOG` 可保留）。 |

## 快速示例

```csharp
builder.RegisterCommandHandlers<MyHandler>(Lifetime.Singleton);
bool ok = _commandBus.Send<MyCommand, bool>(new MyCommand(42));
var handle = _timerService.Schedule(1.5f, OnSkillReady, unscaled: false);
```
