# HCGF.Save

[English](README.md)

Save 为 `SaveableModel<TData>` 提供防崩溃、按作用域隔离的快照持久化能力，内置 HMAC 签名的 A/B 双槽日志（`SnapshotJournal`）、多模型原子批次（`SaveBatch`）、确定性故障恢复与重置纪元（reset epoch）。

| | |
|---|---|
| 程序集 | `HCGF.Save`（命名空间 `HCGF.Save`） |
| 依赖 | `HCGF.Core`、`UniTask`、`VContainer`；组合时依赖 `IPlayerSession`、`ISaveSnapshotStore`、`IKeyValueStorage`、`IEventBus` |
| 安装方式 | `SaveInstaller(SaveSettings)`（模块 ID `hcgf.save`；由 `FrameworkLifetimeScope` 自动安装） |

## 适用场景

所有需要持久化的玩家模型（关卡进度、背包、设置、商业化状态、恢复记录）均应使用 `HCGF.Save`。它用带落盘确认的 A/B 快照替代直接写 `PlayerPrefs`，同时适配原生 App 与小游戏同步存储桥接。

## 接入配置

`SaveInstaller` 会注册 `SaveSettings`、`JsonUtilitySerializer`（`ISerializer`）、`FileSnapshotStore`（非 WebGL 或 Editor 且未预先注册 `ISaveSnapshotStore` 时，默认写入 `Application.persistentDataPath/hcgf-snapshots`，单条记录上限默认 `850 * 1024` 字节）、`SaveService`（`ISaveService`）、`NullCloudSaveSync`、`SaveBootStep`（`Order = BootOrder.Save`）与 `ShutdownStep("hcgf.save", 650, ...)`。

1. WebGL 与小游戏目标必须注册平台 `ISaveSnapshotStore`，且其 `Capabilities` 满足 `IndependentRecords == true` 与 `ConfirmsPersistence == true`。
2. 上线前在 `FrameworkSettings` 中设置项目专属的 `SaveSettings.integritySalt`（切勿使用默认值 `"hcgf-change-me-per-game"`），并按需配置 `autoSaveInterval`（默认 `10f` 秒；设为 `0` 关闭定时自动保存）。
3. 在 `ConfigureGame` 中注册每个持久化模型：

```csharp
builder.RegisterSaveable<PlayerProgressModel>();
```

## 核心用法

| 类型 | 用途 |
|---|---|
| `SaveableModel<TData>` | 持久化模型基类。重写 `SaveKey`，按需配置 `ModuleId`（默认 `"game"`）、`SchemaVersion`（`1`）、`ResetPolicy`（`Preserve`）、`SyncEligible`（`true`）以及 `Validate`、`Migrate`、`OnLoaded`、`OnBeforeSave`。 |
| `ISaveService` / `SaveService` | 加载、保存与协调快照（`LoadAll`、`SaveDirty`、`SaveAll`、`BeginBatch`、`Commit`、`RecoverPending`、`ResetProgress`、`CommittedSnapshot`）。 |
| `ISaveCapacity` | 可选。报告已扣除预留的剩余字节估计。 |
| `IDeferredLocalCommit` | 可选。`DeferLocalCommit` 在派发前捕获归属，关停排空时仍可结算。 |
| `IAccountSaveService` | 登录或迁移需要。继承 `ISaveService`，负责目标预检、迁移记录与恢复、目标暂存以及会话重绑。 |
| `SaveBatch` | 同步离体草稿，用于多模型原子提交（`Edit<T>`、`NotifyAfterCommit`）。 |
| `SaveCommitResult` | 提交结果：`Status`（`Committed`、`NotCommitted`、`Indeterminate`）、`CommitId`、`CapacityExceeded` 及 `ToOperationResult()`。 |
| `SnapshotJournal` | HMAC 签名的 A/B 双槽日志（`hcgf.snapshot.<storageId>.0` / `.1`），内置 `reservationBytes` 容量预算校验。 |
| `LocalSaveRecoveredEvent` | 不确定本地写入确认后发布的事件，可通过 `LocalSaveRecoveredEvent.WaitAsync(bus, commitId, ct)` 等待。 |
| `FileSnapshotStore` / `IntegritySerializer` | 默认单记录独立文件存储与 HMAC-SHA256 序列化装饰器。 |

### 单模型修改与原子批次

常规单模型修改使用 `Mutate(data => ...)`；关联修改（如扣费与发奖、任务与进度）使用 `BeginBatch()` + `batch.Edit(model)` + `Commit(batch)` 在同一快照中原子提交：

```csharp
// Single-model mutation inside a SaveableModel<PlayerData>
public void AddScore(int delta)
{
    if (!CanMutate) return;
    Mutate(d => d.score += delta);
}

// Atomic multi-model batch inside a domain service
var batch = _save.BeginBatch();
var wallet = batch.Edit(_walletModel);
var progress = batch.Edit(_progressModel);
wallet.coins += 100;
progress.clearedLevel++;
batch.NotifyAfterCommit(() => _bus.Publish(new LevelClearedEvent(progress.clearedLevel)));

var result = _save.Commit(batch);
if (result.Status == SaveCommitStatus.Indeterminate)
{
    // Do not repeat the reward; wait for automatic local recovery or call _save.RecoverPending().
    await LocalSaveRecoveredEvent.WaitAsync(_bus, result.CommitId, ct);
}
```

### 提交状态、恢复与延迟本地提交

- `Committed`：快照已确认落盘，草稿已安装到内存模型，对应修订版本的脏标记已清除，随后执行 `NotifyAfterCommit` 回调。
- `NotCommitted`：快照未写入（例如序列化字节数加上未使用的 `ProtectedSaveRecord.reservationBytes` 超过 `MaxRecordBytes` 时，`CapacityExceeded == true`），内存模型保持不变。
- `Indeterminate`：落盘结果不确定。新提交会被阻塞（`RecoveryRequired == true`），直到 `RecoverPending()` 以完全相同的字节与 `CommitId` 确认成功。对于本地批次、重置与保存，`SaveService` 会按 1、2、4、8、16、30 秒（之后每 30 秒）自动重试，即使关闭了定时自动保存也会执行，并在确认后发布 `LocalSaveRecoveredEvent`。
- `SaveService.DeferLocalCommit(Func<SaveBatch, bool> prepare)`：在异步外部调用（如激励视频广告）开始前捕获；结算时为原始归属者、日志与纪元构建新批次，即使处于有序关闭排空期也能安全结算。返回 `OperationResult`：明确拒绝可重试，`PendingRecovery` 必须重试原提交。

### 重置纪元与旧版游客存档导入

- `ResetProgress(scope, epoch)` 递增快照 `epoch`，仅重置 `SaveResetPolicy.ResetProgress` 模型；`SaveResetPolicy.Preserve`（默认）、未知模块条目、导入水印与受保护记录均保留。任何 `blocksReset == true` 的记录都会阻止重置。`DeleteAll()` 是已过时的 `ResetProgress` 别名，不会删除账号、订单或云端数据。
- `SaveSettings.importUnscopedGuestSaves`（不序列化，默认 `false`）：仅用于经核实的单次迁移，需在首次游客加载前以代码开启，用于从旧版无作用域 `IKeyValueStorage` 键（`SaveKey` 与 `SaveKey.bak`）导入。导入器会先写入带签名的 `Prepared` 水印（`hcgf.format-import.<storageId>`），提交 0 号槽后再将其永久标记为 `Committed`，确保重置进度后不会重复导入。已认证账号作用域绝不会导入无作用域键。

## 约束与避坑

- **保持 DTO 兼容 `JsonUtility`。** 默认编解码器在注册时校验结构，会拒绝字典、嵌套数组/列表、纯属性 DTO、`decimal`、`DateTime`、`UnityEngine.Object` 与 `[SerializeReference]` 字段。如需其他类型，请显式安装自定义 `ISerializer`。
- **禁止对已注册模型直接调用 `Load`、`Save` 或 `Reset`。** 绕过 `ISaveService` 会直接抛异常。
- **禁止跨 `await` 持有 `SaveBatch`。** 草稿准备必须同步且无外部副作用，且 `Commit(batch)` 只能调用一次。遇到 `Indeterminate` 绝不能重复发放奖励，只能恢复原待定候选。
- **未递增 `SchemaVersion` 前禁止修改 `SyncEligible` 或 `ResetPolicy`。** 加载阶段会拒绝未经 schema 迁移的策略漂移。`Migrate(data)` 只能就地变换传入 DTO。
- **禁止在存档损坏或无法读取时直接回退为默认数据。** 损坏或不受支持的 schema 版本必须经过显式恢复。
- **禁止使用旧版 `ICloudSaveSync` 适配器。** `SaveService` 会拒绝 `NullCloudSaveSync` 之外的 `ICloudSaveSync` 实现，因为原始键值云写入会破坏快照一致性；请改用 [HCGF.Cloud](../Cloud/README.zh-CN.md)。
- **跨设备付费资产不能仅依赖本地快照。** 本地文件无法防御卸载或设备回滚，需配合权威服务端使用，详见 [平台 SDK 与发布指南](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。

## 测试覆盖

- [SaveBatchTests.cs](../../Tests/Editor/SaveBatchTests.cs) — 原子批次、`DeferLocalCommit`、`Indeterminate` 恢复、`LocalSaveRecoveredEvent` 与 `NotifyAfterCommit`。
- [SaveServiceSnapshotTests.cs](../../Tests/Editor/SaveServiceSnapshotTests.cs) — `SaveableModel` schema 校验、`Mutate`、延迟注册、重置纪元与关闭排空。
- [SnapshotJournalTests.cs](../../Tests/Editor/SnapshotJournalTests.cs) — A/B 槽位交替、损坏处理与 `reservationBytes` 容量预算。
- [FormatImportTests.cs](../../Tests/Editor/FormatImportTests.cs) — 单向旧版游客导入、`.bak` 回退与永久水印。
