using HCGF.UI;
using UnityEngine.UI;

namespace Game.Features.LiveOps
{
    public sealed class CheckInPopupView : ViewBase
    {
        public LocalizedTextView TitleLocalizedText;
        public Text SummaryText;
        public Text[] DaySlotTexts;
        public Button ClaimButton;
        public Button CloseButton;
    }
}
