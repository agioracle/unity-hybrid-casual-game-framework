using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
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
        private readonly IPlayerProgression _progression;
        private readonly DailyCheckInModel _checkIn;
        private readonly QuestTrackerModel _quests;
        private readonly IGameLiveOpsService _liveOps;
        private readonly IHeroUpgradeService _hero;
        private readonly IRedDotService _redDots;
        private readonly IToastService _toast;
        private readonly IFlyingRewardService _flying;
        private readonly ILocalizationService _loc;
        private readonly IEventBus _bus;
        private readonly IAudioService _audio;
        private readonly IGameFlowNavigator _navigator;
        private readonly IHapticsService _haptics;

        [UnityEngine.Scripting.Preserve]
        public HomePresenter(
            InventoryModel inventory,
            IEconomyService economy,
            IPlayerProgression progression,
            DailyCheckInModel checkIn,
            QuestTrackerModel quests,
            IGameLiveOpsService liveOps,
            IHeroUpgradeService hero,
            IRedDotService redDots,
            IToastService toast,
            IFlyingRewardService flying,
            ILocalizationService loc,
            IEventBus bus,
            IAudioService audio,
            IGameFlowNavigator navigator,
            IHapticsService haptics)
        {
            _inventory = inventory;
            _economy = economy;
            _progression = progression;
            _checkIn = checkIn;
            _quests = quests;
            _liveOps = liveOps;
            _hero = hero;
            _redDots = redDots;
            _toast = toast;
            _flying = flying;
            _loc = loc;
            _bus = bus;
            _audio = audio;
            _navigator = navigator;
            _haptics = haptics;
        }

        protected override void OnBind()
        {
            View.PlayButton.OnClickAsObservable().Subscribe(_ => OnPlayClicked()).AddTo(Bindings);
            View.UpgradeButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_hero.TryUpgrade())
                {
                    _haptics.Play(HapticStyle.Light);
                    _audio.PlaySfx("Audio/Sfx/reward", 0.6f);
                    _toast.Show(_loc.Format("home.toast_upgraded", _hero.PowerLevel.CurrentValue));
                }
                else
                {
                    _toast.Show(_loc.Get("home.toast_no_coins"));
                }
            }).AddTo(Bindings);

            View.DailyBonusButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_liveOps.TryClaimDailyCheckIn())
                {
                    _haptics.Play(HapticStyle.Success);
                    _audio.PlaySfx("Audio/Sfx/reward", 0.7f);
                    _flying.PlayBurst(new Vector2(0, -320), new Vector2(0, 380), new Color(1f, 0.84f, 0.2f), 10);
                    _toast.Show(_loc.Get("home.toast_checkin"));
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
                    _navigator.OpenShopAsync(OpenToken).Forget();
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
                View.QuestRedDotBadge.Bind(_redDots, GameRedDots.Quests);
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

            _progression.CurrentLevel
                .Subscribe(_ => RefreshLocalizedTexts())
                .AddTo(OpenBindings);

            _hero.PowerLevel
                .Subscribe(_ => RefreshLocalizedTexts())
                .AddTo(OpenBindings);

            _redDots.Observe(GameRedDots.DailyCheckIn)
                .Subscribe(count =>
                {
                    View.DailyBonusButton.interactable = count > 0;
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
            View.CurrencyText.text = _loc.Format("home.currencies",
                _inventory.Get(ItemIds.Coin),
                _inventory.Get(ItemIds.Gem),
                _inventory.Get(ItemIds.Energy),
                _inventory.MaxEnergy);
            View.PowerText.text = _loc.Format("home.power", _hero.PowerLevel.CurrentValue, _hero.AttackDamage);
            SetButtonText(View.PlayButton, _loc.Get("home.play"));
            SetButtonText(View.UpgradeButton, _loc.Format("home.upgrade", _hero.UpgradeCost));
            var dailyCount = _redDots.GetCount(GameRedDots.DailyCheckIn);
            SetButtonText(View.DailyBonusButton,
                dailyCount > 0
                    ? _loc.Format("home.daily_claim", _checkIn.CurrentDayIndex.CurrentValue + 1)
                    : _loc.Get("home.daily_claimed"));
            if (View.ShopButton != null) SetButtonText(View.ShopButton, _loc.Get("home.shop"));
            if (View.LanguageButton != null) SetButtonText(View.LanguageButton, _loc.Get("home.lang"));
            if (View.QuestButton != null)
            {
                var ready = _redDots.GetCount(GameRedDots.Quests);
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
                    _toast.Show(_loc.Format("home.toast_quest", q.id));
                    return;
                }
            }
        }

        private void OnPlayClicked()
        {
            if (!_economy.TrySpend(ItemIds.Energy, LevelEnergyCost, "start_level"))
            {
                _haptics.Play(HapticStyle.Warning);
                _toast.Show(_loc.Get("home.toast_no_energy"));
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
