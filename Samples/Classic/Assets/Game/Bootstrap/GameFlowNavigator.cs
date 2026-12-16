using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.Home;
using Game.Features.LiveOps;
using Game.Features.Result;
using Game.Features.Settings;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Core.FSM;
using HCGF.Template.LiveOps;
using HCGF.UI;

namespace Game.Bootstrap
{
    /// <summary>
    /// Composition-root implementation of <see cref="IGameFlowNavigator"/> bridging macro states, cross-feature popups,
    /// and <see cref="IPopupQueue"/> scheduling across peer feature slices without introducing peer dependencies.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class GameFlowNavigator : IGameFlowNavigator, IGameplayPreflight
    {
        private readonly IGameStateMachine _fsm;
        private readonly IUIService _ui;
        private readonly IPopupQueue _popupQueue;
        private readonly DailyCheckInModel _checkIn;
        private readonly QuestTrackerModel _quests;
        private int _navigationGeneration;

        [UnityEngine.Scripting.Preserve]
        public GameFlowNavigator(
            IGameStateMachine fsm,
            IUIService ui,
            IPopupQueue popupQueue,
            DailyCheckInModel checkIn,
            QuestTrackerModel quests)
        {
            _fsm = fsm;
            _ui = ui;
            _popupQueue = popupQueue;
            _checkIn = checkIn;
            _quests = quests;
        }

        public UniTask GoHomeAsync(CancellationToken cancellationToken = default) =>
            NavigateAsync(ct => _fsm.ChangeStateAsync<HomeState>(ct), false, cancellationToken);

        public UniTask PrepareGameplayAsync(CancellationToken ct) => _ui.PreloadAsync<GameplayHudPresenter>(ct);

        public UniTask StartGameplayAsync(CancellationToken cancellationToken = default) =>
            NavigateAsync(ct => _fsm.ChangeStateAsync<GameplayState>(ct), true, cancellationToken);

        public UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default) =>
            NavigateAsync(ct => _fsm.ChangeStateAsync<ResultState, LevelOutcomeArgs>(args, ct), true, cancellationToken);

        private async UniTask NavigateAsync(Func<CancellationToken, UniTask> navigate, bool recoverHome, CancellationToken ct)
        {
            var generation = ++_navigationGeneration;
            try { await navigate(ct); }
            catch (Exception original)
            {
                // The failed request has completed. A newer navigation owns its own recovery.
                if (recoverHome && generation == _navigationGeneration && !_fsm.IsFaulted && _fsm.Current == null)
                {
                    try { await _fsm.ChangeStateAsync<HomeState>(CancellationToken.None); }
                    catch (Exception recovery) { throw new AggregateException(original, recovery); }
                }
                throw;
            }
        }

        public UniTask OpenShopAsync(CancellationToken cancellationToken = default) =>
            _ui.OpenAsync<ShopPopupPresenter>(cancellationToken).AsUniTask();

        public UniTask OpenSettingsAsync(CancellationToken cancellationToken = default) =>
            _ui.OpenAsync<SettingsPopupPresenter>(cancellationToken).AsUniTask();

        public UniTask OpenCheckInAsync(CancellationToken cancellationToken = default) =>
            _ui.OpenAsync<CheckInPopupPresenter>(cancellationToken).AsUniTask();

        public UniTask OpenQuestsAsync(CancellationToken cancellationToken = default) =>
            _ui.OpenAsync<QuestPopupPresenter>(cancellationToken).AsUniTask();

        public UniTask OpenGameplayPauseAsync(CancellationToken cancellationToken = default) =>
            _ui.OpenAsync<GameplayPausePopupPresenter>(cancellationToken).AsUniTask();

        public void EnqueueLobbyPopups()
        {
            _popupQueue.Enqueue(
                async ct =>
                {
                    await _ui.OpenAsync<CheckInPopupPresenter>(ct);
                    await UniTask.WaitUntil(() => !_ui.IsOpen<CheckInPopupPresenter>(), cancellationToken: ct);
                },
                priority: 100,
                canShow: () => _checkIn.CanClaim.CurrentValue && !_ui.IsOpen<CheckInPopupPresenter>());

            _popupQueue.Enqueue(
                async ct =>
                {
                    await _ui.OpenAsync<QuestPopupPresenter>(ct);
                    await UniTask.WaitUntil(() => !_ui.IsOpen<QuestPopupPresenter>(), cancellationToken: ct);
                },
                priority: 50,
                canShow: () => _quests.ClaimableCount.CurrentValue > 0 && !_ui.IsOpen<QuestPopupPresenter>());
        }
    }
}
