#if UNITY_EDITOR
using HCGF.UI;
using UnityEngine.UI;

namespace Game.Features.Counter
{
    public sealed class CounterView : ViewBase
    {
        public Text Count;
        public Button Add;
    }
}
#endif
