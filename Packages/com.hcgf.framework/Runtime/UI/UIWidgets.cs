using System;
using HCGF.Config;
using HCGF.Core.Events;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace HCGF.UI
{
    /// <summary>
    /// Domain-agnostic base binder connecting a UI node to <see cref="IRedDotService"/>.
    /// Subclass and override <see cref="OnRedDotChanged"/> to customize visual styles (dots, arrows,
    /// badges, TMP_Text, tweens, or multi-state indicators) without duplicating subscription/lifecycle logic.
    /// </summary>
    public abstract class RedDotViewBase : MonoBehaviour
    {
        [SerializeField] private string path;

        private IDisposable _subscription;

        public string Path => path;

        public void Bind(IRedDotService redDots, string overridePath = null)
        {
            _subscription?.Dispose();
            _subscription = null;
            if (!string.IsNullOrEmpty(overridePath)) path = overridePath;
            if (redDots == null || string.IsNullOrEmpty(path)) return;

            _subscription = redDots.Observe(path).Subscribe(OnRedDotChanged);
        }

        public void Unbind()
        {
            _subscription?.Dispose();
            _subscription = null;
        }

        protected abstract void OnRedDotChanged(int count);

        protected virtual void OnDestroy() => Unbind();
    }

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

    /// <summary>
    /// Domain-agnostic base binder connecting a UI text element to <see cref="ILocalizationService"/>
    /// and automatically refreshing on <see cref="LanguageChangedEvent"/>.
    /// Subclass and override <see cref="ApplyText"/> for TMP_Text or custom text renderers.
    /// </summary>
    public abstract class LocalizedTextViewBase : MonoBehaviour
    {
        [SerializeField] private string localizationKey;

        private ILocalizationService _loc;
        private IDisposable _langSub;

        public string LocalizationKey => localizationKey;

        public void Bind(ILocalizationService localization, IEventBus bus, string overrideKey = null)
        {
            Unbind();
            _loc = localization;
            if (!string.IsNullOrEmpty(overrideKey)) localizationKey = overrideKey;
            Refresh();
            if (bus != null) _langSub = bus.Subscribe<LanguageChangedEvent>(_ => Refresh());
        }

        public void Unbind()
        {
            _langSub?.Dispose();
            _langSub = null;
        }

        public void Refresh()
        {
            if (_loc != null && !string.IsNullOrEmpty(localizationKey))
            {
                ApplyText(_loc.Get(localizationKey));
            }
        }

        protected abstract void ApplyText(string value);

        protected virtual void OnDestroy() => Unbind();
    }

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
