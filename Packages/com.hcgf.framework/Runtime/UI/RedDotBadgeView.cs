using UnityEngine;
using UnityEngine.UI;

namespace HCGF.UI
{
    /// <summary>
    /// Default uGUI red-dot/arrow/count badge implementation backed by <see cref="RedDotViewBase"/>.
    /// Supports any visual node (dot, animated arrow, exclamation mark) and an optional count <see cref="Text"/>.
    /// </summary>
    public class RedDotBadgeView : RedDotViewBase
    {
        [SerializeField] private GameObject badgeVisual;
        [SerializeField] private Text countLabel;
        [SerializeField] private int maxDisplayCount = 99;

        /// <summary>Optional runtime wiring for procedurally constructed UI (Inspector prefabs assign serialized fields directly).</summary>
        public void Configure(GameObject visual, Text label = null, int maxCount = 99)
        {
            badgeVisual = visual;
            countLabel = label;
            maxDisplayCount = Mathf.Max(1, maxCount);
        }

        protected override void OnRedDotChanged(int count)
        {
            if (badgeVisual != null) badgeVisual.SetActive(count > 0);
            if (countLabel != null)
            {
                countLabel.text = count > maxDisplayCount ? $"{maxDisplayCount}+" : count.ToString();
            }
        }
    }
}
