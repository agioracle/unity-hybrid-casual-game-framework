using Game.Features.Merge;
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

        [Test]
        public void UnequalPairCannotChangeBoardOrUndoHistory()
        {
            var cells = new[] { 1, 1, 2, 3 };
            var history = new CommandHistory();
            history.Execute(new MergePair(cells, 0));
            Assert.Throws<InvalidOperationException>(() => history.Execute(new MergePair(cells, 2)));
            CollectionAssert.AreEqual(new[] { 2, 0, 2, 3 }, cells);
            Assert.IsTrue(history.Undo());
            CollectionAssert.AreEqual(new[] { 1, 1, 2, 3 }, cells);
        }

        [Test]
        public void RowBoundaryIsNotAnAdjacentPair()
        {
            var cells = new int[32 * 32];
            cells[31] = cells[32] = 1;
            var history = new CommandHistory();
            Assert.Throws<InvalidOperationException>(() => history.Execute(new MergePair(cells, 31)));
            Assert.IsFalse(history.CanUndo);
            Assert.AreEqual(1, cells[31]);
            Assert.AreEqual(1, cells[32]);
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
