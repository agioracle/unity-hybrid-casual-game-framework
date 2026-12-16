#if UNITY_EDITOR
using HCGF.Save;
using R3;

namespace Game.Features.Counter
{
    [System.Serializable]
    public sealed class CounterData { public int count; }

    public sealed class CounterModel : SaveableModel<CounterData>, System.IDisposable
    {
        private readonly ReactiveProperty<int> _count = new ReactiveProperty<int>();
        public override string SaveKey => "counter.clicks";
        public ReadOnlyReactiveProperty<int> Count => _count;
        internal void Increment() => Mutate(data => data.count = checked(data.count + 1));
        protected override void OnLoaded() => _count.Value = Data.count;
        public void Dispose() => _count.Dispose();
    }
}
#endif
