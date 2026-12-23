# HCGF.Platform

[English](README.md)

HCGF 的平台服务接口、默认 Editor/App 实现、广告编排以及小游戏同步存储桥接。业务代码应依赖这些接口，而不是直接调用平台 SDK。

| | |
|---|---|
| Assembly | `HCGF.Platform`（命名空间 `HCGF.Platform`） |
| Depends on | `HCGF.Core`, `UniTask`, `VContainer` |
| Installed by | `PlatformInstaller`（默认始终包含；Create Game 模块 ID `platform`），可选 `AdsInstaller`（模块 ID `ads`） |

## 适用场景

所有 HCGF 游戏都使用 `HCGF.Platform` 在 Editor、Android、iOS、WebGL、微信小游戏和抖音小游戏上统一访问宿主生命周期、安全区、登录、分享、震动、埋点、广告、录屏、侧边栏复访与键值存储。

## 配置与安装

`FrameworkLifetimeScope` 会自动安装 `PlatformInstaller(PlatformSettings, installAds)`。`PlatformInstaller` 注册以下服务：

- `PlayerPrefsStorage`（`IKeyValueStorage`）与 `AppPlatformService`（`IPlatformService`）
- `DefaultHapticsService`（`IHapticsService`）与 `DebugAnalyticsService`（`IAnalyticsService`）
- `NullGameRecorderService`（`IGameRecorderService`）与 `NullSidebarService`（`ISidebarService`）
- `PlatformBootStep`（`BootOrder.Platform`）

当 `installAds` 为 `true` 时，`PlatformInstaller` 还会运行 `AdsInstaller`，注册 `AdsService`（`IAdsService`、`IAdsReadiness`）、`AdsBootStep`（`BootOrder.Platform + 1`）以及关闭排空步骤（顺序 `1030`）。

仅在尚未注册 `IAdProvider` 时添加 `MockAdProvider`。后装的平台覆盖仍生效。请从实际选中的 `IAdsService` 查询可选探针。缺少探针时显示未知，保留原服务，显式请求以返回结果为准。 直接注入的 `IAdsReadiness` 在缺少探针时返回 `Unavailable` 和原因码 `readiness_unknown`。自定义广告门面请使用 `installAds: false` 并自行管理其启动与关停。安装默认门面前已绑定 `IAdsService` 会触发重复注册错误。

在微信和抖音 WebGL 构建中，[`WeChatPlatformInstaller`](../Platform.WeChat/README.zh-CN.md) 或 [`DouyinPlatformInstaller`](../Platform.Douyin/README.zh-CN.md) 会覆盖这些绑定，并注册 `MiniGameSnapshotStore`（单条记录上限 850 KiB），直接通过 `MiniGameSyncStorage`（`Plugins/HcgfSyncStorage.jslib`）读写宿主存储以绕过 SDK 写回缓存。

### 开发模拟与生产适配器

| 类型 | 作用 | 生产环境要求 |
|---|---|---|
| `MockAdProvider` | 使用 `PlatformSettings.mockAdDelaySeconds` 和 `mockRewardedResult` 模拟激励/插屏广告。 | 替换为真实 `IAdProvider`（如 MAX、AdMob、`WeChatAdProvider`、`DouyinAdProvider`）。 |
| `MockIapService` | 在 Editor/Development 构建中模拟 `IIapService` 支付。 | 禁止上线；正式支付请使用 [`HCGF.Purchases`](../Purchases/README.zh-CN.md) 接入真实渠道，纯广告游戏请用 `NullIapService`。 |
| `AppPlatformService.LoginAsync` | 在 `IKeyValueStorage` 中生成本地匿名 GUID。 | 通过 [`HCGF.Cloud`](../Cloud/README.zh-CN.md) 将真实平台登录码交由后端换取稳定账号。 |
| `DebugAnalyticsService` | 在 Editor/Development 构建中通过 `Log.Info` 输出埋点日志。 | 替换为生产级 `IAnalyticsService` 实现。 |

`PlatformSettings.releaseAdsPolicy` 与 `releaseIapPolicy` 默认均为 `ReleaseMockPolicy.FailClosedInRelease`：模拟实现在 Editor 和 Development 构建中可用，但在 Release 构建中默认失败关闭（返回 `NotReady` 或失败）。商业化发布前应切换为 `ReleaseMockPolicy.RequireProductionAdapter`，让构建校验拦截未替换的模拟实现。

## 使用方法

| 类型 | 用途 |
|---|---|
| `IPlatformService` | `Kind`、`IsMiniGame`、`GetSafeArea()`、`InitializeAsync`、`LoginAsync`、`ShareAsync`、`TriggerGC()`、帧率与屏幕常亮控制。 |
| `IAdsService` / `AdsService` | 发布 `AudioInterruptEvent`、上报埋点并提供 `IAdsReadiness`。仅 `TryShowInterstitialAsync` 检查 `interstitialCooldownSeconds`。直接展示仍检查忙状态与就绪。两个入口都不读取套件的免广告权益和远程开关。 |
| `IAdProvider` | 位于 `AdsService` 背后的平台广告 SDK 适配器。 |
| `IIapService` | 底层商店支付/恢复回调接口。需要可验证发奖时请使用 [`HCGF.Purchases`](../Purchases/README.zh-CN.md) 的 `HCGF.Core.IPurchaseService`。 |
| `IHapticsService` | 震动反馈（`Light`、`Medium`、`Heavy`、`Success`、`Warning`、`Failure`）及持久化开关 `Enabled`。 |
| `IAnalyticsService` | 事件与用户属性埋点接口。 |
| `IGameRecorderService` | 玩法录屏与分享（抖音平台生效，其他平台为空实现）。 |
| `ISidebarService` | 小游戏侧边栏复访检测与跳转（抖音平台生效，其他平台为空实现）。 |
| `MiniGameSyncStorage` / `MiniGameSnapshotStore` | 基于 `HcgfSyncStorage.jslib` 的 `wx`/`tt` 直接同步存储桥接及小游戏 WebGL 快照存储实现。 |
| `PlatformSettings` | 帧率、常亮、发布期模拟策略、插屏冷却、默认广告位 ID 与按场景覆盖表（`rewardedPlacements`、`interstitialPlacements`）。 |

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Platform;

public sealed class RewardedAdHelper
{
    private readonly IAdsService _ads;

    public RewardedAdHelper(IAdsService ads) => _ads = ads;
    public CapabilityReadiness? Inspect(string placement)
        => (_ads as IAdsReadiness)?.GetRewardedReadiness(placement);

    public async UniTask<bool> TryWatchAsync(string placement, CancellationToken ct)
    {
        if (Inspect(placement)?.IsReady == false)
            return false;

        var result = await _ads.ShowRewardedAsync(placement, ct);
        return result == AdResult.Rewarded;
    }
}
```

## 规则

- 切勿在玩法代码中直接调用 `WeChatWASM`、`TTSDK` 或原生广告/支付 SDK；始终通过 `HCGF.Platform` 接口访问。
- 在 `PlatformSettings.rewardedPlacements` / `interstitialPlacements` 中配置场景级广告位 ID，并将必填广告位列入 `requiredRewardedPlacements` / `requiredInterstitialPlacements`。
- 激励或插屏广告派发后，取消 UI 的 `CancellationToken` 仅终止等待。`AdsService` 保持展示位和音频中断状态，直到宿主回调结束。适配器必须为每次展示返回终态。
- 展示请求在探测提供者就绪状态前占用展示位。音频中断通知期间取消请求或停机时，恢复音频且不调用提供者展示。首次展示不受初始冷却限制。
- 对当前 `IAdsService` 做可选能力检查。`IInterstitialReadiness.GetInterstitialReadiness` 只检查直接展示就绪，不检查平台冷却，也不打断音频。`IGuardedAdDisplay.ShowGuardedAsync` 用于套件持有的请求，就绪探测和音频通知后同步复查本次请求。返回 false 时恢复音频，返回 `NotReady`，不展示、不启动冷却。复查期间展示位已占用，不要递归探测。
- 切勿仅凭 `IIapService` 回调直接发放付费道具；单纯回调无法证明归属或在崩溃后恢复，请使用 [`HCGF.Purchases`](../Purchases/README.zh-CN.md)。
- 在 Editor/Development 构建中可通过修改 `PlatformSettings.mockRewardedResult` 测试 `AdResult.Dismissed` 与 `AdResult.NotReady` 分支。

## 测试

- [AdsReliabilityTests.cs](../../Tests/Editor/AdsReliabilityTests.cs) — 验证观察者取消后的激励槽位隔离、初始化失败与停机时的就绪状态、`mockRewardedResult` 模拟结果，以及音频/埋点监听器抛异常时的容错能力。
