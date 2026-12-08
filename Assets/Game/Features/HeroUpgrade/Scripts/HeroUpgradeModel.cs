using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using Game.Core;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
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
        public override SaveResetPolicy ResetPolicy => SaveResetPolicy.ResetProgress;
        public ReadOnlyReactiveProperty<int> PowerLevel => _powerLevel;
        public int AttackDamage => 8 + Data.powerLevel * 4;
        public long UpgradeCost => 40L * Data.powerLevel;
        public long BreakthroughCoinCost => 60L * Data.powerLevel;
        public long BreakthroughGemCost => 3L;

        internal bool PrepareUpgrade(SaveBatch batch, IEconomyService economy, bool breakthrough)
        {
            var data = batch.Edit(this);
            var next = checked(data.powerLevel + (breakthrough ? 2 : 1));
            var costs = breakthrough ? new[] { new ItemStack(ItemIds.Coin, 60L * data.powerLevel), new ItemStack(ItemIds.Gem, 3) }
                : new[] { new ItemStack(ItemIds.Coin, 40L * data.powerLevel) };
            if (!economy.PrepareSpend(batch, costs, breakthrough ? "hero_breakthrough" : "hero_power")) return false;
            data.powerLevel = next; return true;
        }
        protected override void Validate(HeroUpgradeDto data)
        {
            if (data.powerLevel < 1 || data.powerLevel > (int.MaxValue - 8) / 4) throw new InvalidOperationException("Invalid hero power level.");
        }
        protected override void OnLoaded() => _powerLevel.Value = Data.powerLevel;
        public void Dispose() => _powerLevel.Dispose();
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class HeroUpgradeService : IHeroUpgradeService
    {
        private readonly HeroUpgradeModel _model;
        private readonly IEconomyService _economy;
        private readonly ISaveService _save;
        private readonly IQuestService _quests;

        [UnityEngine.Scripting.Preserve]
        public HeroUpgradeService(HeroUpgradeModel model, IEconomyService economy, ISaveService save, IQuestService quests = null)
        {
            _model = model;
            _economy = economy; _save = save; _quests = quests;
        }

        public ReadOnlyReactiveProperty<int> PowerLevel => _model.PowerLevel;
        public int AttackDamage => _model.AttackDamage;
        public long UpgradeCost => _model.UpgradeCost;
        public long BreakthroughCoinCost => _model.BreakthroughCoinCost;
        public long BreakthroughGemCost => _model.BreakthroughGemCost;
        private OperationResult Execute(bool breakthrough, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new OperationResult(OperationStatus.Cancelled);
            if (!_save.IsLoaded || _save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable, "save_not_ready");
            var batch = _save.BeginBatch();
            if (!_model.PrepareUpgrade(batch, _economy, breakthrough)) return new OperationResult(OperationStatus.Rejected, "insufficient_balance");
            var spent = breakthrough ? _model.BreakthroughCoinCost : _model.UpgradeCost;
            _quests?.PrepareAdvance(batch, "spend_coins", (int)Math.Min(int.MaxValue, spent));
            return _save.Commit(batch).ToOperationResult();
        }
        public UniTask<OperationResult> UpgradeAsync(CancellationToken ct = default) => UniTask.FromResult(Execute(false, ct));
        public UniTask<OperationResult> BreakthroughAsync(CancellationToken ct = default) => UniTask.FromResult(Execute(true, ct));
        public bool TryUpgrade() => LocalResult(Execute(false, default));
        public bool TryBreakthrough() => LocalResult(Execute(true, default));
        private static bool LocalResult(OperationResult result)
        {
            if (result.Status == OperationStatus.PendingRecovery) throw new InvalidOperationException("Upgrade pending recovery: " + result.Receipt);
            return result.Succeeded;
        }
    }
}
