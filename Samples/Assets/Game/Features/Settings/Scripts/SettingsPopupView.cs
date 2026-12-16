using HCGF.UI;
using UnityEngine.UI;

namespace Game.Features.Settings
{
    public sealed class SettingsPopupView : ViewBase
    {
        public LocalizedTextView TitleLocalizedText;
        public Button MusicToggleButton;
        public Button SfxToggleButton;
        public Button HapticsToggleButton;
        public Button LanguageButton;
        public Button CloseButton;
    }
}
