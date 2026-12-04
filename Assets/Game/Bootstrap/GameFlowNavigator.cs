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
    public sealed class GameFlowNavigator : IGameFlowNavigator
    {
        private readonly IGameStateMachine _fsm;
        private readonly IUIService _ui;
        private readonly IPopupQueue _popupQueue;
        private readonly DailyCheckInModel _checkIn;
        private readonly QuestTrackerModel _quests;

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
            _fsm.ChangeStateAsync<HomeState>(cancellationToken);

        public UniTask StartGameplayAsync(CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<GameplayState>(cancellationToken);

        public UniTask ShowResultAsync(LevelOutcomeArgs args, CancellationToken cancellationToken = default) =>
            _fsm.ChangeStateAsync<ResultState, LevelOutcomeArgs>(args, cancellationToken);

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
