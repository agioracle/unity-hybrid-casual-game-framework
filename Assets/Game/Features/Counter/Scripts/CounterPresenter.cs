#if UNITY_EDITOR
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Save;
using HCGF.UI;
using R3;

namespace Game.Features.Counter
{
    public sealed class CounterPresenter : Presenter<CounterView>
    {
        private readonly CounterModel _model;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public CounterPresenter(CounterModel model, ISaveService save)
        {
            _model = model;
            _save = save;
        }

        protected override void OnBind()
        {
            View.Add.OnClickAsObservable().Subscribe(_ =>
            {
                if (!_save.RecoveryRequired) _model.Increment();
            }).AddTo(Bindings);
        }

        protected override UniTask OnOpenAsync(CancellationToken cancellationToken)
        {
            _model.Count.Subscribe(n => View.Count.text = n.ToString()).AddTo(OpenBindings);
            return UniTask.CompletedTask;
        }
    }
}
#endif
