using System;

namespace HCGF.Rewind
{
    /// <summary>Fixed-step history. Offset zero is the latest recorded frame. Only Commit discards the future.</summary>
    public sealed class RewindTimeline<TFrame> where TFrame : unmanaged
    {
        private readonly TFrame[] _frames;
        private int _latest;
        public int Capacity => _frames.Length;
        public int Count { get; private set; }
        public bool IsPreviewing { get; private set; }
        public int Offset { get; private set; }
        public long Branch { get; private set; }

        public RewindTimeline(int capacity)
        {
            if (capacity < 2) throw new ArgumentOutOfRangeException(nameof(capacity));
            _frames = new TFrame[capacity];
        }

        public void Reset(in TFrame initial)
        {
            IsPreviewing = false;
            _latest = Offset = 0;
            Count = 1;
            _frames[0] = initial;
            Branch++;
        }

        public void Record(in TFrame frame)
        {
            if (IsPreviewing) throw new InvalidOperationException("Finish the preview before recording.");
            if (++_latest == Capacity) _latest = 0;
            _frames[_latest] = frame;
            if (Count < Capacity) Count++;
        }

        public bool Begin()
        {
            if (IsPreviewing || Count < 2) return false;
            IsPreviewing = true;
            return true;
        }

        private int Index => _latest >= Offset ? _latest - Offset : Capacity - (Offset - _latest);

        public TFrame Seek(int stepsBack)
        {
            if (!IsPreviewing) throw new InvalidOperationException("Begin a preview first.");
            if (stepsBack < 0) throw new ArgumentOutOfRangeException(nameof(stepsBack));
            Offset = Math.Min(stepsBack, Count - 1);
            return _frames[Index];
        }

        public void Cancel()
        {
            IsPreviewing = false;
            Offset = 0;
        }

        public bool Commit(out TFrame frame)
        {
            if (!IsPreviewing || Offset == 0)
            {
                Cancel();
                frame = default;
                return false;
            }
            _latest = Index;
            frame = _frames[_latest];
            Count -= Offset;
            Branch++;
            Cancel();
            return true;
        }
    }
}
