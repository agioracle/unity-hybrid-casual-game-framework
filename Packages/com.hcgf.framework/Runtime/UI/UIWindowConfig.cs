using System;
using System.Collections.Generic;
using UnityEngine;

namespace HCGF.UI
{
    /// <summary>UI layers; the value is the sorting order of the layer canvas.</summary>
    public enum UILayer
    {
        Background = 0,
        Screen = 1000,
        Popup = 2000,
        Overlay = 3000,
        Toast = 4000,
        Loading = 5000,
    }

    /// <summary>Static description of a window (Presenter + View prefab).</summary>
    public sealed class UIWindowConfig
    {
        /// <summary>YooAsset location of the view prefab.</summary>
        public readonly string Location;
        public readonly UILayer Layer;

        /// <summary>Keep the instance after closing (fast re-open, costs memory). Good for Home/HUD; bad for one-off popups.</summary>
        public bool CacheOnClose;

        /// <summary>Opaque window covering the whole screen: windows below it are disabled to save overdraw/batching.</summary>
        public bool Fullscreen;

        /// <summary>Hardware back / Escape closes this window.</summary>
        public bool CloseOnBack = true;

        public UIWindowConfig(string location, UILayer layer)
        {
            Location = location;
            Layer = layer;
        }
    }

    [Serializable]
    public sealed class UISettings
    {
        public Vector2 referenceResolution = new Vector2(1080, 1920);

        [Range(0, 1), Tooltip("0 = match width (portrait games), 1 = match height (landscape games).")]
        public float matchWidthOrHeight = 0f;

        public bool applySafeArea = true;
    }

    /// <summary>Presenter type -> window config. Filled at container build time via RegisterWindow.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class UIRegistry
    {
        private readonly Dictionary<Type, UIWindowConfig> _configs = new Dictionary<Type, UIWindowConfig>();

        public void Register(Type presenterType, UIWindowConfig config) => _configs[presenterType] = config;

        public UIWindowConfig Get(Type presenterType)
        {
            if (_configs.TryGetValue(presenterType, out var config)) return config;
            throw new KeyNotFoundException($"Window {presenterType.Name} is not registered. Use builder.RegisterWindow<{presenterType.Name}>(...).");
        }
    }
}
