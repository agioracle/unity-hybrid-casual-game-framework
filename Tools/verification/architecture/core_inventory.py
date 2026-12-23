"""Reviewed ownership of public Core symbols. Source purity is separate from kernel membership."""
import json

# Each entry applies to the listed declarations, including nested types. A new type requires review.
GROUPS = [
    ('pure', 'Result and availability values or read-only probes', 'OperationResult OperationStatus CapabilityReadiness CapabilityState IAdsReadiness IPurchaseHistoryGuard IPurchaseReadiness'),
    ('pure', 'Platform-local identity and session contracts', 'IPlayerSession IPlayerSessionController PlayerSessionSnapshot PlayerSessionState SaveScope'),
    ('pure', 'Storage SPI and commit outcomes', 'IKeyValueStorage ISaveSnapshotStore SaveCommitStatus SnapshotStoreCapabilities'),
    ('pure', 'Post-action notifications and subscription contract', 'IEventBus AppPauseEvent AppQuitEvent AudioInterruptEvent BootFailedEvent BootProgressEvent GameEntryCompletedEvent LanguageChangedEvent MemoryWarningEvent'),
    ('pure', 'Registration metadata without service creation', 'ModuleDescriptor IModuleCatalog ProductionAdapterAttribute'),
    ('pure', 'Ordering, clock contracts and timer values', 'BootOrder ITimeService ITimerService TimerHandle'),
    ('pure', 'Synchronous command contracts and local undo history', 'ICommandHandler<TCommand> ICommandHandler<TCommand,TResult> ICommandInterceptor IUndoableCommand CommandHistory'),
    ('pure', 'Integer regeneration clock and nested result', 'OfflineRegenClock RegenResult'),
    ('runtime', 'VContainer registration and composition validation', 'ContainerBuilderExtensions CoreInstaller CommandBusInstaller ModuleInstaller ModuleCatalog'),
    ('runtime', 'Asynchronous dispatch, interceptors and queue lifetime', 'IAsyncCommand IAsyncCommandHandler<TCommand> IAsyncCommandHandler<TCommand,TResult> ICommandBus CommandBus LoggingCommandInterceptor AsyncCommandQueue'),
    ('runtime', 'PlayerLoop state transitions and ticking', 'IExitableState IGameStateMachine IPayloadState<TPayload> IState ITickableState GameStateMachine GameStateRegistry'),
    ('runtime', 'Boot, shutdown and application callbacks', 'ApplicationLifecycle IBootStep IGameEntry ShutdownStep IShutdownCoordinator ShutdownCoordinator'),
    ('runtime', 'Clock synchronization and scheduled work', 'SystemTimeService TimerService MainThreadGuard'),
    ('runtime', 'Dispatch, engine logging and device storage', 'EventBus Log PlayerPrefsStorage'),
    ('runtime', 'Rental identity and reusable resource lifetime', 'IPoolable Pool<T> Rental ListPool<T>'),
    ('runtime', 'Async commerce contract retained for existing consumers', 'IPurchaseService'),
]


def classify(path, api):
    rows = json.loads(path.read_text())
    declared = {line.split('|')[4].split(' where ')[0].replace('in ', '').replace('out ', '')
                for line in api if line.startswith('HCGF.Core|type|') and '|Public:' in line}
    if not declared or declared != set(rows):
        raise ValueError('Incomplete Core inventory: ' + str(sorted(declared ^ set(rows))))
    groups = {name: (category, role) for category, role, names in GROUPS for name in names.split()}
    counts = dict.fromkeys(('pure', 'extract', 'runtime'), 0)
    for symbol, data in rows.items():
        name = symbol.split('.')[-1].replace(' ', '')
        if name not in groups:
            raise ValueError('Review Core ownership for ' + symbol)
        group, role = groups.pop(name)
        if group == 'pure' and any(dep.startswith(('UnityEngine', 'VContainer', 'UniTask')) for dep in data['Dependencies']):
            raise ValueError('Review new engine dependency in ' + symbol)
        data.update(category=group, rationale=role, verification='Frozen API + consumer compilation')
        if name in ('OperationResult', 'OperationStatus', 'OfflineRegenClock', 'RegenResult'):
            data['verification'] += ' + KernelProbe'
        counts[group] += 1
    if groups:
        raise ValueError('Missing Core types: ' + str(sorted(groups)))
    path.write_text(json.dumps(rows, indent=2) + '\n')
    return counts
