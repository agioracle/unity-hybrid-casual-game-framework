using System;
using HCGF.Core.Commands;

namespace Game.Features.Merge
{
    internal sealed class MergePair : IUndoableCommand
    {
        private readonly int[] _cells;
        private readonly int _left;
        public MergePair(int[] cells, int left) { _cells = cells; _left = left; }
        public void Execute()
        {
            if (_left < 0 || _left >= _cells.Length - 1 || _left % 32 == 31)
                throw new InvalidOperationException("A horizontal pair must stay in one row.");
            if (_cells[_left] == 0 || _cells[_left] != _cells[_left + 1]) throw new InvalidOperationException();
            _cells[_left]++;
            _cells[_left + 1] = 0;
        }
        public void Undo() => _cells[_left + 1] = --_cells[_left];
    }
}
