#if UNITY_EDITOR
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Save;
using HCGF.Template.Monetization;
using HCGF.UI;
using R3;
using UnityEngine;

namespace Game.Features.Samples
{
    [Serializable]
    public sealed class RelayData
    {
        public string runId;
        public int checkpoint;
        public bool crashed;
        public bool revived;
    }

    public sealed class RelayRun : SaveableModel<RelayData>
    {
        public const int Finish = 25;
        public override string SaveKey => "relay.run";
        public override SaveResetPolicy ResetPolicy => SaveResetPolicy.ResetProgress;
        public bool Crashed => Data.crashed;
        public bool Revived => Data.revived;
        public int Checkpoint => Data.checkpoint;
        public string Id => Data.runId;
        public int Position { get; private set; }
        public int Lane { get; private set; } = 1;
        public bool Running { get; private set; }
        private static readonly int[] Hazards = { 0, 2, 1, 0, 1, 2, 0, 1, 2, 1, 0, 2, 2 };
        public static int Obstacle(int row) => Hazards[(row - 1) % Hazards.Length];

        protected override void Validate(RelayData data)
        {
            if (data.checkpoint < 0 || data.checkpoint > Finish || data.checkpoint % 5 != 0 ||
                (data.crashed && data.checkpoint == Finish) ||
                ((data.crashed || data.revived || data.checkpoint != 0) && !Guid.TryParseExact(data.runId, "N", out _)))
                throw new InvalidOperationException("Invalid relay checkpoint.");
        }

        protected override void OnLoaded()
        {
            Position = Checkpoint;
            Running = false;
            Lane = 1;
        }

        public void Abandon()
        {
            if (!CanMutate || !Crashed) return;
            Mutate(data =>
            {
                data.runId = Guid.NewGuid().ToString("N");
                data.checkpoint = 0;
                data.crashed = data.revived = false;
            });
        }

        public void Toggle()
        {
            if (!CanMutate || (Crashed && !Revived)) return;
            if (string.IsNullOrEmpty(Id) || Crashed || Checkpoint == Finish)
                Mutate(data =>
                {
                    data.runId = Guid.NewGuid().ToString("N");
                    data.checkpoint = 0;
                    data.crashed = data.revived = false;
                });
            Running = !Running;
        }

        public void Switch(int lane) { if ((uint)lane < 3 && !Crashed) Lane = lane; }

        public void Step()
        {
            if (!Running || !CanMutate) return;
            if (Obstacle(Position + 1) == Lane)
            {
                Mutate(data => data.crashed = true);
                return;
            }
            Position++;
            if (Position % 5 != 0) return;
            var lane = Lane;
            var row = Position;
            Mutate(data => data.checkpoint = row);
            Lane = lane;
            Running = row < Finish;
        }

        public UniTask<OperationResult> ReviveAsync(IMonetizationService ads, CancellationToken ct)
        {
            if (!CanMutate || !Crashed || Revived) return UniTask.FromResult(new OperationResult(OperationStatus.Rejected));
            var id = Id;
            return ads.ShowRewardedAsync("relay_revive", "relay:" + id, batch =>
            {
                var data = batch.Edit(this);
                if (data.runId != id || !data.crashed || data.revived) return false;
                data.revived = true;
                data.crashed = false;
                return true;
            }, ct);
        }
    }

    public sealed class RelayPresenter : Presenter<SampleBoardView>
    {
        private readonly RelayRun _run;
        private readonly IMonetizationService _ads;
        private bool _waiting;
        private string _message;
        [UnityEngine.Scripting.Preserve]
        public RelayPresenter(RelayRun run, IMonetizationService ads) { _run = run; _ads = ads; }

        protected override void OnBind()
        {
            for (var i = 0; i < View.Cells.Length; i++)
            {
                var lane = i % 3;
                View.Cells[i].OnClickAsObservable().Subscribe(_ => Move(lane)).AddTo(Bindings);
            }
            View.Actions[0].OnClickAsObservable().Subscribe(_ =>
            {
                if (_waiting) return;
                if (!_run.Crashed) { Move(_run.Lane - 1); return; }
                _run.Abandon();
                _message = null;
                Render();
            }).AddTo(Bindings);
            View.Actions[1].OnClickAsObservable().Subscribe(_ => PlayAsync().Forget()).AddTo(Bindings);
            View.Actions[2].OnClickAsObservable().Subscribe(_ => Move(_run.Lane + 1)).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken ct)
        {
            Render();
            TickAsync(OpenToken).Forget();
            return UniTask.CompletedTask;
        }
        private void Move(int lane) { _run.Switch(lane); Render(); }
        private async UniTask TickAsync(CancellationToken ct)
        {
            while (!await UniTask.Delay(650, cancellationToken: ct).SuppressCancellationThrow())
            {
                if (_run.Running) { _run.Step(); Render(); }
                else if (!_waiting && _message != null && !_run.Crashed) { _message = null; Render(); }
            }
        }
        private async UniTask PlayAsync()
        {
            if (_waiting) return;
            _message = null;
            if (!_run.Crashed || _run.Revived) { _run.Toggle(); Render(); return; }
            var token = OpenToken;
            _waiting = true;
            Render();
            try
            {
                var result = await _run.ReviveAsync(_ads, token);
                if (token.IsCancellationRequested) return;
                if (!result.Succeeded)
                    _message = result.Status == OperationStatus.PendingRecovery ? "Saving revive…" : "Revive unavailable";
            }
            finally
            {
                _waiting = false;
                if (!token.IsCancellationRequested) Render();
            }
        }
        private void Render()
        {
            var won = _run.Position == RelayRun.Finish;
            View.Status.text = won ? "Finish line!" : _run.Crashed ? $"Stopped at gate {_run.Checkpoint}" : $"Distance  {_run.Position} / {RelayRun.Finish}";
            View.Hint.text = _message ?? (_run.Revived ? "Revive used. Reach the finish." : "Dodge the red tiles. Checkpoints every 5 rows.");
            for (var i = 0; i < View.Cells.Length; i++)
            {
                var row = 5 - i / 3;
                var lane = i % 3;
                var player = row == 0 && lane == _run.Lane;
                var hazard = row > 0 && row + _run.Position <= RelayRun.Finish && lane == RelayRun.Obstacle(_run.Position + row);
                View.SetCell(i, player ? "YOU" : hazard ? "X" : "", player ? new Color32(15, 136, 124, 255) :
                    hazard ? new Color32(180, 57, 58, 255) : new Color32(37, 51, 76, 255));
            }
            View.SetAction(0, _run.Crashed ? "Restart" : "Left", !_waiting && (_run.Crashed || _run.Lane > 0));
            View.SetAction(1, _waiting ? "Wait…" : _run.Crashed ? _run.Revived ? "New run" : "Ad · Revive" :
                won ? "New run" : _run.Running ? "Pause" : "Run", !_waiting);
            View.SetAction(2, "Right", !_run.Crashed && _run.Lane < 2);
        }
    }
}
#endif
