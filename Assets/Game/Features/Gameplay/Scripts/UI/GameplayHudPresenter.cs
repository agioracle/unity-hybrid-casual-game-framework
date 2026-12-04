using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Assets;
using HCGF.Audio;
using HCGF.Config;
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

        [UnityEngine.Scripting.Preserve]
        public GameplayHudPresenter(
            CombatSession session,
            IHeroCombatStats heroStats,
            IHapticsService haptics,
            IAudioService audio,
            IGameObjectPool pool,
            ILocalizationService loc)
        {
            _session = session;
            _heroStats = heroStats;
            _haptics = haptics;
            _audio = audio;
            _pool = pool;
            _loc = loc;
        }

        protected override void OnBind()
        {
            View.AttackButton.OnClickAsObservable().Subscribe(_ =>
            {
                var dmg = _heroStats.AttackDamage;
                _session.History.Execute(new StrikeBossUndoableCommand(_session, dmg));
                _haptics.Play(HapticStyle.Light);
                _audio.PlaySfx("Audio/Sfx/hit", 0.6f, Random.Range(0.95f, 1.1f));
                SpawnFloatingDamage(dmg);
                View.UndoButton.interactable = _session.History.CanUndo;
            }).AddTo(Bindings);

            View.UndoButton.OnClickAsObservable().Subscribe(_ =>
            {
                _session.History.Undo();
                _audio.PlaySfx("Audio/Sfx/click", 0.5f);
                View.UndoButton.interactable = _session.History.CanUndo;
            }).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            var bossName = _loc.Get(_session.BossNameKey);
            View.HeaderText.text = $"LV.{_session.Level} · {bossName}";
            View.UndoButton.interactable = _session.History.CanUndo;

            var attackLabel = View.AttackButton.GetComponentInChildren<Text>();
            if (attackLabel != null) attackLabel.text = _loc.Get("gameplay.attack");
            var undoLabel = View.UndoButton.GetComponentInChildren<Text>();
            if (undoLabel != null) undoLabel.text = _loc.Get("gameplay.undo");

            _session.BossHp
                .Subscribe(hp => View.ProgressText.text = _loc.Format("gameplay.boss_hp", hp, _session.MaxBossHp))
                .AddTo(OpenBindings);

            _session.RemainingTime
                .Subscribe(t => View.TimerText.text = _loc.Format("gameplay.time_left", t))
                .AddTo(OpenBindings);

            return UniTask.CompletedTask;
        }

        private void SpawnFloatingDamage(int damage)
        {
            var parent = View.FloatingTextRoot != null ? View.FloatingTextRoot : View.transform;
            if (!_pool.TrySpawn(FloatingDamageLocation, Vector3.zero, Quaternion.identity, parent, out var go)) return;
            var fx = go.GetComponent<FloatingDamageText>();
            if (fx != null)
            {
                fx.Play(damage, new Vector2(Random.Range(-140f, 140f), 260f), _pool.Despawn);
            }
        }
    }
}
