#if UNITY_EDITOR
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Features.Samples
{
    public sealed class SampleBoardView : ViewBase
    {
        public Text Status;
        public Text Hint;
        public Button[] Cells;
        public Text[] Labels;
        public Button[] Actions;
        public Text[] Captions;

        public void SetCell(int index, string text, Color color)
        {
            Labels[index].text = text;
            Cells[index].image.color = color;
        }

        public void SetAction(int index, string caption, bool enabled)
        {
            Captions[index].text = caption;
            Actions[index].interactable = enabled;
        }
    }
}
#endif
