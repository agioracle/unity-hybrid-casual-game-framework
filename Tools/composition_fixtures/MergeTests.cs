using System;
using HCGF.Core;
using HCGF.Core.Commands;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using HCGF.Save;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class MergeTests
    {
        [Serializable] public sealed class BoardData { public int[] cells = Array.Empty<int>(); }
        private sealed class Board : SaveableModel<BoardData>
        {
            public override string SaveKey => "merge.board";
            public int[] Resume() => (int[])Data.cells.Clone();
        }

        private sealed class MergePair : IUndoableCommand
        {
            private readonly int[] _cells;
            private readonly int _left;
            public MergePair(int[] cells, int left) { _cells = cells; _left = left; }
            public void Execute()
            {
                if (_cells[_left] == 0 || _cells[_left] != _cells[_left + 1]) throw new InvalidOperationException();
                _cells[_left]++;
                _cells[_left + 1] = 0;
            }
            public void Undo() => _cells[_left + 1] = --_cells[_left];
        }

        [Test]
        public void MergeUndoAndReloadOneCheckpoint()
        {
            var store = new CompositionStore();
            SaveService Open() => new SaveService(store, new JsonUtilitySerializer(), new EventBus(),
                new SaveSettings { autoSaveInterval = 0 }, store, new CompositionSession(false));
            var cells = new int[32 * 32];
            for (var i = 0; i < cells.Length; i++) cells[i] = 1;
            using (var save = Open())
            {
                var board = new Board();
                save.Register(board);
                save.LoadAll();
                var generation = save.CommittedSnapshot.generation;
                var history = new CommandHistory();
                for (var i = 0; i < cells.Length; i += 2) history.Execute(new MergePair(cells, i));
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(1, cells[1023]);
                Assert.IsTrue(history.Redo());
                Assert.AreEqual(0, cells[1023]);
                Assert.AreEqual(generation, save.CommittedSnapshot.generation);
                var checkpoint = save.BeginBatch();
                checkpoint.Edit(board).cells = cells;
                Assert.AreEqual(SaveCommitStatus.Committed, save.Commit(checkpoint).Status);
                Assert.AreEqual(generation + 1, save.CommittedSnapshot.generation);
            }
            using var reopened = Open();
            var restored = new Board();
            reopened.Register(restored);
            reopened.LoadAll();
            CollectionAssert.AreEqual(cells, restored.Resume());
        }
    }
}
