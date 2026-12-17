# 生成器 2.3 模块拆分方案

[English](MODULES_23.md)

框架 `v0.1.3` 使用生成器 `2.3`。创建工程、增装模块和广告版升级使用同一版本的生成器。内置能力、自动依赖与模拟命令见[模块选择](INTRODUCTION.zh-CN.md)。

## P1 · 稳定项目结构和存档

每个新工程都保留 Game.Core，供 Bootstrap、Features 和测试共享契约。None 不生成配置清单或表。仅账户模式保留登录、游客迁移和历史购买保护，选择 Cloud save 后才生成同步传输和协调器。

纯广告只依赖奖励历史与去广告判定。共享状态仍在 Entitlements 子目录内，保留原存档键、版本、历史交易保护与同步策略。单选广告不会注册永久权益写入接口、商店或账户。

## P2 · 按功能装配

- IAP 与 Cloud save 需要同平台 Account。单选 IAP 使用独立测试点数模型，发货与订单由同一个 SaveBatch 提交。去广告商品需要永久权益。模拟提供方不能用于生产销售。
- Toast 和 Flying rewards 可分别安装。表和翻译可独立启用，沿用同一套 [JSON 或 Excel 来源](CONFIG_PIPELINE.zh-CN.md)。增装不重新导表。
- 已有工程使用 [Manage Modules](INTRODUCTION.zh-CN.md) 预览和增装。不得改写 generatorVersion。增装仅支持当前版本。关闭目标副本后同步。

## P3 · 物理拆分和兼容

签到和任务按目录裁剪，保留共用程序集、GUID 与换日规则。远程值存储独立编译，原服务名和程序集保持不变。完整预设仍包含组合安装器。仅本地的嵌入工程可去掉远程程序集和组合安装器，仅远程的嵌入工程可去掉本地表与资源依赖。普通向导仍保留框架包源码。

## 验收

在未初始化的框架中运行 [QA 命令](TROUBLESHOOTING_AND_QA.zh-CN.md)。重点检查 store 的拒绝、两次消费与重启恢复，modules 的增装与重载，以及 macOS 广告版升级。用下列命令单独验证裁剪。

```sh
python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case iap --case hybrid --case liveops
```
