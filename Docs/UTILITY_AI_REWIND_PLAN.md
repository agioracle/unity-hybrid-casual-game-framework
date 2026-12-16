# Utility AI and time rewind

[简体中文](UTILITY_AI_REWIND_PLAN.zh-CN.md)

The two optional runtime assemblies implement the scoring and rewind behavior studied in Unity-Modular-Game-Architecture at c9d56b3. Each works without engine references, DI, or the other assembly. Add the desired assembly names to your consumer asmdef. The default game, boot scene and save format remain unchanged.

## Decision loop

In [HCGF.UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/UtilityReasoner.cs), derive actions from UtilityActionBase&lt;T&gt;. Give each agent its own actions and reasoner. Use a small read-only perception value for T. Read the world once per decision. Supply fixed scores or a normalized curve such as `new CurveConsideration<Sense>(s => s.Distance, 0, 20, curve.Evaluate)`. Cache delegates at initialization. Use pure factors. The product clamps each factor to [0,1], rejects non-finite values and stops at zero. The first highest positive score wins.

Use `TrySelect(in sense, out action, out score)` for a query. Call `Decide(in sense)` for automatic Exit and Enter on a change, then `Tick(dt)` on every simulation step. An all-zero decision stops the old action. Call Stop at teardown. Keep one-time effects in Enter. The [Forager](../Assets/Game/Features/Gameplay/Scripts/Simulation/Forager.cs) example evaluates every 0.2 seconds and demonstrates idle, chase and local food consumption. Navigation, inventory and animation belong to the game.

## Fixed-step recording

Create `RewindTimeline<Frame>(251)` for five seconds at 50 Hz. Frame must be unmanaged. Use Reset(initial) once, then Record(frame) every fixed step, including stationary periods. Begin requires two samples. Seek uses an absolute number of steps back from the latest sample and clamps to the oldest. Cancel retains the future. Commit(out frame) at a positive offset discards the future and advances Branch. Reset also advances Branch. Rebuild on a fixed-step change. A 64-byte frame costs 16,064 bytes per track before array overhead.

## Integrating with commands

The reference snapshot's Execute did nothing, while HCGF Redo calls Execute again. Keep fixed-step frames out of [CommandHistory](../Packages/com.hcgf.framework/Runtime/Core/Commands/CommandHistory.cs). Never use UndoCount as a timestamp. The [LocalHistory](../Assets/Game/Features/Gameplay/Scripts/Simulation/LocalHistory.cs) example owns command execution and blocks mutations during preview.

- Independent state preserves undo and redo. For example, undo B after hits A and B, rewind movement, then redo B once. This requires the hit to be independent of movement, including range and target validity.
- For shared state capture every dependent field together. Starting at 100 HP, two hits leave 60. Restoring 80 clears both command stacks, including the first hit. Cancel leaves 60 and both commands intact. A successful ordinary Undo or Redo resets the timeline. The shared case is demonstrated by a test fixture. If restoration or an observer throws, rebuild the locked session.
- Seal before settlement, paid transactions or irreversible effects. Keep rewarded ads, purchases, inventory, quests, cloud data and saved boards outside snapshots. Never replay grants. A future joint combat adapter would need to coordinate the gameplay timer, skill cooldown, AI phase and random state, then refresh views without replaying Enter. The current example rewinds only the player.

## Running the optional example

Attach [RewindExample](../Assets/Game/Features/Gameplay/Scripts/Simulation/RewindExample.cs) to a 3D Rigidbody in a gameplay scene. Optionally assign a separate observer Transform. Bind hold to BeginPreview, release to FinishPreview(true), and UI cancellation to FinishPreview(false). Use PreviewChanged for feedback. Gate external controllers and effects on CanAct and provide CanOccupy for collision checks in constrained levels. Pause the simulation separately when calling SetPaused. Seal before ending a level and disable the component for pool return. The sample relinquishes physics control on cancellation, focus loss or disable. It freezes the observer during preview and refreshes perception on resume. It does not rewind a physics world or persist playback.

## Verification and trimming

Run `python3 Tools/verify_combinations.py --case core --case utility-ai --case rewind --case simulation`. For physical trimming remove the optional Simulation sample and its PlayMode test folder together, plus the omitted module's Runtime and Tests folders. Keep their .meta files paired. Validate isolated EditMode and PlayMode runs, asset checks, dependencies and contracts. Include stationary frames, branch commits, invalid landings, interrupted previews and AI re-entry in regression tests. Measure CPU and memory on target devices before setting production limits. See [QA](TROUBLESHOOTING_AND_QA.md) and [release gates](PLATFORM_SDK_AND_RELEASE.md).
