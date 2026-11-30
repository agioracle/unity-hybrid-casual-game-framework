# HCGF.Audio

[English](README.md) | 简体中文

零分配 BGM 与 SFX 播放服务，内置固定音效通道池、同音效节流及切后台/广告播放独立静音隔离。

## 核心组件

- **`IAudioService` / `AudioService`**：
  - 独立循环 BGM 通道，支持非缩放时间平滑淡入淡出，切歌时自动释放旧 BGM 的 `AssetLease<AudioClip>` 以节约 WASM 内存。
  - 固定 8 通道 SFX 池，优先选取空闲 `AudioSource`（防止变调 SFX 互相干扰），满载时再轮转复用。
  - 同音效 `50 ms` 节流，避免金币雨等高频场景爆音与 CPU 峰值。
  - 独立维护 `_isAppPaused`（`AppPauseEvent`）与 `_isAdInterrupted`（`AudioInterruptEvent`），确保广告关闭时若 App 仍在后台不会误恢复出声。
  - 已自动接入 `IMemoryPressureService`，低内存预警时释放非播放 SFX 缓存。
