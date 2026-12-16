#if UNITY_EDITOR
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Bootstrap
{
    internal static partial class ProceduralViewPrefabs
    {
        public static GameObject BuildCounter(Font font)
        {
            var root = CreateWindowRoot("Counter", new Color(0.06f, 0.10f, 0.16f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<Game.Features.Counter.CounterView>();
            CreateLabel(content, "COUNTER", 32, new Vector2(0, 204), font);
            view.Count = CreateLabel(content, "0", 88, new Vector2(0, 52), font);
            view.Add = CreateButton(content, "+ 1", new Vector2(0, -130), new Color(0.1f, 0.54f, 0.46f), font, 360);
            return root;
        }
    }
}
#endif
