#if UNITY_EDITOR
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Commands;
using HCGF.Save;
using HCGF.UI;
using R3;
using UnityEngine;

namespace Game.Features.Samples
{
    [Serializable]
    public sealed class MergeData
    {
        public int[] cells = { 2, 2, 4, 4, 2, 2, 4, 4, 2, 2, 4, 4, 2, 2, 4, 4 };
        public int moves;
    }

    public sealed class MergeBoard : SaveableModel<MergeData>
    {
        private readonly CommandHistory _history = new CommandHistory(16);
        public override string SaveKey => "merge.board";
        public override SaveResetPolicy ResetPolicy => SaveResetPolicy.ResetProgress;
        public int this[int i] => Data.cells[i];
        public int Moves => Data.moves;
        public int Goal { get; private set; } = 32;
        public void SetGoal(int goal)
        {
            if (goal != 16 && goal != 32) throw new ArgumentOutOfRangeException(nameof(goal));
            Goal = goal;
        }
        public bool Solved => Array.IndexOf(Data.cells, 32) >= 0 ||
            (Goal == 16 && Array.IndexOf(Data.cells, 16) >= 0);
        public bool CanUndo => CanMutate && _history.CanUndo;
        public bool CanRedo => CanMutate && _history.CanRedo;

        protected override void Validate(MergeData data)
        {
            if (data.cells == null || data.cells.Length != 16 || data.moves < 0 || data.moves > 15)
                throw new InvalidOperationException("Invalid merge checkpoint.");
            var total = 0;
            foreach (var cell in data.cells)
            {
                if (cell < 0 || cell > 32 || (cell & (cell - 1)) != 0) throw new InvalidOperationException("Invalid tile.");
                total += cell;
            }
            if (total != 48) throw new InvalidOperationException("Invalid tile total.");
        }

        protected override void OnLoaded()
        {
            // Local moves publish dirty DTOs. A clean install is a replacement checkpoint.
            if (!IsDirty) _history.Clear();
        }

        public bool Merge(int from, int to)
        {
            if (!CanMutate || Solved || from == to || (uint)from >= 16 || (uint)to >= 16 ||
                (from / 4 != to / 4 && from % 4 != to % 4) || this[from] == 0 || this[from] != this[to]) return false;
            _history.Execute(new Pair(this, from, to));
            return true;
        }

        public void Undo() { if (CanUndo) _history.Undo(); }
        public void Redo() { if (CanRedo) _history.Redo(); }
        public void Restart()
        {
            if (!CanMutate) return;
            Mutate(data => { data.cells = new MergeData().cells; data.moves = 0; });
            _history.Clear();
        }

        private sealed class Pair : IUndoableCommand
        {
            private readonly MergeBoard _board;
            private readonly int _from, _to, _value;
            internal Pair(MergeBoard board, int from, int to)
            { _board = board; _from = from; _to = to; _value = board[from]; }
            public void Execute() => _board.Mutate(data =>
            {
                data.cells[_from] = 0;
                data.cells[_to] = _value * 2;
                data.moves++;
            });
            public void Undo() => _board.Mutate(data =>
            {
                data.cells[_from] = data.cells[_to] = _value;
                data.moves--;
            });
        }
    }

    public sealed class MergePresenter : Presenter<SampleBoardView>
    {
        private readonly MergeBoard _board;
        private int _selected;
        [UnityEngine.Scripting.Preserve]
        public MergePresenter(MergeBoard board) => _board = board;

        protected override void OnBind()
        {
            for (var i = 0; i < View.Cells.Length; i++)
            {
                var cell = i;
                View.Cells[i].OnClickAsObservable().Subscribe(_ => Select(cell)).AddTo(Bindings);
            }
            View.Actions[0].OnClickAsObservable().Subscribe(_ => { _board.Undo(); Clear(); }).AddTo(Bindings);
            View.Actions[1].OnClickAsObservable().Subscribe(_ => { _board.Restart(); Clear(); }).AddTo(Bindings);
            View.Actions[2].OnClickAsObservable().Subscribe(_ => { _board.Redo(); Clear(); }).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken ct) { Clear(); return UniTask.CompletedTask; }
        private void Clear() { _selected = -1; Render(); }
        private void Select(int cell)
        {
            if (_selected == cell || (_selected >= 0 && _board.Merge(_selected, cell))) Clear();
            else { _selected = cell; Render(); }
        }
        private void Render()
        {
            View.Status.text = _board.Solved ? "Orchard complete!" : $"Reach {_board.Goal}   /   {_board.Moves} moves";
            View.Hint.text = "Join matching tiles in the same row or column.";
            for (var i = 0; i < 16; i++)
            {
                var value = _board[i];
                View.Cells[i].interactable = !_board.Solved && value > 0;
                var color = value == 0 ? (Color)new Color32(30, 41, 61, 255) :
                    Color.Lerp(new Color32(30, 105, 120, 255), new Color32(165, 75, 39, 255), Mathf.Log(value, 2) / 5);
                View.SetCell(i, value == 0 ? "" : value.ToString(), i == _selected ? (Color)new Color32(199, 125, 32, 255) : color);
            }
            View.SetAction(0, "Undo", _board.CanUndo);
            View.SetAction(1, "Restart", true);
            View.SetAction(2, "Redo", _board.CanRedo);
        }
    }
}
#endif
