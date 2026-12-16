# HCGF.Session

[简体中文](README.zh-CN.md)

A `SaveScope` identifies the game, platform and owner. Each platform has its own namespace. Different platforms do not share accounts automatically. The session generation identifies a running session only. Never use it as a storage key.

## Configure identity

1. Provide storage before installing `SessionInstaller(new SessionSettings(gameId, platformId))` in a minimal scope. The full preset configures the session automatically after platform setup.
2. If the platform factory already registers `SessionSettings`, call `SessionInstaller.InstallWithRegisteredSettings(builder)`. Both installation paths use the same shutdown order.
3. Set `FrameworkSettings.gameId` before launch. The starter uses `hcgf.sample`. A mini-game can have an empty `Application.identifier`. Keep the game ID stable unless you migrate the data.

The session creates a missing guest identity once. It must save the identity before `Ready`. Empty or corrupt identities and failed writes cause `RecoveryRequired`. A platform snapshot store confirms persistence when available. Otherwise the session uses local or editor storage.

## Reject stale callbacks

Capture the complete `IPlayerSession.Current` snapshot before asynchronous work. Call `IsCurrent` before applying the result. A transition immediately invalidates old callbacks. An obsolete ticket cannot complete a transition.

Only coordinators use `BeginTransition` and `CompleteTransition`. Presenters use the [account services](../Cloud/README.md) for login and migration. Install an authenticator for backend login. Session alone cannot migrate an account or prove production identity.

During orderly shutdown, Session blocks new transitions while consumers finish work for the current owner. It enters `Stopped` after Save finishes. Calling `PlayerSession.Stop()` directly invalidates the generation immediately.
