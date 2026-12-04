using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Gameplay
{
    public sealed class GameplayHudView : ViewBase
    {
        public Text HeaderText;
        public Text ProgressText;
        public Text TimerText;
        public Button AttackButton;
        public Button SkillButton;
        public Button UndoButton;
        public Button RedoButton;
        public Button PauseButton;
        public Transform FloatingTextRoot;
    }
}
