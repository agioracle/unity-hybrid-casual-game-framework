using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Config;
using HCGF.Core.Events;
using HCGF.UI;
using R3;
using UnityEngine;
using UnityEngine.UI;
using VContainer;
using VContainer.Unity;
using Object = UnityEngine.Object;

namespace HCGF.Template.UI
{
    /// <summary>
    /// Reusable uGUI Red-Dot badge component bound to framework <see cref="IRedDotService"/>.
    /// Zero per-frame polling; reacts strictly when the bound path's aggregated count changes.
    /// </summary>
    public sealed class RedDotBadgeWidget : MonoBehaviour
    {
        [SerializeField] private string path;
        [SerializeField] private GameObject badgeVisual;
        [SerializeField] private Text countLabel;

        private IDisposable _subscription;

        public void Bind(IRedDotService redDots, string overridePath = null)
        {
            _subscription?.Dispose();
            if (!string.IsNullOrEmpty(overridePath)) path = overridePath;
            if (redDots == null || string.IsNullOrEmpty(path)) return;

            _subscription = redDots.Observe(path).Subscribe(count =>
            {
                if (badgeVisual != null) badgeVisual.SetActive(count > 0);
                if (countLabel != null) countLabel.text = count > 99 ? "99+" : count.ToString();
            });
        }

        private void OnDestroy() => _subscription?.Dispose();
    }

    /// <summary>Template-layer localization widget binding <see cref="ILocalizationService"/> to a UI Text.</summary>
    [RequireComponent(typeof(Text))]
    public sealed class LocalizedTextWidget : MonoBehaviour
    {
        [SerializeField] private string localizationKey;
        private ILocalizationService _loc;
        private IDisposable _langSub;
        private Text _text;

        public void Bind(ILocalizationService localization, IEventBus bus, string key = null)
        {
            _langSub?.Dispose();
            _loc = localization;
            if (!string.IsNullOrEmpty(key)) localizationKey = key;
            _text ??= GetComponent<Text>();
            Refresh();
            if (bus != null) _langSub = bus.Subscribe<LanguageChangedEvent>(_ => Refresh());
        }

        public void Refresh()
        {
            if (_text != null && _loc != null && !string.IsNullOrEmpty(localizationKey))
                _text.text = _loc.Get(localizationKey);
        }

        private void OnDestroy() => _langSub?.Dispose();
    }

    [Serializable]
    public sealed class TemplateUISettings
    {
        [Tooltip("Optional CJK-capable font for WebGL / WeChat / Douyin Toasts (LegacyRuntime.ttf lacks Chinese glyphs on WASM).")]
        public Font customFont;
    }

    /// <summary>Lightweight floating Toast notification rendered on <see cref="UILayer.Toast"/> (no prefab setup required).</summary>
    public interface IToastService
    {
        void SetFont(Font font);
        void Show(string message, float durationSeconds = 1.6f);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ToastService : IToastService, IDisposable
    {
        private readonly UIRoot _root;
        private Font _font;
        private GameObject _go;
        private CanvasGroup _group;
        private Text _label;
        private CancellationTokenSource _cts;

        [UnityEngine.Scripting.Preserve]
        public ToastService(UIRoot root, TemplateUISettings settings = null)
        {
            _root = root;
            _font = settings?.customFont;
        }

        public void SetFont(Font font)
        {
            _font = font;
            if (_label != null && font != null) _label.font = font;
        }

        public void Show(string message, float durationSeconds = 1.6f)
        {
            if (string.IsNullOrEmpty(message)) return;
            EnsureView();
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            ShowAsync(message, durationSeconds, _cts.Token).Forget();
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            if (_go != null) Object.Destroy(_go);
        }

        private async UniTaskVoid ShowAsync(string message, float duration, CancellationToken ct)
        {
            _label.text = message;
            _go.SetActive(true);
            _group.alpha = 1f;
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(Mathf.Max(0.3f, duration)), ignoreTimeScale: true, cancellationToken: ct);
                var t = 0f;
                const float fade = 0.25f;
                while (t < fade)
                {
                    t += Time.unscaledDeltaTime;
                    _group.alpha = 1f - Mathf.Clamp01(t / fade);
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                }
                _go.SetActive(false);
            }
            catch (OperationCanceledException) { }
        }

        private void EnsureView()
        {
            if (_go != null) return;
            _go = new GameObject("[Template.Toast]", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            var rect = (RectTransform)_go.transform;
            rect.SetParent(_root.GetLayer(UILayer.Toast), false);
            rect.anchorMin = new Vector2(0.5f, 0.78f);
            rect.anchorMax = new Vector2(0.5f, 0.78f);
            rect.sizeDelta = new Vector2(780, 96);

            _group = _go.GetComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            var bg = _go.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.07f, 0.11f, 0.90f);
            bg.raycastTarget = false;

            var txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            var txtRect = (RectTransform)txtGo.transform;
            txtRect.SetParent(rect, false);
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(20, 8);
            txtRect.offsetMax = new Vector2(-20, -8);

            _label = txtGo.GetComponent<Text>();
            _label.font = _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _label.fontSize = 30;
            _label.alignment = TextAnchor.MiddleCenter;
            _label.color = Color.white;
            _label.raycastTarget = false;
            _go.SetActive(false);
        }
    }

    /// <summary>
    /// Pooled quadratic-bezier reward burst (e.g., coins flying to the top HUD bar) rendered on <see cref="UILayer.Overlay"/>.
    /// Completely decoupled from economy math: currency is already persisted before the visual plays.
    /// </summary>
    public interface IFlyingRewardService
    {
        void PlayBurst(Vector2 fromAnchoredPos, Vector2 toAnchoredPos, Color color, int count = 8);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class FlyingRewardService : IFlyingRewardService, ITickable, IDisposable
    {
        private const float FlightDuration = 0.45f;

        private readonly UIRoot _root;
        private readonly Stack<Image> _pool = new Stack<Image>(16);
        private readonly List<ActiveFlight> _active = new List<ActiveFlight>(24);

        [Inject]
        public FlyingRewardService(UIRoot root) => _root = root;

        public void PlayBurst(Vector2 fromAnchoredPos, Vector2 toAnchoredPos, Color color, int count = 8)
        {
            var clamped = Mathf.Clamp(count, 1, 20);
            for (var i = 0; i < clamped; i++)
            {
                var icon = Rent(color);
                icon.rectTransform.anchoredPosition = fromAnchoredPos;
                icon.enabled = i == 0; // staggered icons stay hidden until their delay elapses
                var control = (fromAnchoredPos + toAnchoredPos) * 0.5f +
                              new Vector2(UnityEngine.Random.Range(-180f, 180f), UnityEngine.Random.Range(-80f, 140f));

                _active.Add(new ActiveFlight
                {
                    Icon = icon,
                    From = fromAnchoredPos,
                    Control = control,
                    To = toAnchoredPos,
                    Delay = i * 0.035f,
                    Elapsed = 0f,
                });
            }
        }

        public void Tick()
        {
            if (_active.Count == 0) return;
            var dt = Time.unscaledDeltaTime;

            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var f = _active[i];
                if (f.Icon == null)
                {
                    _active.RemoveAt(i);
                    continue;
                }

                if (f.Delay > 0f)
                {
                    f.Delay -= dt;
                    if (f.Delay <= 0f) f.Icon.enabled = true;
                    _active[i] = f;
                    continue;
                }

                f.Elapsed += dt;
                var u = Mathf.Clamp01(f.Elapsed / FlightDuration);
                var inv = 1f - u;
                f.Icon.rectTransform.anchoredPosition = inv * inv * f.From + 2f * inv * u * f.Control + u * u * f.To;

                if (u >= 1f)
                {
                    Return(f.Icon);
                    _active.RemoveAt(i);
                }
                else
                {
                    _active[i] = f;
                }
            }
        }

        public void Dispose()
        {
            for (var i = 0; i < _active.Count; i++)
            {
                if (_active[i].Icon != null) Object.Destroy(_active[i].Icon.gameObject);
            }
            _active.Clear();
            while (_pool.Count > 0)
            {
                var img = _pool.Pop();
                if (img != null) Object.Destroy(img.gameObject);
            }
        }

        private Image Rent(Color color)
        {
            Image img = null;
            while (_pool.Count > 0 && img == null) img = _pool.Pop();
            if (img == null)
            {
                var go = new GameObject("FlyIcon", typeof(RectTransform), typeof(Image));
                var rect = (RectTransform)go.transform;
                rect.SetParent(_root.GetLayer(UILayer.Overlay), false);
                rect.sizeDelta = new Vector2(36, 36);
                img = go.GetComponent<Image>();
                img.raycastTarget = false;
            }
            img.color = color;
            img.gameObject.SetActive(true);
            return img;
        }

        private void Return(Image img)
        {
            if (img == null) return;
            img.gameObject.SetActive(false);
            _pool.Push(img);
        }

        private struct ActiveFlight
        {
            public Image Icon;
            public Vector2 From;
            public Vector2 Control;
            public Vector2 To;
            public float Delay;
            public float Elapsed;
        }
    }

    public sealed class TemplateUIInstaller : IInstaller
    {
        private readonly TemplateUISettings _settings;

        public TemplateUIInstaller(TemplateUISettings settings = null) => _settings = settings ?? new TemplateUISettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            builder.Register<ToastService>(Lifetime.Singleton).As<IToastService>();
            builder.RegisterEntryPoint<FlyingRewardService>().As<IFlyingRewardService>();
        }
    }
}
