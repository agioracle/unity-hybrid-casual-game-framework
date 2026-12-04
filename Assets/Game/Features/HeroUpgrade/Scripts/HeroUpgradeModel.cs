using System;
using Game.Core;
using HCGF.Save;
using HCGF.Template.Economy;
using R3;
using UnityEngine;

namespace Game.Features.HeroUpgrade
{
    [Serializable]
    public sealed class HeroUpgradeDto
    {
        public int powerLevel = 1;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class HeroUpgradeModel : SaveableModel<HeroUpgradeDto>, IHeroCombatStats, IDisposable
    {
        private readonly ReactiveProperty<int> _powerLevel = new ReactiveProperty<int>(1);

        public override string SaveKey => "game.hero_upgrades";
        public ReadOnlyReactiveProperty<int> PowerLevel => _powerLevel;
        public int AttackDamage => 8 + _powerLevel.CurrentValue * 4;
        public long UpgradeCost => 40L * _powerLevel.CurrentValue;
        public long BreakthroughCoinCost => 60L * _powerLevel.CurrentValue;
        public long BreakthroughGemCost => 3L;

        /// <summary>Direct domain method: F12 jumps straight here with zero generic CommandBus overhead.</summary>
        public bool TryUpgrade(IEconomyService economy)
        {
            if (!economy.TrySpend(ItemIds.Coin, UpgradeCost, "hero_power")) return false;
            _powerLevel.Value++;
            MarkDirty();
            return true;
        }

        /// <summary>Atomic multi-currency breakthrough demonstrating <see cref="IEconomyService.TrySpendBundle"/>.</summary>
        public bool TryBreakthrough(IEconomyService economy)
        {
            var costs = new[]
            {
                new ItemStack(ItemIds.Coin, BreakthroughCoinCost),
                new ItemStack(ItemIds.Gem, BreakthroughGemCost),
            };
            if (!economy.TrySpendBundle(costs, "hero_breakthrough")) return false;
            _powerLevel.Value += 2;
            MarkDirty();
            return true;
        }

        protected override void OnLoaded() => _powerLevel.Value = Mathf.Max(1, Data.powerLevel);
        protected override void OnBeforeSave() => Data.powerLevel = _powerLevel.CurrentValue;
        public void Dispose() => _powerLevel.Dispose();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class HeroUpgradeService : IHeroUpgradeService
    {
        private readonly HeroUpgradeModel _model;
        private readonly IEconomyService _economy;

        [UnityEngine.Scripting.Preserve]
        public HeroUpgradeService(HeroUpgradeModel model, IEconomyService economy)
        {
            _model = model;
            _economy = economy;
        }

        public ReadOnlyReactiveProperty<int> PowerLevel => _model.PowerLevel;
        public int AttackDamage => _model.AttackDamage;
        public long UpgradeCost => _model.UpgradeCost;
        public long BreakthroughCoinCost => _model.BreakthroughCoinCost;
        public long BreakthroughGemCost => _model.BreakthroughGemCost;
        public bool TryUpgrade() => _model.TryUpgrade(_economy);
        public bool TryBreakthrough() => _model.TryBreakthrough(_economy);
    }
}
