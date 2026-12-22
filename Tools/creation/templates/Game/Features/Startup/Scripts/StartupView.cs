using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Startup
{
    public sealed class StartupView : ViewBase
    {
        [SerializeField] private Text label;

        public void ShowMessage(string message) => label.text = message;

        public static GameObject Create(Font font)
        {
            var root = new GameObject("Startup", typeof(RectTransform), typeof(Canvas),
                typeof(GraphicRaycaster), typeof(CanvasGroup), typeof(Image));
            root.SetActive(false);
            var rect = (RectTransform)root.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            root.GetComponent<Image>().color = new Color32(18, 27, 44, 255);
            var view = root.AddComponent<StartupView>();
            var safe = UIRoot.CreateSafeAreaContainer(root.transform);
            var label = new GameObject("Status", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(safe, false);
            label.rectTransform.anchorMin = new Vector2(.05f, .1f);
            label.rectTransform.anchorMax = new Vector2(.95f, .9f);
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.alignment = TextAnchor.MiddleCenter;
            label.font = font;
            label.fontSize = 44;
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = 44;
            label.supportRichText = false;
            view.label = label;
            return root;
        }
    }

    public sealed class StartupPresenter : Presenter<StartupView, string>
    {
        [UnityEngine.Scripting.Preserve]
        public StartupPresenter() { }

        protected override UniTask OnOpenAsync(string message, CancellationToken ct)
        {
            View.ShowMessage(message);
            return UniTask.CompletedTask;
        }
    }
}
