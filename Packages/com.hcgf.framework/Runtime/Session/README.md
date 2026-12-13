# Player session

Install `SessionInstaller(new SessionSettings(gameId, platformId))` in a minimal root after providing storage. The full preset installs it automatically after platform initialization. Game code reads `IPlayerSession.Current` and captures the entire snapshot to fence async callbacks with `IsCurrent`. Persistent `SaveScope` identifies game/platform/owner; transient generation is never a storage namespace.

A missing anonymous identity is created once and must persist before Ready. Empty/corrupt identities and persistence failures enter RecoveryRequired. A transition invalidates earlier callbacks immediately; stale tickets cannot complete it. `BeginTransition` / `CompleteTransition` are coordinator SPI, not presenter login APIs. Durable account switching and migration receipts are implemented by the optional [account/cloud coordinators](../Cloud/README.md); install a selected authenticator for backend login. Session alone does not perform account migration or certify production identity.

The platform snapshot store, when registered, supplies confirmed identity persistence. Otherwise local/editor storage is used. Different platforms have independent namespaces and do not share an account implicitly.

Full presets use explicit FrameworkSettings.gameId (starter: hcgf.sample), because Application.identifier can be empty in mini-game WASM. Choose the game namespace before launch and keep it stable. Renaming it requires a deliberate migration.

During coordinated shutdown, Session blocks new transitions while existing consumers finish for the current owner. The session enters Stopped after Save drains. Calling `PlayerSession.Stop()` directly still invalidates the generation immediately.

Use `SessionInstaller.InstallWithRegisteredSettings(builder)` when a platform factory already registers SessionSettings. This keeps the same ordered shutdown as the regular installer.
