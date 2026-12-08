# CI 验证与 API 冻结

[English](CI_VERIFICATION.md)

源码检查在 push 和 pull request 时使用 GitHub 托管 Ubuntu。Unity 候选检查在可信 `main` / `codex/**` 分支 push 或手动触发时使用已准备的 macOS runner；不会自动在该 runner 上执行 PR 代码。两个工作流均只申请仓库读取权限。排队不等于运行通过。

## Unity runner 准备

使用匹配工作流 SHA 的可丢弃检出、Unity 2022.3.62f3 及其已有有效授权、Python，以及独立安装的微信/抖音 SDK 工程。启动 runner 前将 `HCGF_VERIFICATION_ROOT` 指向可丢弃检出，不得指向开发者正在使用的 Unity 项目。审阅并应用 `verify_minigames.py plan-sync` 后，确认第二次计划为零差异。工作流在启动 Unity 前验证受跟踪/未跟踪内容干净及 SHA 一致。

首次执行优先采用仓库范围的 **ephemeral 一次性 runner**，标签 `self-hosted,macOS,hcgf-unity-2022`。只接收一个任务后注销，不安装常驻系统服务。注册凭据留在被 Git 忽略的隔离 runner 目录，不得写入 Git、报告或聊天。注册 runner 会授权 GitHub 任务以当前系统用户身份执行；可丢弃检出是工作区隔离，不是安全沙箱。

任务执行全量 EditMode/PlayMode、资产/DI 验证、双平台契约检查、真实 HTTP 模拟、物理裁剪模块组合及导出。失败时也上传报告/XML；不上传数据库和 bearer token 存储。测试自行启动/关闭本地参考服务，HTTP 场景包含真实进程重启与提交后连接中断。

## 冻结决策

`api-baseline.json` 仍为候选，本轮服务模拟没有改变其 API 内容。正常检查不改写基线，`--write-candidate` 现在也会拒绝覆盖已冻结基线。

宣告公开契约冻结前，需要将选定提交绑定到源码与 Unity CI 的通过记录，保留固定消费方/适配器/序列化夹具，并记录契约版本、源码/行为兼容范围和升级政策。用户指定的本地服务测试范围提供模拟后端/支付集成证据，不认证某个真实商店或身份提供者。契约审查之后，设备性能与生产渠道验收仍是发布门槛。仅修改元数据不代表稳定版已经发布。

在 GitHub 确认真正通过的检查名称及行为后，再将必要检查设为分支保护要求。没有可用 runner 和准备流程时，不要把手动准备的 Unity 任务无条件设为每个 PR 的必需检查。
