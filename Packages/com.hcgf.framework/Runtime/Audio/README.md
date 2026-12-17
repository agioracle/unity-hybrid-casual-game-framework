# HCGF.Audio

[简体中文](README.zh-CN.md)

Use `IAudioService` to control background music and sound effects. `AudioService` manages playback, interruptions and cached clips.

## Playback and memory

- Initialization reads preferences and subscribes to interruptions. The first playback with a loaded clip creates the sources. Preloading effects alone leaves the pool unallocated.
- One `AudioSource` loops the music. Fades use unscaled time. A track change releases the previous `AssetLease<AudioClip>` to reduce WebAssembly memory use.
- The pool reuses eight sources for sound effects. It selects an idle source first to avoid pitch changes on active clips. When all sources are busy, it reuses them in rotation. The minimum interval for the same clip is 50 ms.
- `AppPauseEvent` updates `_isAppPaused`. `AudioInterruptEvent` updates `_isAdInterrupted`. An ad that ends while the app is in the background cannot restore playback.
- The full `FrameworkLifetimeScope` preset connects the cache to `IMemoryPressureService`. A memory warning releases unused sound effects.

## Example with game-defined addresses

```csharp
await _audio.PlayMusicAsync("Audio/BGM_Lobby", fadeSeconds: 0.5f, ct);
_audio.PlaySfx("Audio/SFX_Coin", volume: 0.8f, pitch: 1.05f);
```
