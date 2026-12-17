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

        // Legacy serialized field. Each window opts in with SafeAreaFitter.
        [HideInInspector] public bool applySafeArea = true;
    }

    /// <summary>Window config paired with a strongly-typed presenter factory supplied by the composition root.</summary>
    public readonly struct UIWindowRegistration
    {
        public readonly UIWindowConfig Config;
        public readonly Func<IPresenter> Factory;

        public UIWindowRegistration(UIWindowConfig config, Func<IPresenter> factory)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            Factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }
    }

    /// <summary>Presenter type -> window registration (config + factory). Filled at composition time via RegisterWindow.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class UIRegistry
    {
        private readonly Dictionary<Type, UIWindowRegistration> _registrations = new Dictionary<Type, UIWindowRegistration>();

        private bool _frozen;
        public void Register(Type presenterType, UIWindowConfig config, Func<IPresenter> factory)
        {
            Check(presenterType, config, factory);
            if (_registrations.TryGetValue(presenterType, out var old))
                throw new InvalidOperationException($"Window {presenterType.Name} already registered at {old.Config.Location}; attempted {config.Location}. Use Replace before first resolution.");
            _registrations.Add(presenterType, new UIWindowRegistration(Copy(config), factory));
        }
        public void Replace(Type presenterType, UIWindowConfig config, Func<IPresenter> factory)
        {
            Check(presenterType, config, factory);
            if (!_registrations.ContainsKey(presenterType)) throw new InvalidOperationException("Window is not registered.");
            _registrations[presenterType] = new UIWindowRegistration(Copy(config), factory);
        }
        public void Freeze() => _frozen = true;
        private void Check(Type type, UIWindowConfig config, Func<IPresenter> factory)
        {
            if (_frozen) throw new InvalidOperationException("Window registrations are frozen.");
            if (type == null || !typeof(IPresenter).IsAssignableFrom(type)) throw new ArgumentException("Presenter type required.");
            if (config == null || string.IsNullOrWhiteSpace(config.Location)) throw new ArgumentException("Window location required.");
            if (factory == null) throw new ArgumentNullException(nameof(factory));
        }
        private static UIWindowConfig Copy(UIWindowConfig value) => new UIWindowConfig(value.Location, value.Layer)
            { CacheOnClose = value.CacheOnClose, Fullscreen = value.Fullscreen, CloseOnBack = value.CloseOnBack };

        public void Register<TPresenter>(UIWindowConfig config, Func<TPresenter> factory)
            where TPresenter : class, IPresenter
            => Register(typeof(TPresenter), config, factory);

        public UIWindowConfig Get(Type presenterType) => GetRegistration(presenterType).Config;

        public UIWindowRegistration GetRegistration(Type presenterType)
        {
            Freeze();
            if (_registrations.TryGetValue(presenterType, out var registration)) return new UIWindowRegistration(Copy(registration.Config), registration.Factory);
            throw new KeyNotFoundException($"Window {presenterType.Name} is not registered. Use builder.RegisterWindow<{presenterType.Name}>(...).");
        }
    }
}
