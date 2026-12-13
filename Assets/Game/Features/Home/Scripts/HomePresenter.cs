using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Audio;
using HCGF.Core;
using HCGF.Save;
using HCGF.Config;
using HCGF.Core.Events;
using HCGF.Platform;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.UI;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Home
{
    public sealed class HomePresenter : Presenter<HomeView>
    {
        private const int DefaultLevelEnergyCost = 5;

        private readonly InventoryModel _inventory;
        private readonly ILevelAdmission _admission;
        private int _quotedEnergy;
        private readonly IPlayerProgression _progression;
        private readonly DailyCheckInModel _checkIn;
        private readonly IGameLiveOpsService _liveOps;
        private readonly IHeroUpgradeService _hero;
        private readonly IRedDotService _redDots;
        private readonly IToastService _toast;
        private readonly IFlyingRewardService _flying;
        private readonly ILocalizationService _loc;
        private readonly IRemoteConfigService _remoteConfig;
        private readonly IEventBus _bus;
        private readonly IAudioService _audio;
        private readonly IGameFlowNavigator _navigator;
        private readonly IHapticsService _haptics;
        private readonly ISidebarService _sidebar;

        [UnityEngine.Scripting.Preserve]
        public HomePresenter(
            InventoryModel inventory,
            ILevelAdmission admission,
            IPlayerProgression progression,
            DailyCheckInModel checkIn,
            IGameLiveOpsService liveOps,
            IHeroUpgradeService hero,
            IRedDotService redDots,
            IToastService toast,
            IFlyingRewardService flying,
            ILocalizationService loc,
            IRemoteConfigService remoteConfig,
            IEventBus bus,
            IAudioService audio,
            IGameFlowNavigator navigator,
            IHapticsService haptics,
            ISidebarService sidebar)
        {
            _inventory = inventory;
            _admission = admission;
            _progression = progression;
            _checkIn = checkIn;
            _liveOps = liveOps;
            _hero = hero;
            _redDots = redDots;
            _toast = toast;
            _flying = flying;
            _loc = loc;
            _remoteConfig = remoteConfig;
            _bus = bus;
            _audio = audio;
            _navigator = navigator;
            _haptics = haptics;
            _sidebar = sidebar;
        }

        private int LevelEnergyCost => Mathf.Max(1, _remoteConfig.GetInt(GameRemoteKeys.LevelEnergyCost, DefaultLevelEnergyCost));

        private bool _upgradeBusy;
        private async UniTaskVoid UpgradeAsync(bool breakthrough)
        {
            if (_upgradeBusy) return;
            _upgradeBusy = true;
            var token = OpenToken;
            try
            {
                var result = breakthrough ? await _hero.BreakthroughAsync(token) : await _hero.UpgradeAsync(token);
                if (token.IsCancellationRequested) return;
                if (!result.Succeeded)
                {
                    if (result.Status == HCGF.Core.OperationStatus.Rejected)
                        _toast.Show(_loc.Get(breakthrough ? "home.toast_no_bundle" : "home.toast_no_coins"));
                    else if (result.Status != HCGF.Core.OperationStatus.Cancelled)
                        _toast.Show(_loc.Get(result.Status == HCGF.Core.OperationStatus.PendingRecovery ? "operation.pending" : "operation.unavailable"));
                    return;
                }
                _haptics.Play(breakthrough ? HapticStyle.Success : HapticStyle.Light);
                _audio.PlaySfx("Audio/Sfx/reward", 0.6f);
                _toast.Show(_loc.Format(breakthrough ? "home.toast_breakthrough" : "home.toast_upgraded", _hero.PowerLevel.CurrentValue));
            }
            finally { _upgradeBusy = false; }
        }

        protected override void OnBind()
        {
            View.PlayButton.OnClickAsObservable().Subscribe(_ => PlayAsync().Forget()).AddTo(Bindings);
            View.UpgradeButton.OnClickAsObservable().Subscribe(_ => UpgradeAsync(false).Forget()).AddTo(Bindings);
            if (View.BreakthroughButton != null)
                View.BreakthroughButton.OnClickAsObservable().Subscribe(_ => UpgradeAsync(true).Forget()).AddTo(Bindings);

            View.DailyBonusButton.OnClickAsObservable().Subscribe(_ =>
            {
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                _navigator.OpenCheckInAsync(OpenToken).Forget();
            }).AddTo(Bindings);

            if (View.QuestButton != null)
            {
                View.QuestButton.OnClickAsObservable().Subscribe(_ =>
                {
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    _navigator.OpenQuestsAsync(OpenToken).Forget();
                }).AddTo(Bindings);
            }

            if (View.ShopButton != null)
            {
                View.ShopButton.OnClickAsObservable().Subscribe(_ =>
                {
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    _navigator.OpenShopAsync(OpenToken).Forget();
                }).AddTo(Bindings);
            }

            if (View.SettingsButton != null)
            {
                View.SettingsButton.OnClickAsObservable().Subscribe(_ =>
                {
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    _navigator.OpenSettingsAsync(OpenToken).Forget();
                }).AddTo(Bindings);
            }

            if (View.SidebarButton != null)
            {
                View.SidebarButton.OnClickAsObservable().Subscribe(_ => OnSidebarClickedAsync().Forget()).AddTo(Bindings);
            }

            if (View.LanguageButton != null)
            {
                View.LanguageButton.OnClickAsObservable().Subscribe(_ =>
                {
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    var next = _loc.CurrentLanguage == "zh" ? "en" : "zh";
                    _loc.SetLanguage(next);
                }).AddTo(Bindings);
            }

            if (View.DailyCheckInRedDotBadge != null)
            {
                View.DailyCheckInRedDotBadge.Bind(_redDots, GameRedDots.DailyCheckIn);
            }

            if (View.QuestRedDotBadge != null)
            {
                View.QuestRedDotBadge.Bind(_redDots, GameRedDots.Quests);
            }

            if (View.LobbyRedDotBadge != null)
            {
                View.LobbyRedDotBadge.Bind(_redDots, GameRedDots.LobbyRoot);
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            Observable.CombineLatest(
                    _inventory.Observe(ItemIds.Coin),
                    _inventory.Observe(ItemIds.Gem),
                    _inventory.Observe(ItemIds.Energy),
                    (coins, gems, energy) => _loc.Format("home.currencies", coins, gems, energy, _inventory.MaxEnergy))
                .Subscribe(text => View.CurrencyText.text = text)
                .AddTo(OpenBindings);

            _inventory.SecondsToNextEnergy
                .Subscribe(RefreshEnergyRegenText)
                .AddTo(OpenBindings);

            _progression.CurrentLevel
                .Subscribe(_ => RefreshLocalizedTexts())
                .AddTo(OpenBindings);

            _hero.PowerLevel
                .Subscribe(_ => RefreshLocalizedTexts())
                .AddTo(OpenBindings);

            _redDots.Observe(GameRedDots.DailyCheckIn)
                .Subscribe(count =>
                {
                    SetButtonText(View.DailyBonusButton,
                        count > 0
                            ? _loc.Format("home.daily_claim", _checkIn.CurrentDayIndex.CurrentValue + 1)
                            : _loc.Get("home.daily_claimed"));
                })
                .AddTo(OpenBindings);

            _redDots.Observe(GameRedDots.Quests)
                .Subscribe(count =>
                {
                    if (View.QuestButton == null) return;
                    SetButtonText(View.QuestButton, count > 0 ? $"{_loc.Get("home.quests")} ({count})" : _loc.Get("home.quests_open"));
                })
                .AddTo(OpenBindings);

            _bus.Subscribe<LanguageChangedEvent>(_ => RefreshLocalizedTexts()).AddTo(OpenBindings);
            RefreshLocalizedTexts();
            return UniTask.CompletedTask;
        }

        private void RefreshLocalizedTexts()
        {
            View.TitleText.text = _loc.Format("home.stage", _progression.CurrentLevel.CurrentValue, _progression.WinStreak.CurrentValue);
            View.CurrencyText.text = _loc.Format("home.currencies",
                _inventory.Get(ItemIds.Coin),
                _inventory.Get(ItemIds.Gem),
                _inventory.Get(ItemIds.Energy),
                _inventory.MaxEnergy);
            RefreshEnergyRegenText(_inventory.SecondsToNextEnergy.CurrentValue);
            View.PowerText.text = _loc.Format("home.power", _hero.PowerLevel.CurrentValue, _hero.AttackDamage);
            _quotedEnergy = string.IsNullOrEmpty(_admission.PendingEntry) ? LevelEnergyCost : 0;
            SetButtonText(View.PlayButton, _loc.Format("home.play_cost", _quotedEnergy));
            SetButtonText(View.UpgradeButton, _loc.Format("home.upgrade", _hero.UpgradeCost));
            if (View.BreakthroughButton != null)
            {
                SetButtonText(View.BreakthroughButton, _loc.Format("home.breakthrough", _hero.BreakthroughCoinCost, _hero.BreakthroughGemCost));
            }

            var dailyCount = _redDots.GetCount(GameRedDots.DailyCheckIn);
            SetButtonText(View.DailyBonusButton,
                dailyCount > 0
                    ? _loc.Format("home.daily_claim", _checkIn.CurrentDayIndex.CurrentValue + 1)
                    : _loc.Get("home.daily_claimed"));
            if (View.ShopButton != null) SetButtonText(View.ShopButton, _loc.Get("home.shop"));
            if (View.SettingsButton != null) SetButtonText(View.SettingsButton, _loc.Get("home.settings"));
            if (View.LanguageButton != null) SetButtonText(View.LanguageButton, _loc.Get("home.lang"));
            if (View.QuestButton != null)
            {
                var ready = _redDots.GetCount(GameRedDots.Quests);
                SetButtonText(View.QuestButton, ready > 0 ? $"{_loc.Get("home.quests")} ({ready})" : _loc.Get("home.quests_open"));
            }

            RefreshSidebarButton();
        }

        private void RefreshEnergyRegenText(int seconds)
        {
            if (View.EnergyRegenText == null) return;
            if (seconds <= 0 || _inventory.Get(ItemIds.Energy) >= _inventory.MaxEnergy)
            {
                View.EnergyRegenText.text = _loc.Get("home.energy_full");
                return;
            }
            var mins = seconds / 60;
            var secs = seconds % 60;
            View.EnergyRegenText.text = _loc.Format("home.energy_regen", mins, secs);
        }

        private void RefreshSidebarButton()
        {
            if (View.SidebarButton == null) return;
            var supported = _sidebar != null && _sidebar.IsSupported;
            View.SidebarButton.gameObject.SetActive(supported);
            if (!supported) return;

            if (_liveOps.IsSidebarRewardClaimed)
            {
                View.SidebarButton.interactable = false;
                SetButtonText(View.SidebarButton, _loc.Get("home.sidebar_claimed"));
                return;
            }

            View.SidebarButton.interactable = true;
            SetButtonText(View.SidebarButton, _sidebar.LaunchedFromSidebar ? _loc.Get("home.sidebar_claim") : _loc.Get("home.sidebar_go"));
        }

        private async UniTaskVoid OnSidebarClickedAsync()
        {
            if (_sidebar == null || !_sidebar.IsSupported || _liveOps.IsSidebarRewardClaimed) return;

            if (!_sidebar.LaunchedFromSidebar)
            {
                var navigated = await _sidebar.NavigateToSidebarAsync(OpenToken);
                _toast.Show(_loc.Get(navigated ? "home.toast_sidebar_go" : "home.toast_sidebar_unsupported"));
                return;
            }

            if (_liveOps.TryClaimSidebarReward())
            {
                _haptics.Play(HapticStyle.Success);
                _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                _flying.PlayBurst(new FlyingRewardRequest(
                    new Vector2(0, -560),
                    new Vector2(0, 440),
                    new Color(0.32f, 0.86f, 1f),
                    8,
                    onAllArrived: () => _toast.Show(_loc.Get("home.toast_sidebar_claimed"))));
                RefreshSidebarButton();
            }
        }

        private bool _starting;

        private async UniTaskVoid PlayAsync()
        {
            if (_starting) return;
            var token = OpenToken;
            _starting = true;
            try
            {
                var quoted = _quotedEnergy;
                if (_navigator is IGameplayPreflight preflight)
                    await preflight.PrepareGameplayAsync(token);
                token.ThrowIfCancellationRequested();
                var result = _admission.Reserve(quoted);
                if (token.IsCancellationRequested) return;
                if (result.Status == OperationStatus.PendingRecovery)
                {
                    _toast.Show(_loc.Get("operation.pending"));
                    await LocalSaveRecoveredEvent.WaitAsync(_bus, result.Receipt, token);
                }
                else if (!result.Succeeded)
                {
                    _haptics.Play(HapticStyle.Warning);
                    _toast.Show(_loc.Get(result.Reason == "insufficient_balance" ? "home.toast_no_energy" : "operation.unavailable"));
                    return;
                }
                token.ThrowIfCancellationRequested();
                var ticket = _admission.PendingEntry;
                if (string.IsNullOrEmpty(ticket)) return;
                _haptics.Play(HapticStyle.Medium);
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                // Navigation owns the transition, including closing this presenter.
                await _navigator.StartGameplayAsync();
                // The level now owns the admission. Do not use the closed window's token.
                var consumed = _admission.Consume(ticket);
                if (!consumed.Succeeded)
                    Log.Warning("Gameplay", $"Admission completion: {consumed.Status} {consumed.Reason}");
            }
            catch (System.OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (System.Exception error)
            {
                Log.Warning("Gameplay", "Could not start level: " + error.Message);
                if (!token.IsCancellationRequested)
                {
                    RefreshLocalizedTexts();
                    _toast.Show(_loc.Get("operation.unavailable"));
                }
            }
            finally { _starting = false; }
        }

        private static void SetButtonText(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
