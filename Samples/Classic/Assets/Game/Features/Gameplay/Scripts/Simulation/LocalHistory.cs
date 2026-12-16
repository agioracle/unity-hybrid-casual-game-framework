using System;
using HCGF.Core.Commands;
using HCGF.Rewind;

namespace Game.Gameplay.Simulation
{
    /// <summary>Owns all command writes for one level. Shared frames include every affected command field.</summary>
    public sealed class LocalHistory<T> where T : unmanaged
    {
        private readonly CommandHistory _commands;
        private readonly RewindTimeline<T> _time;
        private readonly Func<T> _capture;
        private readonly Action<T> _restore;
        private readonly bool _shared;
        private bool _locked;
        private bool _sealed;

        public bool Previewing => _time.IsPreviewing;
        public bool CanAct => !_sealed && !_locked && !Previewing;
        public int Offset => _time.Offset;

        public LocalHistory(CommandHistory commands, int capacity, Func<T> capture, Action<T> restore, bool shared)
        {
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
            _restore = restore ?? throw new ArgumentNullException(nameof(restore));
            _time = new RewindTimeline<T>(capacity);
            _shared = shared;
            _time.Reset(_capture());
        }

        public void Record()
        {
            if (CanAct) _time.Record(_capture());
        }

        public bool Begin() => CanAct && _time.Begin();
        // A restore callback may query the preview, but cannot redirect the pending commit.
        public T Seek(int offset) => _time.Seek(_locked ? Offset : offset);
        public void Cancel() { if (!_locked) _time.Cancel(); }

        public bool Commit()
        {
            if (_locked || !Previewing) return false;
            if (Offset == 0)
            {
                Cancel();
                return false;
            }
            // Fail closed on partial restore or a throwing Changed observer. Rebuild the level before reuse.
            _locked = true;
            var target = _time.Seek(Offset);
            _restore(target);
            if (!_time.Commit(out _))
                throw new InvalidOperationException("Lost the selected frame during restore.");
            if (_shared) _commands.Clear();
            _locked = false;
            return true;
        }

        public bool Execute(IUndoableCommand command)
        {
            if (!CanAct) return false;
            _locked = true;
            _commands.Execute(command);
            _locked = false;
            return true;
        }

        public bool Undo() => Change(false);
        public bool Redo() => Change(true);

        private bool Change(bool redo)
        {
            if (!CanAct) return false;
            _locked = true;
            bool changed = redo ? _commands.Redo() : _commands.Undo();
            if (changed && _shared) _time.Reset(_capture());
            _locked = false;
            return changed;
        }

        public void Seal()
        {
            _sealed = true;
            Cancel();
        }
    }
}
