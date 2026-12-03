using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;
using VContainer.Unity;
using Object = UnityEngine.Object;

namespace HCGF.Template.UI
{
    /// <summary>
    /// Base view for customizable Toast prefabs. Assign a prefab implementing this in <see cref="TemplateUISettings.toastPrefab"/>
    /// to replace the built-in procedural prototype toast with production art/TMP.
    /// </summary>
    public abstract class ToastViewBase : MonoBehaviour
    {
        public abstract CanvasGroup CanvasGroup { get; }
        public abstract void SetMessage(string message);
        public virtual void SetFont(Font font) { }
    }

    internal sealed class DefaultToastView : ToastViewBase
    {
        private CanvasGroup _group;
        private Text _label;

        public override CanvasGroup CanvasGroup => _group;

        public void Setup(CanvasGroup group, Text label)
        {
            _group = group;
            _label = label;
        }

        public override void SetMessage(string message)
        {
            if (_label != null) _label.text = message;
        }

        public override void SetFont(Font font)
        {
            if (_label != null && font != null) _label.font = font;
        }
    }

    [Serializable]
    public sealed class TemplateUISettings
    {
        [Tooltip("Optional CJK-capable font for WebGL / WeChat / Douyin fallback Toasts.")]
        public Font customFont;

        [Tooltip("Optional production Toast prefab implementing ToastViewBase. Falls back to a procedural bar when unset.")]
        public ToastViewBase toastPrefab;

        [Tooltip("Optional production flying icon prefab. Falls back to a procedural 36x36 Image when unset.")]
        public Image flyingIconPrefab;
    }

    /// <summary>Lightweight floating Toast notification rendered on <see cref="UILayer.Toast"/>.</summary>
    public interface IToastService
    {
        void SetFont(Font font);
        void Show(string message, float durationSeconds = 1.6f);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class ToastService : IToastService, IDisposable
    {
        private readonly UIRoot _root;
        private readonly TemplateUISettings _settings;
        private Font _font;
        private ToastViewBase _view;
        private CancellationTokenSource _cts;

        [UnityEngine.Scripting.Preserve]
        public ToastService(UIRoot root, TemplateUISettings settings = null)
        {
            _root = root;
            _settings = settings ?? new TemplateUISettings();
            _font = _settings.customFont;
        }

        public void SetFont(Font font)
        {
            _font = font;
            if (_view != null && font != null) _view.SetFont(font);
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
            if (_view != null)
            {
                if (Application.isPlaying) Object.Destroy(_view.gameObject);
                else Object.DestroyImmediate(_view.gameObject);
            }
        }

        private async UniTaskVoid ShowAsync(string message, float duration, CancellationToken ct)
        {
            _view.SetMessage(message);
            _view.gameObject.SetActive(true);
            var group = _view.CanvasGroup;
            if (group != null) group.alpha = 1f;

            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(Mathf.Max(0.3f, duration)), ignoreTimeScale: true, cancellationToken: ct);
                if (group != null)
                {
                    var t = 0f;
                    const float fade = 0.25f;
                    while (t < fade)
                    {
                        t += Time.unscaledDeltaTime;
                        group.alpha = 1f - Mathf.Clamp01(t / fade);
                        await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    }
                }
                _view.gameObject.SetActive(false);
            }
            catch (OperationCanceledException) { }
        }

        private void EnsureView()
        {
            if (_view != null) return;

            var toastLayer = _root.GetLayer(UILayer.Toast);
            if (_settings.toastPrefab != null)
            {
                _view = Object.Instantiate(_settings.toastPrefab, toastLayer, false);
                if (_font != null) _view.SetFont(_font);
                _view.gameObject.SetActive(false);
                return;
            }

            // Zero-asset prototype fallback
            var go = new GameObject("[Template.Toast]", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(toastLayer, false);
            rect.anchorMin = new Vector2(0.5f, 0.78f);
            rect.anchorMax = new Vector2(0.5f, 0.78f);
            rect.sizeDelta = new Vector2(780, 96);

            var group = go.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            var bg = go.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.07f, 0.11f, 0.90f);
            bg.raycastTarget = false;

            var txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            var txtRect = (RectTransform)txtGo.transform;
            txtRect.SetParent(rect, false);
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(20, 8);
            txtRect.offsetMax = new Vector2(-20, -8);

            var label = txtGo.GetComponent<Text>();
            label.font = _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 30;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.raycastTarget = false;

            var fallback = go.AddComponent<DefaultToastView>();
            fallback.Setup(group, label);
            _view = fallback;
            go.SetActive(false);
        }
    }

    public readonly struct FlyingRewardRequest
    {
        public readonly Vector2 FromAnchoredPos;
        public readonly Vector2 ToAnchoredPos;
        public readonly Color Tint;
        public readonly Sprite Sprite;
        public readonly int Count;
        public readonly Action OnEachArrived;
        public readonly Action OnAllArrived;

        public FlyingRewardRequest(
            Vector2 fromAnchoredPos,
            Vector2 toAnchoredPos,
            Color tint,
            int count = 8,
            Sprite sprite = null,
            Action onEachArrived = null,
            Action onAllArrived = null)
        {
            FromAnchoredPos = fromAnchoredPos;
            ToAnchoredPos = toAnchoredPos;
            Tint = tint;
            Sprite = sprite;
            Count = count;
            OnEachArrived = onEachArrived;
            OnAllArrived = onAllArrived;
        }
    }

    /// <summary>
    /// Pooled quadratic-bezier reward burst rendered on <see cref="UILayer.Overlay"/>.
    /// Supports custom icon prefabs, per-burst sprites, and arrival callbacks for HUD punch/SFX/counter roll-up.
    /// </summary>
    public interface IFlyingRewardService
    {
        void PlayBurst(Vector2 fromAnchoredPos, Vector2 toAnchoredPos, Color color, int count = 8);
        void PlayBurst(in FlyingRewardRequest request);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class FlyingRewardService : IFlyingRewardService, ITickable, IDisposable
    {
        private const float FlightDuration = 0.45f;

        private readonly UIRoot _root;
        private readonly TemplateUISettings _settings;
        private readonly Stack<Image> _pool = new Stack<Image>(16);
        private readonly List<ActiveFlight> _active = new List<ActiveFlight>(24);

        [UnityEngine.Scripting.Preserve]
        public FlyingRewardService(UIRoot root, TemplateUISettings settings = null)
        {
            _root = root;
            _settings = settings ?? new TemplateUISettings();
        }

        public void PlayBurst(Vector2 fromAnchoredPos, Vector2 toAnchoredPos, Color color, int count = 8)
        {
            PlayBurst(new FlyingRewardRequest(fromAnchoredPos, toAnchoredPos, color, count));
        }

        public void PlayBurst(in FlyingRewardRequest request)
        {
            var clamped = Mathf.Clamp(request.Count, 1, 20);
            var batch = request.OnAllArrived != null ? new BurstTracker(clamped, request.OnAllArrived) : null;

            for (var i = 0; i < clamped; i++)
            {
                var icon = Rent(request.Tint, request.Sprite);
                icon.rectTransform.anchoredPosition = request.FromAnchoredPos;
                icon.enabled = i == 0;
                var control = (request.FromAnchoredPos + request.ToAnchoredPos) * 0.5f +
                              new Vector2(UnityEngine.Random.Range(-180f, 180f), UnityEngine.Random.Range(-80f, 140f));

                _active.Add(new ActiveFlight
                {
                    Icon = icon,
                    From = request.FromAnchoredPos,
                    Control = control,
                    To = request.ToAnchoredPos,
                    Delay = i * 0.035f,
                    Elapsed = 0f,
                    OnArrived = request.OnEachArrived,
                    Batch = batch,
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
                    f.OnArrived?.Invoke();
                    f.Batch?.NotifyOneArrived();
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
                if (_active[i].Icon != null) DestroyObject(_active[i].Icon.gameObject);
            }
            _active.Clear();
            while (_pool.Count > 0)
            {
                var img = _pool.Pop();
                if (img != null) DestroyObject(img.gameObject);
            }
        }

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private Image Rent(Color color, Sprite sprite)
        {
            Image img = null;
            while (_pool.Count > 0 && img == null) img = _pool.Pop();
            if (img == null)
            {
                var overlay = _root.GetLayer(UILayer.Overlay);
                if (_settings.flyingIconPrefab != null)
                {
                    img = Object.Instantiate(_settings.flyingIconPrefab, overlay, false);
                }
                else
                {
                    var go = new GameObject("FlyIcon", typeof(RectTransform), typeof(Image));
                    var rect = (RectTransform)go.transform;
                    rect.SetParent(overlay, false);
                    rect.sizeDelta = new Vector2(36, 36);
                    img = go.GetComponent<Image>();
                }
                img.raycastTarget = false;
            }
            if (sprite != null) img.sprite = sprite;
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

        private sealed class BurstTracker
        {
            private int _remaining;
            private readonly Action _onAllArrived;

            public BurstTracker(int total, Action onAllArrived)
            {
                _remaining = total;
                _onAllArrived = onAllArrived;
            }

            public void NotifyOneArrived()
            {
                if (--_remaining <= 0) _onAllArrived?.Invoke();
            }
        }

        private struct ActiveFlight
        {
            public Image Icon;
            public Vector2 From;
            public Vector2 Control;
            public Vector2 To;
            public float Delay;
            public float Elapsed;
            public Action OnArrived;
            public BurstTracker Batch;
        }
    }
}
