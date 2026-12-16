using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Bootstrap
{
    internal static partial class ProceduralViewPrefabs
    {
        private static GameObject CreateWindowRoot(string name, Color bgColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = bgColor;
            return go;
        }

        private static Text CreateLabel(Transform parent, string content, int fontSize, Vector2 anchoredPos, Font font)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(920, 90);
            rect.anchoredPosition = anchoredPos;

            var txt = go.GetComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.color = Color.white;
            txt.text = content;
            return txt;
        }

        private static Button CreateButton(Transform parent, string label, Vector2 anchoredPos, Color color, Font font, float width = 760f, float height = 104f)
        {
            var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = anchoredPos;
            var button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            button.image.color = color;

            var txt = CreateLabel(go.transform, label, 28, Vector2.zero, font);
            txt.rectTransform.sizeDelta = rect.sizeDelta;
            return button;
        }
    }
}
