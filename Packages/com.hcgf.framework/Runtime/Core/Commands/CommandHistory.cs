using System;
using System.Collections.Generic;

namespace HCGF.Core.Commands
{
    /// <summary>
    /// Bounded undo/redo history for <see cref="IUndoableCommand"/> (merge, sort, puzzle, "undo last move" boosters).
    /// Typically created per level (Transient / scene scope) rather than globally.
    /// </summary>
    public sealed class CommandHistory
    {
        private readonly List<IUndoableCommand> _undo;
        private readonly Stack<IUndoableCommand> _redo;
        private readonly int _capacity;

        public CommandHistory() : this(64) { }

        public CommandHistory(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _undo = new List<IUndoableCommand>(capacity);
            _redo = new Stack<IUndoableCommand>(capacity);
        }

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        public int UndoCount => _undo.Count;

        public event Action Changed;

        public void Execute(IUndoableCommand command)
        {
            command.Execute();
            if (_undo.Count == _capacity) _undo.RemoveAt(0);
            _undo.Add(command);
            _redo.Clear();
            Changed?.Invoke();
        }

        public bool Undo()
        {
            if (_undo.Count == 0) return false;
            var last = _undo.Count - 1;
            var command = _undo[last];
            _undo.RemoveAt(last);
            command.Undo();
            _redo.Push(command);
            Changed?.Invoke();
            return true;
        }

        public bool Redo()
        {
            if (_redo.Count == 0) return false;
            var command = _redo.Pop();
            command.Execute();
            _undo.Add(command);
            Changed?.Invoke();
            return true;
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            Changed?.Invoke();
        }
    }
}
