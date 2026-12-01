using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Features.HeroUpgrade;
using Game.Features.Shop;
using HCGF.Audio;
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
        private const int LevelEnergyCost = 5;

        private readonly InventoryModel _inventory;
        private readonly IEconomyService _economy;
        private readonly ProgressionModel _progression;
        private readonly QuestModel _quests;
        private readonly ILiveOpsService _liveOps;
        private readonly HeroUpgradeModel _hero;
        private readonly IRedDotService _redDots;
        private readonly IToastService _toast;
        private readonly IFlyingRewardService _flying;
        private readonly ILocalizationService _loc;
        private readonly IEventBus _bus;
        private readonly IAudioService _audio;
        private readonly IUIService _ui;
        private readonly IGameFlowNavigator _navigator;
        private readonly IHapticsService _haptics;

        [UnityEngine.Scripting.Preserve]
        public HomePresenter(
            InventoryModel inventory,
            IEconomyService economy,
            ProgressionModel progression,
            QuestModel quests,
            ILiveOpsService liveOps,
            HeroUpgradeModel hero,
            IRedDotService redDots,
            IToastService toast,
            IFlyingRewardService flying,
            ILocalizationService loc,
            IEventBus bus,
            IAudioService audio,
            IUIService ui,
            IGameFlowNavigator navigator,
            IHapticsService haptics)
        {
            _inventory = inventory;
            _economy = economy;
            _progression = progression;
            _quests = quests;
            _liveOps = liveOps;
            _hero = hero;
            _redDots = redDots;
            _toast = toast;
            _flying = flying;
            _loc = loc;
            _bus = bus;
            _audio = audio;
            _ui = ui;
            _navigator = navigator;
            _haptics = haptics;
        }

        protected override void OnBind()
        {
            View.PlayButton.OnClickAsObservable().Subscribe(_ => OnPlayClicked()).AddTo(Bindings);
            View.UpgradeButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_hero.TryUpgrade(_economy))
                {
                    _haptics.Play(HapticStyle.Light);
                    _audio.PlaySfx("Audio/Sfx/reward", 0.6f);
                    _toast.Show($"Power upgraded to Lv.{_hero.PowerLevel.CurrentValue}!");
                }
                else
                {
                    _toast.Show("Not enough Coins!");
                }
            }).AddTo(Bindings);

            View.DailyBonusButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_liveOps.TryClaimDailyCheckIn())
                {
                    _haptics.Play(HapticStyle.Success);
                    _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                    _flying.PlayBurst(new Vector2(0, -320), new Vector2(0, 380), new Color(1f, 0.84f, 0.2f), 10);
                    _toast.Show("Daily Check-In claimed!");
                }
            }).AddTo(Bindings);

            if (View.QuestButton != null)
            {
                View.QuestButton.OnClickAsObservable().Subscribe(_ => ClaimFirstReadyQuest()).AddTo(Bindings);
            }

            if (View.ShopButton != null)
            {
                View.ShopButton.OnClickAsObservable().Subscribe(_ =>
                {
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    _ui.OpenAsync<ShopPopupPresenter>(OpenToken).Forget();
                }).AddTo(Bindings);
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

            if (View.QuestRedDotBadge != null)
            {
                View.QuestRedDotBadge.Bind(_redDots, LiveOpsRedDots.Quests);
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            Observable.CombineLatest(
                    _inventory.Observe(ItemIds.Coin),
                    _inventory.Observe(ItemIds.Gem),
                    _inventory.Observe(ItemIds.Energy),
                    (coins, gems, energy) => $"Coins: {coins}   Gems: {gems}   Energy: {energy}/{_inventory.MaxEnergy}")
                .Subscribe(text => View.CurrencyText.text = text)
                .AddTo(OpenBindings);

            _progression.CurrentLevel
                .Subscribe(_ => RefreshLocalizedTexts())
                .AddTo(OpenBindings);

            _hero.PowerLevel
                .Subscribe(_ => RefreshLocalizedTexts())
                .AddTo(OpenBindings);

            _redDots.Observe(LiveOpsRedDots.DailyCheckIn)
                .Subscribe(count =>
                {
                    View.DailyBonusButton.interactable = count > 0;
                    SetButtonText(View.DailyBonusButton,
                        count > 0 ? $"CLAIM DAILY BONUS (Day {_progression.CheckInDay.CurrentValue + 1}) ●" : "DAILY BONUS CLAIMED");
                })
                .AddTo(OpenBindings);

            _redDots.Observe(LiveOpsRedDots.Quests)
                .Subscribe(count =>
                {
                    if (View.QuestButton == null) return;
                    View.QuestButton.interactable = count > 0;
                    SetButtonText(View.QuestButton, count > 0 ? $"{_loc.Get("home.quests")} ({count})" : _loc.Get("home.quests_done"));
                })
                .AddTo(OpenBindings);

            _bus.Subscribe<LanguageChangedEvent>(_ => RefreshLocalizedTexts()).AddTo(OpenBindings);
            RefreshLocalizedTexts();
            return UniTask.CompletedTask;
        }

        private void RefreshLocalizedTexts()
        {
            View.TitleText.text = _loc.Format("home.stage", _progression.CurrentLevel.CurrentValue, _progression.WinStreak.CurrentValue);
            View.PowerText.text = $"Tap Power Lv.{_hero.PowerLevel.CurrentValue}  (DMG {_hero.AttackDamage})";
            SetButtonText(View.PlayButton, _loc.Get("home.play"));
            SetButtonText(View.UpgradeButton, _loc.Format("home.upgrade", _hero.UpgradeCost));
            if (View.ShopButton != null) SetButtonText(View.ShopButton, _loc.Get("home.shop"));
            if (View.LanguageButton != null) SetButtonText(View.LanguageButton, _loc.Get("home.lang"));
            if (View.QuestButton != null)
            {
                var ready = _redDots.GetCount(LiveOpsRedDots.Quests);
                SetButtonText(View.QuestButton, ready > 0 ? $"{_loc.Get("home.quests")} ({ready})" : _loc.Get("home.quests_done"));
            }
        }

        private void ClaimFirstReadyQuest()
        {
            var list = _quests.Quests;
            for (var i = 0; i < list.Count; i++)
            {
                var q = list[i];
                if (!q.claimed && q.progress >= q.target && _liveOps.TryClaimQuest(q.id))
                {
                    _haptics.Play(HapticStyle.Success);
                    _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                    _flying.PlayBurst(new Vector2(0, -440), new Vector2(0, 380), new Color(1f, 0.84f, 0.2f), 8);
                    _toast.Show($"Quest '{q.id}' claimed!");
                    return;
                }
            }
        }

        private void OnPlayClicked()
        {
            if (!_economy.TrySpend(ItemIds.Energy, LevelEnergyCost, "start_level"))
            {
                _haptics.Play(HapticStyle.Warning);
                _toast.Show("Not enough Energy!");
                return;
            }
            _haptics.Play(HapticStyle.Medium);
            _audio.PlaySfx("Audio/Sfx/click", 0.5f);
            _navigator.StartGameplayAsync().Forget();
        }

        private static void SetButtonText(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
