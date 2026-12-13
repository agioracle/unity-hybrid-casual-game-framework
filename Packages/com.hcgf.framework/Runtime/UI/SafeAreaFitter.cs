using System;
using UnityEngine;

namespace HCGF.UI
{
    /// <summary>
    /// Fits an inner content RectTransform to the device/mini-game safe area (notches, home indicator, WeChat/Douyin capsule).
    /// Only queries <see cref="SafeAreaProvider"/> when screen dimensions or revision change—never crossing the WASM-JS bridge per frame.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        /// <summary>Optional platform override (wired to <c>IPlatformService.GetSafeArea</c> during boot).</summary>
        public static Func<Rect> SafeAreaProvider;

        private static int _globalVersion = 1;

        private Vector2Int _screen;
        private int _appliedVersion;

        /// <summary>Forces all active SafeAreaFitters to re-query <see cref="SafeAreaProvider"/> on next frame (e.g. foldables / OnShow).</summary>
        public static void InvalidateAll() => _globalVersion++;

        public bool NeedsRefresh => _screen.x != Screen.width || _screen.y != Screen.height || _appliedVersion != _globalVersion;

        /// <summary>Applies the current safe area if screen dimensions or global invalidation version changed.</summary>
        public void Refresh()
        {
            if (NeedsRefresh) Apply();
        }

        private void OnEnable() => Apply();

        private void Update() => Refresh();

        private void Apply()
        {
            _screen = new Vector2Int(Screen.width, Screen.height);
            _appliedVersion = _globalVersion;
            if (_screen.x <= 0 || _screen.y <= 0) return;

            var safe = SafeAreaProvider?.Invoke() ?? Screen.safeArea;
            var rect = (RectTransform)transform;
            rect.anchorMin = new Vector2(safe.xMin / _screen.x, safe.yMin / _screen.y);
            rect.anchorMax = new Vector2(safe.xMax / _screen.x, safe.yMax / _screen.y);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
