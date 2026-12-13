using UnityEngine;
using UnityEngine.UI;

namespace HCGF.UI
{
    /// <summary>Default uGUI <see cref="Text"/> localization component backed by <see cref="LocalizedTextViewBase"/>.</summary>
    [RequireComponent(typeof(Text))]
    public class LocalizedTextView : LocalizedTextViewBase
    {
        private Text _text;

        protected override void ApplyText(string value)
        {
            _text ??= GetComponent<Text>();
            if (_text != null) _text.text = value;
        }
    }
}
