using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.Progression;
using HCGF.Assets;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Lifecycle;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using HCGF.Template.UI;

namespace Game.Bootstrap
{
    [UnityEngine.Scripting.Preserve]
    public sealed class GameEntry : IGameEntry, IDisposable
    {
        private readonly IGameFlowNavigator _navigator;
        private readonly IDebugCommandRegistry _debug;
        private readonly IEconomyService _economy;
        private readonly IProgressionService _progression;
        private readonly GameLiveOpsCoordinator _liveOps;
        private readonly IPreloadService _preload;
        private readonly IRemoteConfigService _remoteConfig;
        private readonly IEventBus _bus;
        private readonly ITimeService _time;
        private readonly ISaveService _save;
        private readonly IToastService _toast;
        private readonly MonetizationModel _monetization;
        private readonly DynamicEnergyCapState _energyCapState;

        private IDisposable _entitlementSub;
        private bool _remoteExperimentEnabled;

        [UnityEngine.Scripting.Preserve]
        public GameEntry(
            IGameFlowNavigator navigator,
            IDebugCommandRegistry debug,
            IEconomyService economy,
            IProgressionService progression,
            GameLiveOpsCoordinator liveOps,
            IPreloadService preload,
            IRemoteConfigService remoteConfig,
            IEventBus bus,
            ITimeService time,
            ISaveService save,
            IToastService toast,
            MonetizationModel monetization,
            DynamicEnergyCapState energyCapState)
        {
            _navigator = navigator;
            _debug = debug;
            _economy = economy;
            _progression = progression;
            _liveOps = liveOps;
            _preload = preload;
            _remoteConfig = remoteConfig;
            _bus = bus;
            _time = time;
            _save = save;
            _toast = toast;
            _monetization = monetization;
            _energyCapState = energyCapState;
        }

        public UniTask OnBootCompletedAsync(CancellationToken cancellationToken)
        {
            _liveOps.Start();

            // Sync VIP dynamic energy capacity (30 -> 50 when NoAds entitlement is owned).
            _energyCapState.HasNoAdsBonus = _monetization.HasNoAds.CurrentValue;
            _entitlementSub?.Dispose();
            _entitlementSub = _bus.Subscribe<EntitlementGrantedEvent>(_ =>
            {
                _energyCapState.HasNoAdsBonus = _monetization.HasNoAds.CurrentValue;
            });

            // Enqueue background subpackage/tag preloads (automatically paused in GameplayState, resumed in HomeState).
            _preload.EnqueueTags("subpkg_shop", "subpkg_stage_2");

            // Register GM debug commands showcasing framework & template runtime controls.
            _debug.Register("Economy", "+500 Coins", () => _economy.Grant(ItemIds.Coin, 500, "gm"));
            _debug.Register("Economy", "+20 Gems", () => _economy.Grant(ItemIds.Gem, 20, "gm"));
            _debug.Register("Economy", "+10 Energy", () => _economy.Grant(ItemIds.Energy, 10, "gm"));
            _debug.Register("Economy", "-5 Energy (Regen)", () => _economy.TrySpend(ItemIds.Energy, 5, "gm_regen_test"));
            _debug.Register("Gameplay", "Win Current Level", () => _progression.CompleteLevel(true, 100));
            _debug.Register("LiveOps", "Queue Lobby Popups", () => _navigator.EnqueueLobbyPopups());
            _debug.Register("LiveOps", "Toggle A/B RemoteCfg", ToggleRemoteConfigExperiment);
            _debug.Register("System", "Sim Memory Warning", () =>
            {
                _bus.Publish(new MemoryWarningEvent(1));
                _toast.Show("MemoryWarningEvent(1) dispatched");
            });
            _debug.Register("System", "Sync Server Time", () =>
            {
                _time.SyncServerTime(_time.UtcNowSeconds);
                _toast.Show("Server time synced");
            });
            _debug.Register("System", "Reset Save", () =>
            {
                _save.DeleteAll();
                _toast.Show("Save reset (restart to apply defaults)");
            });

            return _navigator.GoHomeAsync(cancellationToken);
        }

        private void ToggleRemoteConfigExperiment()
        {
            _remoteExperimentEnabled = !_remoteExperimentEnabled;
            _remoteConfig.ApplyOverrides(new Dictionary<string, string>
            {
                [GameRemoteKeys.LevelEnergyCost] = _remoteExperimentEnabled ? "2" : "5",
                [GameRemoteKeys.ResultAdMultiplier] = _remoteExperimentEnabled ? "5" : "3",
            });
            _toast.Show(_remoteExperimentEnabled
                ? "RemoteConfig B: Energy=2, Ad=x5"
                : "RemoteConfig A: Energy=5, Ad=x3");
        }

        public void Dispose()
        {
            _entitlementSub?.Dispose();
            _entitlementSub = null;
        }
    }
}
