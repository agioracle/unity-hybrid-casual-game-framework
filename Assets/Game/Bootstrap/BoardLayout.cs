#if UNITY_EDITOR
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Bootstrap
{
    internal static partial class ProceduralViewPrefabs
    {
        public static GameObject BuildBoard(Font font, string title, int columns, int rows)
        {
            var root = CreateWindowRoot(title, new Color32(18, 27, 44, 255));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<Game.Features.Samples.SampleBoardView>();
            CreateLabel(content, title, 62, new Vector2(0, 625), font);
            view.Status = CreateLabel(content, "", 34, new Vector2(0, 515), font);
            view.Status.color = new Color32(150, 225, 211, 255);
            view.Cells = new Button[columns * rows];
            view.Labels = new Text[view.Cells.Length];
            var w = 756f / columns;
            var h = Mathf.Min(w, 760f / rows);
            for (var i = 0; i < view.Cells.Length; i++)
            {
                var point = new Vector2((i % columns + .5f - columns * .5f) * w, 40 + (rows * .5f - i / columns - .5f) * h);
                var cell = CreateButton(content, "", point, new Color32(38, 53, 78, 255), font, w - 12, h - 12);
                view.Cells[i] = cell;
                view.Labels[i] = cell.GetComponentInChildren<Text>();
                view.Labels[i].fontSize = rows == 1 ? 30 : 44;
            }
            view.Hint = CreateLabel(content, "", 28, new Vector2(0, -410), font);
            view.Actions = new Button[3];
            view.Captions = new Text[3];
            for (var i = 0; i < 3; i++)
            {
                var action = CreateButton(content, "", new Vector2((i - 1) * 264, -545),
                    i == 1 ? new Color32(16, 123, 111, 255) : new Color32(54, 83, 131, 255), font, 248);
                view.Actions[i] = action;
                view.Captions[i] = action.GetComponentInChildren<Text>();
                view.Captions[i].fontSize = 26;
            }
            return root;
        }
    }
}
#endif
