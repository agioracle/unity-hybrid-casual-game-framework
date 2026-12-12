#if UNITY_EDITOR
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using HCGF.UI;
using R3;
using UnityEngine;

namespace Game.Features.Samples
{
    [Serializable]
    public sealed class MillData
    {
        public long harvestedAt;
        public int level = 1;
        public long bags;
        public long lastYield;
        public string series;
    }

    public sealed class MillModel : SaveableModel<MillData>
    {
        public override string SaveKey => "mill.production";
        public long HarvestedAt => Data.harvestedAt;
        public int Level => Data.level;
        public long LastYield => Data.lastYield;
        public string BonusId => "mill:" + Data.series + "/" + Data.bags.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public void Start(long now)
        {
            if (HarvestedAt > 0) return;
            Mutate(data => { data.harvestedAt = now; data.series = Guid.NewGuid().ToString("N"); });
        }
        protected override void Validate(MillData data)
        {
            if (data.level < 1 || data.level > 10 || data.harvestedAt < 0 || data.bags < 0 || data.lastYield < 0 ||
                (data.harvestedAt > 0 && !Guid.TryParseExact(data.series, "N", out _)))
                throw new InvalidOperationException("Invalid mill data.");
        }
    }

    public sealed class MillService
    {
        private const long OfflineSeconds = 8 * 3600;
        private const string Flour = "flour";
        private readonly MillModel _mill;
        private readonly ISaveService _save;
        private readonly ITimeService _clock;
        private readonly InventoryModel _inventory;
        private readonly IEconomyService _economy;
        private readonly IMonetizationService _ads;

        [UnityEngine.Scripting.Preserve]
        public MillService(MillModel mill, ISaveService save, ITimeService clock, InventoryModel inventory,
            IEconomyService economy, IMonetizationService ads)
        { _mill = mill; _save = save; _clock = clock; _inventory = inventory; _economy = economy; _ads = ads; }

        public void Start() => _mill.Start(_clock.UtcNowSeconds);
        public long Balance => _inventory.Get(Flour);
        public long Cost => 10L * _mill.Level * _mill.Level;
        public long Available => YieldAt(_clock.UtcNowSeconds);
        private long YieldAt(long now) => _mill.HarvestedAt == 0 ? 0 :
            Math.Min(OfflineSeconds, Math.Max(0, now - _mill.HarvestedAt)) * _mill.Level;

        public OperationResult Harvest(bool upgrade)
        {
            if (_save.RecoveryRequired) return new OperationResult(OperationStatus.Unavailable);
            var now = _clock.UtcNowSeconds;
            var amount = YieldAt(now);
            if ((!upgrade && amount == 0) || (upgrade && _mill.Level == 10)) return new OperationResult(OperationStatus.Rejected);
            var batch = _save.BeginBatch();
            var draft = batch.Edit(_mill);
            // Settle all elapsed production at the old rate, even when buying an upgrade.
            if (amount > 0)
            {
                draft.harvestedAt = now;
                draft.bags = checked(draft.bags + 1);
                draft.lastYield = amount;
                _economy.PrepareGrant(batch, new[] { new ItemStack(Flour, amount) }, "mill");
            }
            if (upgrade)
            {
                if (!_economy.PrepareSpend(batch, new[] { new ItemStack(Flour, Cost) }, "mill_upgrade"))
                    return new OperationResult(OperationStatus.Rejected, "insufficient_flour");
                draft.level++;
            }
            return _save.Commit(batch).ToOperationResult();
        }

        public UniTask<OperationResult> DoubleAsync(CancellationToken ct)
        {
            var id = _mill.BonusId;
            var amount = _mill.LastYield;
            if (amount == 0 || _save.RecoveryRequired) return UniTask.FromResult(new OperationResult(OperationStatus.Unavailable));
            return _ads.ShowRewardedAsync("mill_double", id, batch =>
            {
                if (id == _mill.BonusId) batch.Edit(_mill).lastYield = 0;
                _economy.PrepareGrant(batch, new[] { new ItemStack(Flour, amount) }, "mill_bonus");
                return true;
            }, ct);
        }
    }

    public sealed class MillPresenter : Presenter<SampleBoardView>
    {
        private readonly MillModel _model;
        private readonly MillService _mill;
        private bool _busy;
        private string _message;
        private long _pendingRevision;
        [UnityEngine.Scripting.Preserve]
        public MillPresenter(MillModel model, MillService mill) { _model = model; _mill = mill; }

        protected override void OnBind()
        {
            View.Actions[0].OnClickAsObservable().Subscribe(_ => Harvest(false)).AddTo(Bindings);
            View.Actions[1].OnClickAsObservable().Subscribe(_ => Harvest(true)).AddTo(Bindings);
            View.Actions[2].OnClickAsObservable().Subscribe(_ => DoubleAsync().Forget()).AddTo(Bindings);
        }
        protected override UniTask OnOpenAsync(CancellationToken ct)
        {
            _mill.Start();
            RefreshAsync(OpenToken).Forget();
            return UniTask.CompletedTask;
        }
        private async UniTask RefreshAsync(CancellationToken ct)
        {
            do { Render(); }
            while (!await UniTask.Delay(1000, cancellationToken: ct).SuppressCancellationThrow());
        }
        private void Harvest(bool upgrade)
        {
            if (!_busy) Display(_mill.Harvest(upgrade));
        }
        private async UniTask DoubleAsync()
        {
            if (_busy) return;
            var token = OpenToken;
            _busy = true;
            Render();
            OperationResult result;
            try { result = await _mill.DoubleAsync(token); }
            finally { _busy = false; }
            if (!token.IsCancellationRequested) Display(result);
        }
        private void Display(OperationResult result)
        {
            _pendingRevision = _model.Revision;
            _message = result.Succeeded ? null : result.Status == OperationStatus.PendingRecovery ? "Saving…" : "Try again";
            Render();
        }
        private void Render()
        {
            if (_model.Revision != _pendingRevision) _message = null;
            var ready = _mill.Available;
            var max = _model.Level == 10;
            View.Status.text = max ? "Mill fully upgraded" : $"Next upgrade   /   {_mill.Cost} flour";
            View.SetCell(0, $"Flour\n{_mill.Balance}", new Color32(45, 92, 145, 255));
            View.SetCell(1, $"Ready\n{ready}", new Color32(11, 116, 97, 255));
            View.SetCell(2, $"Per second\n{_model.Level}", new Color32(149, 81, 36, 255));
            View.Hint.text = _message ?? "Stores 8 hours of flour. Double your latest harvest.";
            View.SetAction(0, "Harvest", !_busy && ready > 0);
            View.SetAction(1, "Upgrade", !_busy && !max && _mill.Balance + ready >= _mill.Cost);
            View.SetAction(2, "Ad · Double", !_busy && _model.LastYield > 0);
        }
    }
}
#endif
