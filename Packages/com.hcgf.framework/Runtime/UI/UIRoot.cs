using System;
using System.Collections.Generic;
using HCGF.Core.Events;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HCGF.UI
{
    /// <summary>
    /// Runtime-built UI hierarchy: one root Canvas + one full-bleed nested Canvas per <see cref="UILayer"/>.
    /// <para>
    /// Layer canvases remain full-bleed (0..1) so fullscreen backgrounds and popup dim masks cover notches and
    /// mini-game capsule areas cleanly; attach <see cref="SafeAreaFitter"/> (or call <see cref="CreateSafeAreaContainer"/>)
    /// on inner content containers inside windows.
    /// </para>
    /// </summary>
    public sealed class UIRoot : MonoBehaviour, IDisposable
    {
        private readonly Dictionary<UILayer, RectTransform> _layers = new Dictionary<UILayer, RectTransform>();
        private Canvas _blockerCanvas;
        private GraphicRaycaster _blockerRaycaster;
        private Image _blocker;
        private GameObject _createdEventSystem;
        private IDisposable _resumeSub;
        private int _blockCount;

        public Canvas RootCanvas { get; private set; }

        public RectTransform GetLayer(UILayer layer) => _layers[layer];

        /// <summary>Ref-counted global input blocker used during window transitions so overlapping transitions stay blocked.</summary>
        public void PushInputBlock()
        {
            _blockCount++;
            SetBlockerActive(true);
        }

        public void PopInputBlock()
        {
            _blockCount = Math.Max(0, _blockCount - 1);
            SetBlockerActive(_blockCount > 0);
        }

        /// <summary>Creates a stretched child RectTransform fitted to the platform safe area for window inner content.</summary>
        public static RectTransform CreateSafeAreaContainer(Transform windowRoot, string name = "SafeArea")
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(windowRoot, false);
            Stretch(rect);
            var fitter = go.AddComponent<SafeAreaFitter>();
            fitter.Refresh();
            return rect;
        }

        public static UIRoot Create(UISettings settings, IEventBus bus = null)
        {
            var go = new GameObject("[HCGF.UIRoot]", typeof(RectTransform));
            if (Application.isPlaying) DontDestroyOnLoad(go);
            var root = go.AddComponent<UIRoot>();

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.pixelPerfect = false;
            root.RootCanvas = canvas;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = settings.referenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = settings.matchWidthOrHeight;

            foreach (UILayer layer in Enum.GetValues(typeof(UILayer)))
            {
                var rect = CreateCanvasChild(go.transform, layer.ToString(), (int)layer, out _, out _);
                root._layers.Add(layer, rect);
            }

            var blockerRect = CreateCanvasChild(go.transform, "InputBlocker", short.MaxValue, out root._blockerCanvas, out root._blockerRaycaster);
            root._blocker = blockerRect.gameObject.AddComponent<Image>();
            root._blocker.color = Color.clear;
            root.SetBlockerActive(false);

            root._createdEventSystem = EnsureEventSystem();
            if (bus != null)
            {
                root._resumeSub = bus.Subscribe<AppPauseEvent>(e =>
                {
                    if (!e.IsPaused) SafeAreaFitter.InvalidateAll();
                });
            }
            return root;
        }

        public void Dispose()
        {
            _resumeSub?.Dispose();
            _resumeSub = null;

            if (_createdEventSystem != null)
            {
                SafeDestroy(_createdEventSystem);
                _createdEventSystem = null;
            }

            if (this != null && gameObject != null)
            {
                SafeDestroy(gameObject);
            }
        }

        private void OnDestroy()
        {
            _resumeSub?.Dispose();
            _resumeSub = null;
        }

        private static void SafeDestroy(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void SetBlockerActive(bool active)
        {
            _blocker.raycastTarget = active;
            _blockerCanvas.enabled = active;
            _blockerRaycaster.enabled = active;
        }

        private static RectTransform CreateCanvasChild(Transform parent, string name, int sortingOrder,
            out Canvas canvas, out GraphicRaycaster raycaster)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            Stretch(rect);

            canvas = go.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = sortingOrder;
            raycaster = go.AddComponent<GraphicRaycaster>();
            return rect;
        }

        internal static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static GameObject EnsureEventSystem()
        {
            if (Object.FindAnyObjectByType<EventSystem>() != null) return null;

            var go = new GameObject("[HCGF.EventSystem]", typeof(EventSystem));
            if (Application.isPlaying) DontDestroyOnLoad(go);
#if ENABLE_LEGACY_INPUT_MANAGER
            go.AddComponent<StandaloneInputModule>();
#else
            HCGF.Core.Log.Warning("UI", "Legacy input disabled: add an InputSystemUIInputModule to the EventSystem.");
#endif
            return go;
        }
    }
}
