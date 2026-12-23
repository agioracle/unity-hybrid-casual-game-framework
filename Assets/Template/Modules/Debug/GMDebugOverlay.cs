using System;
using System.Collections.Generic;
using VContainer.Unity;

namespace HCGF.Template.DebugTools
{
    public readonly struct DebugCommandEntry
    {
        public readonly string Group;
        public readonly string Label;
        public readonly Action Callback;

        public DebugCommandEntry(string group, string label, Action callback)
        {
            Group = string.IsNullOrEmpty(group) ? "General" : group;
            Label = label;
            Callback = callback;
        }
    }

    /// <summary>
    /// Extensible GM command registry decoupled from concrete game/template modules.
    /// Compiles to a zero-overhead no-op implementation in Release builds.
    /// </summary>
    public interface IDebugCommandRegistry
    {
        IDisposable Register(string group, string label, Action action);
    }

    [UnityEngine.Scripting.Preserve]
    internal sealed class NullDebugCommandRegistry : IDebugCommandRegistry
    {
        private sealed class EmptyDisposable : IDisposable
        {
            public static readonly EmptyDisposable Instance = new EmptyDisposable();
            public void Dispose() { }
        }

        [UnityEngine.Scripting.Preserve]
        public NullDebugCommandRegistry() { }

        public IDisposable Register(string group, string label, Action action) => EmptyDisposable.Instance;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [UnityEngine.Scripting.Preserve]
    internal sealed class DebugCommandRegistry : IDebugCommandRegistry
    {
        private readonly List<DebugCommandEntry> _entries = new List<DebugCommandEntry>(16);

        [UnityEngine.Scripting.Preserve]
        public DebugCommandRegistry() { }

        public IReadOnlyList<DebugCommandEntry> Entries => _entries;

        public IDisposable Register(string group, string label, Action action)
        {
            if (string.IsNullOrEmpty(label) || action == null) return NullSubscription.Instance;
            var entry = new DebugCommandEntry(group, label, action);
            _entries.Add(entry);
            return new Subscription(this, entry);
        }

        private void Unregister(DebugCommandEntry entry)
        {
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_entries[i].Callback, entry.Callback) &&
                    _entries[i].Group == entry.Group &&
                    _entries[i].Label == entry.Label)
                {
                    _entries.RemoveAt(i);
                    return;
                }
            }
        }

        private sealed class Subscription : IDisposable
        {
            private DebugCommandRegistry _owner;
            private readonly DebugCommandEntry _entry;

            public Subscription(DebugCommandRegistry owner, DebugCommandEntry entry)
            {
                _owner = owner;
                _entry = entry;
            }

            public void Dispose()
            {
                _owner?.Unregister(_entry);
                _owner = null;
            }
        }

        private sealed class NullSubscription : IDisposable
        {
            public static readonly NullSubscription Instance = new NullSubscription();
            public void Dispose() { }
        }
    }

    [UnityEngine.Scripting.Preserve]
    internal sealed class GMDebugOverlay : IInitializable, IDisposable
    {
        private readonly DebugCommandRegistry _registry;
        private readonly HCGF.Save.ISaveService _save;
        private readonly HCGF.Core.Identity.IPlayerSession _session;
        private readonly HCGF.Assets.IMemoryPressureService _memory;
        private readonly List<IDisposable> _builtInSubs = new List<IDisposable>(2);
        private UnityEngine.GameObject _go;

        [UnityEngine.Scripting.Preserve]
        public GMDebugOverlay(
            DebugCommandRegistry registry,
            HCGF.Save.ISaveService save,
            HCGF.Core.Identity.IPlayerSession session,
            HCGF.Assets.IMemoryPressureService memory)
        {
            _registry = registry;
            _save = save;
            _session = session;
            _memory = memory;
        }

        public void Initialize()
        {
            _builtInSubs.Add(_registry.Register("System", "Toggle Timings", () =>
            {
                HCGF.Core.Log.TimingsEnabled = !HCGF.Core.Log.TimingsEnabled;
                HCGF.Core.Log.Info("Timing", HCGF.Core.Log.TimingsEnabled ? "Enabled" : "Disabled and cleared");
            }));
            _builtInSubs.Add(_registry.Register("System", "Print Timings", () =>
                HCGF.Core.Log.Info("Timing", HCGF.Core.Log.TimingReport())));
            _builtInSubs.Add(_registry.Register("System", "Trigger LowMemory Trim", () =>
                Cysharp.Threading.Tasks.UniTaskExtensions.Forget(_memory.TrimMemoryAsync(1))));
            _builtInSubs.Add(_registry.Register("System", "Reset Progress", () =>
            {
                if (!_save.IsLoaded || _save.RecoveryRequired)
                {
                    HCGF.Core.Log.Warning("Debug", "Wait for save loading or recovery before resetting progress.");
                    return;
                }
                var result = _save.ResetProgress(_session.Current.Scope, _save.CommittedSnapshot.epoch);
                if (result.Status != HCGF.Core.Storage.SaveCommitStatus.Committed)
                    HCGF.Core.Log.Warning("Debug", "Progress reset was not confirmed: " + result.Status);
            }));

            _go = new UnityEngine.GameObject("[Template.GMDebug]");
            if (UnityEngine.Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(_go);
            var view = _go.AddComponent<OverlayBehaviour>();
            view.Init(_registry);
        }

        public void Dispose()
        {
            for (var i = 0; i < _builtInSubs.Count; i++) _builtInSubs[i].Dispose();
            _builtInSubs.Clear();
            if (_go != null)
            {
                if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(_go);
                else UnityEngine.Object.DestroyImmediate(_go);
            }
        }

        private sealed class OverlayBehaviour : UnityEngine.MonoBehaviour
        {
            private const float ReferenceWidth = 1080f;

            private DebugCommandRegistry _registry;
            private bool _expanded;
            private float _smoothedFps = 60f;
            private UnityEngine.Vector2 _scroll;

            public void Init(DebugCommandRegistry registry) => _registry = registry;

            private void Update()
            {
                if (UnityEngine.Time.unscaledDeltaTime > 0f)
                {
                    var fps = 1f / UnityEngine.Time.unscaledDeltaTime;
                    _smoothedFps = UnityEngine.Mathf.Lerp(_smoothedFps, fps, 0.1f);
                }
            }

            private void OnGUI()
            {
                if (_registry == null) return;

                var scale = UnityEngine.Mathf.Clamp(UnityEngine.Screen.width / ReferenceWidth, 0.75f, 2.2f);
                var prevMatrix = UnityEngine.GUI.matrix;
                UnityEngine.GUI.matrix = UnityEngine.Matrix4x4.Scale(new UnityEngine.Vector3(scale, scale, 1f));

                var safe = UnityEngine.Screen.safeArea;
                var topInset = UnityEngine.Mathf.Max(16f, (UnityEngine.Screen.height - safe.yMax) / scale + 12f);
                var leftInset = UnityEngine.Mathf.Max(16f, safe.xMin / scale + 12f);

                var memMb = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
                var pill = new UnityEngine.Rect(leftInset, topInset, 300f, 52f);
                if (UnityEngine.GUI.Button(pill, $"GM | {_smoothedFps:0} FPS | {memMb:0.0} MB"))
                {
                    _expanded = !_expanded;
                }

                if (_expanded)
                {
                    var entries = _registry.Entries;
                    var contentHeight = 40f + entries.Count * 56f;
                    var maxPanelHeight = UnityEngine.Mathf.Min(contentHeight + 16f, (UnityEngine.Screen.height / scale) - topInset - 80f);
                    var panelRect = new UnityEngine.Rect(leftInset, topInset + 60f, 340f, UnityEngine.Mathf.Max(120f, maxPanelHeight));
                    UnityEngine.GUI.Box(panelRect, "HCGF GM Commands");

                    var viewRect = new UnityEngine.Rect(panelRect.x + 8f, panelRect.y + 32f, panelRect.width - 16f, panelRect.height - 40f);
                    var innerRect = new UnityEngine.Rect(0f, 0f, viewRect.width - 20f, entries.Count * 54f);
                    _scroll = UnityEngine.GUI.BeginScrollView(viewRect, _scroll, innerRect);

                    for (var i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i];
                        var btnRect = new UnityEngine.Rect(0f, i * 54f, innerRect.width, 46f);
                        if (UnityEngine.GUI.Button(btnRect, $"[{e.Group}] {e.Label}"))
                        {
                            e.Callback?.Invoke();
                        }
                    }

                    UnityEngine.GUI.EndScrollView();
                }

                UnityEngine.GUI.matrix = prevMatrix;
            }
        }
    }
#endif
}
