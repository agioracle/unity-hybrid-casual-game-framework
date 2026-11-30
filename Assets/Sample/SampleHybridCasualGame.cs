using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Commands;
using HCGF.Core.FSM;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;
using VContainer;
using VContainer.Unity;

namespace HCGF.Sample
{
    // ============================================================================================
    // 1. GAME-SPECIFIC UPGRADE MODEL + DIRECT SERVICE METHOD (Zero CommandBus Boilerplate)
    // ============================================================================================

    [Serializable]
    public sealed class HeroUpgradeDto
    {
        public int powerLevel = 1;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class HeroUpgradeModel : SaveableModel<HeroUpgradeDto>, IDisposable
    {
        private readonly ReactiveProperty<int> _powerLevel = new ReactiveProperty<int>(1);
        public override string SaveKey => "sample.hero_upgrades";
        public ReadOnlyReactiveProperty<int> PowerLevel => _powerLevel;
        public int AttackDamage => 8 + _powerLevel.CurrentValue * 4;
        public long UpgradeCost => 40L * _powerLevel.CurrentValue;

        /// <summary>Direct domain method: F12 jumps straight here with zero generic CommandBus overhead.</summary>
        public bool TryUpgrade(IEconomyService economy)
        {
            if (!economy.TrySpend(ItemIds.Coin, UpgradeCost, "hero_power")) return false;
            _powerLevel.Value++;
            MarkDirty();
            return true;
        }

        protected override void OnLoaded() => _powerLevel.Value = Mathf.Max(1, Data.powerLevel);
        protected override void OnBeforeSave() => Data.powerLevel = _powerLevel.CurrentValue;
        public void Dispose() => _powerLevel.Dispose();
    }

    // ============================================================================================
    // 2. CORE GAMEPLAY SESSION + UNDOABLE COMMAND (Where GoF Command Pattern Truly Shines: Undo/Redo)
    // ============================================================================================

    [UnityEngine.Scripting.Preserve]
    public sealed class CombatSession
    {
        public readonly ReactiveProperty<int> BossHp = new ReactiveProperty<int>(100);
        public readonly ReactiveProperty<float> RemainingTime = new ReactiveProperty<float>(15f);
        public int MaxBossHp { get; private set; } = 100;
        public int Level { get; private set; } = 1;
        public CommandHistory History { get; } = new CommandHistory(32);

        public void StartLevel(int level)
        {
            Level = level;
            MaxBossHp = 60 + level * 25;
            BossHp.Value = MaxBossHp;
            RemainingTime.Value = 15f;
            History.Clear();
        }
    }

    /// <summary>Local GoF Command instantiated without DI strictly because gameplay requires Undo/Redo.</summary>
    public sealed class StrikeBossUndoableCommand : IUndoableCommand
    {
        private readonly CombatSession _session;
        private readonly int _damage;
        private int _appliedDamage;

        public StrikeBossUndoableCommand(CombatSession session, int damage)
        {
            _session = session;
            _damage = damage;
        }

        public void Execute()
        {
            var before = _session.BossHp.CurrentValue;
            var after = Mathf.Max(0, before - _damage);
            _appliedDamage = before - after;
            _session.BossHp.Value = after;
        }

        public void Undo() => _session.BossHp.Value = Mathf.Min(_session.MaxBossHp, _session.BossHp.CurrentValue + _appliedDamage);
    }

    // ============================================================================================
    // 3. MVP VIEWS & PRESENTERS (Calling Domain Services Directly)
    // ============================================================================================

    public sealed class HomeView : ViewBase
    {
        public Text TitleText;
        public Text CurrencyText;
        public Text PowerText;
        public Button PlayButton;
        public Button UpgradeButton;
        public Button DailyBonusButton;
    }

    public sealed class HomePresenter : Presenter<HomeView>
    {
        private const int LevelEnergyCost = 5;

        private readonly InventoryModel _inventory;
        private readonly IEconomyService _economy;
        private readonly ProgressionModel _progression;
        private readonly ILiveOpsService _liveOps;
        private readonly HeroUpgradeModel _hero;
        private readonly IRedDotService _redDots;
        private readonly IToastService _toast;
        private readonly IFlyingRewardService _flying;
        private readonly IGameStateMachine _fsm;
        private readonly IHapticsService _haptics;

        [UnityEngine.Scripting.Preserve]
        public HomePresenter(
            InventoryModel inventory,
            IEconomyService economy,
            ProgressionModel progression,
            ILiveOpsService liveOps,
            HeroUpgradeModel hero,
            IRedDotService redDots,
            IToastService toast,
            IFlyingRewardService flying,
            IGameStateMachine fsm,
            IHapticsService haptics)
        {
            _inventory = inventory;
            _economy = economy;
            _progression = progression;
            _liveOps = liveOps;
            _hero = hero;
            _redDots = redDots;
            _toast = toast;
            _flying = flying;
            _fsm = fsm;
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
                    _flying.PlayBurst(new Vector2(0, -360), new Vector2(0, 380), new Color(1f, 0.84f, 0.2f), 10);
                    _toast.Show("Daily Check-In claimed!");
                }
            }).AddTo(Bindings);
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
                .Subscribe(lvl => View.TitleText.text = $"STAGE {lvl}  (Streak {_progression.WinStreak.CurrentValue})")
                .AddTo(OpenBindings);

            _hero.PowerLevel
                .Subscribe(lv =>
                {
                    View.PowerText.text = $"Tap Power Lv.{lv}  (DMG {_hero.AttackDamage})";
                    View.UpgradeButton.GetComponentInChildren<Text>().text = $"UPGRADE POWER ({_hero.UpgradeCost} Coins)";
                })
                .AddTo(OpenBindings);

            _redDots.Observe(LiveOpsRedDots.DailyCheckIn)
                .Subscribe(count =>
                {
                    View.DailyBonusButton.interactable = count > 0;
                    var lbl = View.DailyBonusButton.GetComponentInChildren<Text>();
                    lbl.text = count > 0 ? $"CLAIM DAILY BONUS (Day {_progression.CheckInDay.CurrentValue + 1}) ●" : "DAILY BONUS CLAIMED";
                })
                .AddTo(OpenBindings);

            return UniTask.CompletedTask;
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
            _fsm.ChangeStateAsync<GameplayState>().Forget();
        }
    }

    public sealed class GameplayHudView : ViewBase
    {
        public Text HeaderText;
        public Text ProgressText;
        public Text TimerText;
        public Button AttackButton;
        public Button UndoButton;
    }

    public sealed class GameplayHudPresenter : Presenter<GameplayHudView>
    {
        private readonly CombatSession _session;
        private readonly HeroUpgradeModel _hero;
        private readonly IHapticsService _haptics;

        [UnityEngine.Scripting.Preserve]
        public GameplayHudPresenter(CombatSession session, HeroUpgradeModel hero, IHapticsService haptics)
        {
            _session = session;
            _hero = hero;
            _haptics = haptics;
        }

        protected override void OnBind()
        {
            View.AttackButton.OnClickAsObservable().Subscribe(_ =>
            {
                _session.History.Execute(new StrikeBossUndoableCommand(_session, _hero.AttackDamage));
                _haptics.Play(HapticStyle.Light);
                View.UndoButton.interactable = _session.History.CanUndo;
            }).AddTo(Bindings);

            View.UndoButton.OnClickAsObservable().Subscribe(_ =>
            {
                _session.History.Undo();
                View.UndoButton.interactable = _session.History.CanUndo;
            }).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            View.HeaderText.text = $"LEVEL {_session.Level}";
            View.UndoButton.interactable = _session.History.CanUndo;

            _session.BossHp
                .Subscribe(hp => View.ProgressText.text = $"Boss HP: {hp} / {_session.MaxBossHp}")
                .AddTo(OpenBindings);

            _session.RemainingTime
                .Subscribe(t => View.TimerText.text = $"Time Left: {t:0.0}s")
                .AddTo(OpenBindings);

            return UniTask.CompletedTask;
        }
    }

    public readonly struct LevelOutcomeArgs
    {
        public readonly bool Won;
        public readonly long BaseCoins;
        public LevelOutcomeArgs(bool won, long baseCoins) { Won = won; BaseCoins = baseCoins; }
    }

    public sealed class ResultPopupView : ViewBase
    {
        public Text OutcomeText;
        public Text RewardText;
        public Button ClaimX3AdButton;
        public Button ContinueButton;
    }

    public sealed class ResultPopupPresenter : Presenter<ResultPopupView, LevelOutcomeArgs>
    {
        private readonly IMonetizationService _monetization;
        private readonly IGameStateMachine _fsm;
        private LevelOutcomeArgs _args;

        [UnityEngine.Scripting.Preserve]
        public ResultPopupPresenter(IMonetizationService monetization, IGameStateMachine fsm)
        {
            _monetization = monetization;
            _fsm = fsm;
        }

        protected override void OnBind()
        {
            View.ClaimX3AdButton.OnClickAsObservable().Subscribe(_ => ClaimBonusAdAsync().Forget()).AddTo(Bindings);
            View.ContinueButton.OnClickAsObservable().Subscribe(_ => ContinueToHomeAsync().Forget()).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(LevelOutcomeArgs args, CancellationToken cancellationToken)
        {
            _args = args;
            View.OutcomeText.text = args.Won ? "VICTORY!" : "TIME UP!";
            View.RewardText.text = args.Won ? $"+{args.BaseCoins} Coins" : "Upgrade Tap Power & retry!";
            View.ClaimX3AdButton.gameObject.SetActive(args.Won && _monetization.IsRewardedReady("result_x3"));
            View.ClaimX3AdButton.interactable = true;
            return UniTask.CompletedTask;
        }

        private async UniTaskVoid ClaimBonusAdAsync()
        {
            View.ClaimX3AdButton.interactable = false;
            var extraCoins = _args.BaseCoins * 2;
            var claimed = await _monetization.ClaimAdRewardAsync(new ItemStack(ItemIds.Coin, extraCoins), "result_x3", OpenToken);
            if (claimed) View.RewardText.text = $"+{_args.BaseCoins * 3} Coins (x3 Bonus!)";
            await ContinueToHomeAsync();
        }

        private async UniTask ContinueToHomeAsync()
        {
            await _monetization.TryShowInterstitialAsync("post_level", OpenToken);
            await _fsm.ChangeStateAsync<HomeState>();
        }
    }

    // ============================================================================================
    // 4. MACRO GAME FLOW STATES
    // ============================================================================================

    public sealed class HomeState : IState
    {
        private readonly IUIService _ui;
        private readonly IPreloadService _preload;
        private readonly IPlatformService _platform;

        [UnityEngine.Scripting.Preserve]
        public HomeState(IUIService ui, IPreloadService preload, IPlatformService platform)
        {
            _ui = ui;
            _preload = preload;
            _platform = platform;
        }

        public async UniTask EnterAsync(CancellationToken cancellationToken)
        {
            await _ui.OpenAsync<HomePresenter>(cancellationToken);
            _preload.Resume();
            _platform.TriggerGC();
        }

        public UniTask ExitAsync(CancellationToken cancellationToken) => _ui.CloseAsync<HomePresenter>(cancellationToken);
    }

    public sealed class GameplayState : IState, ITickableState
    {
        private readonly CombatSession _session;
        private readonly ProgressionModel _progression;
        private readonly IUIService _ui;
        private readonly IPreloadService _preload;
        private readonly IGameRecorderService _recorder;
        private readonly IGameStateMachine _fsm;
        private bool _finished;

        [UnityEngine.Scripting.Preserve]
        public GameplayState(
            CombatSession session,
            ProgressionModel progression,
            IUIService ui,
            IPreloadService preload,
            IGameRecorderService recorder,
            IGameStateMachine fsm)
        {
            _session = session;
            _progression = progression;
            _ui = ui;
            _preload = preload;
            _recorder = recorder;
            _fsm = fsm;
        }

        public async UniTask EnterAsync(CancellationToken cancellationToken)
        {
            _finished = false;
            _preload.Pause();
            _session.StartLevel(_progression.CurrentLevel.CurrentValue);
            if (_recorder.IsSupported) _recorder.StartRecording(120);
            await _ui.OpenAsync<GameplayHudPresenter>(cancellationToken);
        }

        public void Tick(float deltaTime)
        {
            if (_finished) return;

            if (_session.BossHp.CurrentValue <= 0)
            {
                Finish(won: true);
                return;
            }

            var next = _session.RemainingTime.CurrentValue - deltaTime;
            _session.RemainingTime.Value = Mathf.Max(0f, next);
            if (next <= 0f) Finish(won: false);
        }

        public UniTask ExitAsync(CancellationToken cancellationToken)
        {
            if (_recorder.IsRecording) _recorder.StopRecording();
            return _ui.CloseAsync<GameplayHudPresenter>(cancellationToken);
        }

        private void Finish(bool won)
        {
            _finished = true;
            var reward = won ? 35L + _session.Level * 15L : 0L;
            _fsm.ChangeStateAsync<ResultState, LevelOutcomeArgs>(new LevelOutcomeArgs(won, reward)).Forget();
        }
    }

    public sealed class ResultState : IPayloadState<LevelOutcomeArgs>
    {
        private readonly ILiveOpsService _liveOps;
        private readonly IUIService _ui;

        [UnityEngine.Scripting.Preserve]
        public ResultState(ILiveOpsService liveOps, IUIService ui)
        {
            _liveOps = liveOps;
            _ui = ui;
        }

        public async UniTask EnterAsync(LevelOutcomeArgs payload, CancellationToken cancellationToken)
        {
            _liveOps.CompleteLevel(payload.Won, payload.BaseCoins);
            await _ui.OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>(payload, cancellationToken);
        }

        public UniTask ExitAsync(CancellationToken cancellationToken) => _ui.CloseAsync<ResultPopupPresenter>(cancellationToken);
    }

    // ============================================================================================
    // 5. BOOT ENTRY & ROOT LIFETIME SCOPE
    // ============================================================================================

    [UnityEngine.Scripting.Preserve]
    public sealed class SampleGameEntry : IGameEntry
    {
        private readonly IGameStateMachine _fsm;

        [UnityEngine.Scripting.Preserve]
        public SampleGameEntry(IGameStateMachine fsm) => _fsm = fsm;

        public UniTask OnBootCompletedAsync(CancellationToken cancellationToken) => _fsm.ChangeStateAsync<HomeState>(cancellationToken);
    }

    public sealed class SampleLifetimeScope : FrameworkLifetimeScope
    {
        protected override bool RegisterCustomAssetBackend(IContainerBuilder builder, AssetSettings assetSettings)
        {
            builder.Register<SampleProceduralAssetService>(Lifetime.Singleton).As<IAssetService>();
            return true;
        }

        protected override void ConfigureGame(IContainerBuilder builder)
        {
            // Modular Template Feature Kits (each exposes clean Domain Services + Models)
            new EconomyInstaller().Install(builder);
            new MonetizationInstaller().Install(builder);
            new LiveOpsInstaller().Install(builder);
            new TemplateUIInstaller().Install(builder);
            new DebugToolsInstaller().Install(builder);

            // Concrete Game Models (no unnecessary CommandHandler wrapper classes!)
            builder.RegisterSaveable<HeroUpgradeModel>();
            builder.Register<CombatSession>(Lifetime.Singleton);

            // MVP UI Windows
            builder.RegisterWindow<HomePresenter>(new UIWindowConfig("UI/HomeView", UILayer.Screen)
            {
                CacheOnClose = true,
                Fullscreen = true,
                CloseOnBack = false,
            });
            builder.RegisterWindow<GameplayHudPresenter>(new UIWindowConfig("UI/GameplayHudView", UILayer.Screen)
            {
                CacheOnClose = true,
                Fullscreen = true,
                CloseOnBack = false,
            });
            builder.RegisterWindow<ResultPopupPresenter>(new UIWindowConfig("UI/ResultPopupView", UILayer.Popup)
            {
                CacheOnClose = false,
                Fullscreen = false,
                CloseOnBack = false,
            });

            // Macro Flow States
            builder.RegisterState<HomeState>();
            builder.RegisterState<GameplayState>();
            builder.RegisterState<ResultState>();

            // Boot handoff
            builder.Register<SampleGameEntry>(Lifetime.Singleton).As<IGameEntry>();
        }
    }
}
