# CI 验证与 API 冻结

[English](CI_VERIFICATION.md)

源码检查在 push 和 pull request 时使用 GitHub 托管 Ubuntu。Unity 候选检查在准备好请求的准确 SHA 后手动触发时使用已准备的 macOS runner；不会自动在该 runner 上执行 PR 代码。两个工作流均只申请仓库读取权限。排队不等于运行通过。

## Unity runner 准备

使用匹配工作流 SHA 的可丢弃检出、Unity 2022.3.62f3 及其已有有效授权、Python，以及独立安装的微信/抖音 SDK 工程。启动 runner 前将 `HCGF_VERIFICATION_ROOT` 指向可丢弃检出，不得指向开发者正在使用的 Unity 项目。审阅并应用 `verify_minigames.py plan-sync` 后，确认第二次计划为零差异。工作流在启动 Unity 前验证受跟踪/未跟踪内容干净及 SHA 一致。

首次执行优先采用仓库范围的 **ephemeral 一次性 runner**，标签 `self-hosted,macOS,hcgf-unity-2022`。只接收一个任务后注销，不安装常驻系统服务。注册凭据留在被 Git 忽略的隔离 runner 目录，不得写入 Git、报告或聊天。注册 runner 会授权 GitHub 任务以当前系统用户身份执行；可丢弃检出是工作区隔离，不是安全沙箱。

任务执行全量 EditMode/PlayMode、资产/DI 验证、双平台契约检查、真实 HTTP 模拟、物理裁剪模块组合及导出。失败时也上传报告/XML；不上传数据库和 bearer token 存储。测试自行启动/关闭本地参考服务，HTTP 场景包含真实进程重启与提交后连接中断。

除了各隔离项目缓存，还必须准备可丢弃检出根目录的 `Library/PackageCache`。模块物理裁剪 runner 从该目录复制固定版本的 UniTask、VContainer、test-framework、NUnit、R3.Unity 与 YooAsset。可从已核验的隔离缓存进行 APFS 复制，无需启动开发者当前项目。首次 CI 暴露了这个缺失的准备条件。

初次启动分支曾临时启用可信 push 触发，以运行尚未进入默认分支的工作流。首次验证完成后，Unity 恢复手动触发，因为本机不安装常驻 runner。GitHub 手动 dispatch 要求工作流已进入默认分支；合并前可重跑已有记录。源码 CI 继续自动运行。

## 冻结决策

公开契约 1.0.0 已冻结，API 内容未变化。正常检查不改写基线，`--write-candidate` 拒绝覆盖冻结基线。提交、CI 结果、兼容窗口和生产验收边界见[冻结记录](API_CONTRACT_FREEZE.zh-CN.md)。

已验证源码任务名称为 `check`，Unity 任务为 `candidate`。源码 CI 自动执行，但运行通过不代表已启用分支保护；仓库合并策略与本次验证配置分别管理。没有可用 runner 和准备流程时，不要把手动准备的 Unity 任务无条件设为每个 PR 的必需检查。
