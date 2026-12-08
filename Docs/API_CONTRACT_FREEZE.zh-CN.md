# API 契约 1.0 冻结记录

日期：2026-12-08（Asia/Shanghai）。公开 API/SPI 契约 **1.0.0 已冻结**；包版本仍为 0.2.0。本记录建立后续兼容性承诺，不批准生产发布，也不发布包或合并分支。

- 已验证实现：`1c5f80b10ae0e6c65cd1c0af980e16ca01390414`，分支 `codex/reliability-ci`。
- [源码 CI](https://github.com/agioracle/unity-hybrid-casual-game-framework/actions/runs/47977644988) 通过；[Unity CI](https://github.com/agioracle/unity-hybrid-casual-game-framework/actions/runs/47977645047) 第 2 次运行通过，包含双端各 213 项 EditMode、4 项 PlayMode、27 项 HTTP 协议检查，资源/DI、双端契约、五种模块组合与 High Stripping 导出。
- API 清单共 1907 条。按清单顺序以 LF 拼接且末尾保留 LF，UTF-8 编码的 SHA-256：`3212d2ab2a8a6b08c396c59f34ad675710cc4a0b085014b29d7df38ee47e9622`。此次冻结不改变任何 API 条目，只新增冻结元数据和文档。
- 首轮 CI 因可丢弃检出根目录缺少 PackageCache 失败；补齐固定版本缓存后完整重跑。失败证据保留，未将失败或跳过项记为通过。一次性 runner 完成后自动注销，没有安装常驻服务。

## 兼容承诺与支持窗口

契约 1.x 内保留清单中的公开/受保护签名、命名参数、默认值、枚举编号与扩展义务，保留固定消费方、适配器、模型和序列化夹具。支持窗口覆盖整个 1.x 契约系列，后续 1.x 实现都必须继续验证 1.0 固定夹具；不承诺预冻结开发快照兼容或独立二进制插件 ABI。支持的 Unity/依赖与平台证据见[支持矩阵](RELEASE_SUPPORT_MATRIX.zh-CN.md)。

新增能力优先采用独立可选接口或显式 Installer，不向现有第三方 SPI 增加必实现成员。保持已有成功/失败/取消、已受理操作恢复、通知顺序、SaveKey 与持久数据语义。字段或 schema 改动必须有旧数据迁移测试；普通云档不能覆盖商业权益。

正常检查不改写基线；`--write-candidate` 会拒绝冻结基线。不得通过重写基线或固定夹具来放行回归。确需破坏性变更时，另立主版本，给出迁移/回退边界和旧数据恢复演练，保留旧基线及适配器回归。API 文本检查不能代替行为测试。

## 验收边界

本轮按用户要求使用本地模拟认证、云端和支付服务，34 项后端测试（其中 10 项独立进程 HTTP 场景）涵盖真实断连、进程重启、归属、退款与幂等恢复。该结果支撑框架契约冻结，不认证具体生产服务或商店。

生产认证/验单、真实渠道沙箱、历史订单接纳、跨设备、最低设备性能及原生发布仍需对应环境验收。未完成部分继续保留在[实施状态](RELIABILITY_IMPLEMENTATION_STATUS.zh-CN.md)和[场景矩阵](RELIABILITY_ACCEPTANCE_MATRIX.zh-CN.md)。当前没有正式发布、真机全面验收或主干合并。
