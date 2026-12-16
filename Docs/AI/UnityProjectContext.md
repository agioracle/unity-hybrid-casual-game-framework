# HCGF 项目上下文

<!-- unity-onboarding:generated:start -->

2026-12-16，仓库根目录 `.`，版本 `db5c134`。以下为仓库静态检查，供[模块迁移方案](../UTILITY_AI_REWIND_PLAN.zh-CN.md)使用。

- `ProjectSettings/` 下的 ProjectVersion、GraphicsSettings、QualitySettings、ProjectSettings 和 EditorBuildSettings 显示 Unity 2022.3.62f3、内置渲染管线、旧版输入管理器，唯一入口为 `Assets/Game/Scenes/Boot.unity`。
- `Packages/manifest.json` 和锁文件包含 UniTask 2.5.10、VContainer 1.17.0、YooAsset 2.3.18、Git 固定版本的 R3.Unity、Unity Test Framework 1.1.33 和 3D/2D 物理。项目使用 IHttpService，未验证多人同步。
- `Assets/Game/Bootstrap` 负责组合和启动。Game.Gameplay 引用 Game.Core、HCGF.Core、UI、Assets 等，GameplayState 管理对局，HUD 使用 MVP 和 R3。可选业务套件在 `Assets/Template/Modules`。嵌入包 `Packages/com.hcgf.framework` 不反向依赖游戏或套件。
- 目标为移动端 IL2CPP 和微信、抖音单线程 WebGL。遵循根目录 AGENTS.md 的构造函数保留、资源加载与隔离工程要求。包内 Tests/Editor 与 Assets/Game/Tests 提供测试入口。Tools 下提供依赖、契约和小游戏检查脚本。
- 本会话未发现可用的 Unity MCP 工具，未连接编辑器。未验证场景运行、构建、真机性能或渠道状态。

<!-- unity-onboarding:generated:end -->
