using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Assets;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core;
using HCGF.Platform;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Gameplay
{
    public sealed class GameplayHudPresenter : Presenter<GameplayHudView>
    {
        public const string FloatingDamageLocation = "VFX/FloatingDamage";

        private readonly CombatSession _session;
        private readonly IHeroCombatStats _heroStats;
        private readonly IHapticsService _haptics;
        private readonly IAudioService _audio;
        private readonly IGameObjectPool _pool;
        private readonly ILocalizationService _loc;
        private readonly ITimerService _timers;
        private readonly IGameFlowNavigator _navigator;
        private TimerHandle _cooldownTimer;

        [UnityEngine.Scripting.Preserve]
        public GameplayHudPresenter(
            CombatSession session,
            IHeroCombatStats heroStats,
            IHapticsService haptics,
            IAudioService audio,
            IGameObjectPool pool,
            ILocalizationService loc,
            ITimerService timers,
            IGameFlowNavigator navigator)
        {
            _session = session;
            _heroStats = heroStats;
            _haptics = haptics;
            _audio = audio;
            _pool = pool;
            _loc = loc;
            _timers = timers;
            _navigator = navigator;
        }

        protected override void OnBind()
        {
            View.AttackButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_session.IsPaused.CurrentValue) return;
                ExecuteStrike(_heroStats.AttackDamage, 0.6f);
            }).AddTo(Bindings);

            if (View.SkillButton != null)
            {
                View.SkillButton.OnClickAsObservable().Subscribe(_ =>
                {
                    if (_session.IsPaused.CurrentValue || _session.SkillCooldownRemaining.CurrentValue > 0f) return;
                    var dmg = _heroStats.AttackDamage * CombatSession.PowerSkillDamageMultiplier;
                    ExecuteStrike(dmg, 0.85f);
                    _session.StartSkillCooldown();
                }).AddTo(Bindings);
            }

            View.UndoButton.OnClickAsObservable().Subscribe(_ =>
            {
                if (_session.IsPaused.CurrentValue) return;
                _session.History.Undo();
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                RefreshHistoryButtons();
            }).AddTo(Bindings);

            if (View.RedoButton != null)
            {
                View.RedoButton.OnClickAsObservable().Subscribe(_ =>
                {
                    if (_session.IsPaused.CurrentValue) return;
                    _session.History.Redo();
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    RefreshHistoryButtons();
                }).AddTo(Bindings);
            }

            if (View.PauseButton != null)
            {
                View.PauseButton.OnClickAsObservable().Subscribe(_ =>
                {
                    _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                    _session.SetPaused(true);
                    _navigator.OpenGameplayPauseAsync(OpenToken).Forget();
                }).AddTo(Bindings);
            }
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            var bossName = _loc.Get(_session.BossNameKey);
            View.HeaderText.text = $"LV.{_session.Level} · {bossName}";
            RefreshHistoryButtons();

            SetButtonText(View.AttackButton, _loc.Get("gameplay.attack"));
            SetButtonText(View.UndoButton, _loc.Get("gameplay.undo"));
            SetButtonText(View.RedoButton, _loc.Get("gameplay.redo"));
            SetButtonText(View.PauseButton, _loc.Get("gameplay.pause"));

            _session.BossHp
                .Subscribe(hp => View.ProgressText.text = _loc.Format("gameplay.boss_hp", hp, _session.MaxBossHp))
                .AddTo(OpenBindings);

            _session.RemainingTime
                .Subscribe(t => View.TimerText.text = _loc.Format("gameplay.time_left", t))
                .AddTo(OpenBindings);

            _session.SkillCooldownRemaining
                .Subscribe(RefreshSkillButton)
                .AddTo(OpenBindings);

            // Drive skill cooldown ticks via framework ITimerService (10Hz logical timer).
            _timers.Cancel(_cooldownTimer);
            _cooldownTimer = _timers.ScheduleRepeating(0.1f, () => _session.TickSkillCooldown(0.1f));

            return UniTask.CompletedTask;
        }

        protected override UniTask OnCloseAsync(CancellationToken cancellationToken)
        {
            _timers.Cancel(_cooldownTimer);
            _cooldownTimer = default;
            return UniTask.CompletedTask;
        }

        private void ExecuteStrike(int dmg, float volume)
        {
            _session.History.Execute(new StrikeBossUndoableCommand(_session, dmg));
            _haptics.Play(HapticStyle.Light);
            _audio.PlaySfx("Audio/Sfx/hit", volume, Random.Range(0.95f, 1.1f));
            SpawnFloatingDamage(dmg);
            RefreshHistoryButtons();
        }

        private void RefreshHistoryButtons()
        {
            if (View.UndoButton != null) View.UndoButton.interactable = _session.History.CanUndo;
            if (View.RedoButton != null) View.RedoButton.interactable = _session.History.CanRedo;
        }

        private void RefreshSkillButton(float remaining)
        {
            if (View.SkillButton == null) return;
            var ready = remaining <= 0f;
            View.SkillButton.interactable = ready;
            SetButtonText(View.SkillButton, ready
                ? _loc.Get("gameplay.skill_ready")
                : _loc.Format("gameplay.skill_cd", remaining));
        }

        private void SpawnFloatingDamage(int damage)
        {
            var parent = View.FloatingTextRoot != null ? View.FloatingTextRoot : View.transform;
            if (!_pool.TryRent(FloatingDamageLocation, Vector3.zero, Quaternion.identity, parent, out var rental)) return;
            var fx = rental.Instance.GetComponent<FloatingDamageText>();
            if (fx != null)
            {
                fx.Play(damage, new Vector2(Random.Range(-140f, 140f), 260f), rental);
            }
            else rental.TryReturn();
        }

        private static void SetButtonText(Button button, string text)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.text = text;
        }
    }
}
