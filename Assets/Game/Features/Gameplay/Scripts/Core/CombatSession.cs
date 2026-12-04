using System;
using Game.Core.Configs;
using HCGF.Core.Commands;
using R3;
using UnityEngine;

namespace Game.Gameplay
{
    /// <summary>Core combat session state driven by <see cref="LevelConfigEntry"/>, pause state, skill cooldown, and undoable action history.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class CombatSession
    {
        public const float PowerSkillCooldownSeconds = 5f;
        public const int PowerSkillDamageMultiplier = 3;

        public readonly ReactiveProperty<int> BossHp = new ReactiveProperty<int>(100);
        public readonly ReactiveProperty<float> RemainingTime = new ReactiveProperty<float>(15f);
        public readonly ReactiveProperty<bool> IsPaused = new ReactiveProperty<bool>(false);
        public readonly ReactiveProperty<float> SkillCooldownRemaining = new ReactiveProperty<float>(0f);

        public int MaxBossHp { get; private set; } = 100;
        public int Level { get; private set; } = 1;
        public string BossNameKey { get; private set; } = "boss.slime";
        public long RewardCoins { get; private set; } = 50;
        public CommandHistory History { get; } = new CommandHistory(32);

        private LevelConfigEntry _lastConfig;

        public void StartLevel(int level)
        {
            StartLevel(new LevelConfigEntry
            {
                level = level,
                bossNameKey = "boss.slime",
                bossHp = 60 + level * 25,
                timeLimitSeconds = 15f,
                rewardCoins = 35L + level * 15L,
            });
        }

        public void StartLevel(LevelConfigEntry config)
        {
            _lastConfig = config;
            Level = config.level;
            BossNameKey = string.IsNullOrEmpty(config.bossNameKey) ? "boss.slime" : config.bossNameKey;
            MaxBossHp = Mathf.Max(1, config.bossHp);
            RewardCoins = Math.Max(0L, config.rewardCoins);
            BossHp.Value = MaxBossHp;
            RemainingTime.Value = Mathf.Max(1f, config.timeLimitSeconds);
            IsPaused.Value = false;
            SkillCooldownRemaining.Value = 0f;
            History.Clear();
        }

        public void RestartCurrentLevel()
        {
            if (_lastConfig != null) StartLevel(_lastConfig);
            else StartLevel(Level);
        }

        public void SetPaused(bool paused) => IsPaused.Value = paused;
        public void StartSkillCooldown() => SkillCooldownRemaining.Value = PowerSkillCooldownSeconds;
        public void TickSkillCooldown(float deltaSeconds)
        {
            if (IsPaused.CurrentValue || SkillCooldownRemaining.CurrentValue <= 0f) return;
            SkillCooldownRemaining.Value = Mathf.Max(0f, SkillCooldownRemaining.CurrentValue - deltaSeconds);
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
}
