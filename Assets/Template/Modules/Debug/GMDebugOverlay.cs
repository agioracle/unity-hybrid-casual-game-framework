using VContainer;
using VContainer.Unity;

namespace HCGF.Template.DebugTools
{
    /// <summary>
    /// Installs the in-game GM / FPS / Memory debug overlay ONLY in Editor and Development Builds.
    /// Compiles to a zero-overhead no-op in Release / Mini-Game production builds.
    /// </summary>
    public sealed class DebugToolsInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            builder.RegisterEntryPoint<GMDebugOverlay>();
#endif
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [UnityEngine.Scripting.Preserve]
    internal sealed class GMDebugOverlay : IInitializable, System.IDisposable
    {
        private readonly HCGF.Template.Economy.IEconomyService _economy;
        private readonly HCGF.Template.LiveOps.ILiveOpsService _liveOps;
        private readonly HCGF.Save.ISaveService _save;
        private readonly HCGF.Assets.IMemoryPressureService _memory;
        private UnityEngine.GameObject _go;

        [Inject]
        public GMDebugOverlay(
            HCGF.Template.Economy.IEconomyService economy,
            HCGF.Template.LiveOps.ILiveOpsService liveOps,
            HCGF.Save.ISaveService save,
            HCGF.Assets.IMemoryPressureService memory)
        {
            _economy = economy;
            _liveOps = liveOps;
            _save = save;
            _memory = memory;
        }

        public void Initialize()
        {
            _go = new UnityEngine.GameObject("[Template.GMDebug]");
            UnityEngine.Object.DontDestroyOnLoad(_go);
            var view = _go.AddComponent<OverlayBehaviour>();
            view.Init(_economy, _liveOps, _save, _memory);
        }

        public void Dispose()
        {
            if (_go != null) UnityEngine.Object.Destroy(_go);
        }

        private sealed class OverlayBehaviour : UnityEngine.MonoBehaviour
        {
            private HCGF.Template.Economy.IEconomyService _economy;
            private HCGF.Template.LiveOps.ILiveOpsService _liveOps;
            private HCGF.Save.ISaveService _save;
            private HCGF.Assets.IMemoryPressureService _memory;
            private bool _expanded;
            private float _smoothedFps = 60f;

            public void Init(
                HCGF.Template.Economy.IEconomyService economy,
                HCGF.Template.LiveOps.ILiveOpsService liveOps,
                HCGF.Save.ISaveService save,
                HCGF.Assets.IMemoryPressureService memory)
            {
                _economy = economy;
                _liveOps = liveOps;
                _save = save;
                _memory = memory;
            }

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
                var memMb = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
                var pill = new UnityEngine.Rect(16, 16, 210, 40);
                if (UnityEngine.GUI.Button(pill, $"GM | {_smoothedFps:0} FPS | {memMb:0.0} MB"))
                {
                    _expanded = !_expanded;
                }

                if (!_expanded) return;

                var panel = new UnityEngine.Rect(16, 62, 230, 220);
                UnityEngine.GUI.Box(panel, "HCGF Template GM");
                var y = 92;

                if (UnityEngine.GUI.Button(new UnityEngine.Rect(26, y, 210, 32), "+500 Coins"))
                    _economy.Grant(HCGF.Template.Economy.ItemIds.Coin, 500, "gm");
                y += 36;

                if (UnityEngine.GUI.Button(new UnityEngine.Rect(26, y, 210, 32), "+10 Energy"))
                    _economy.Grant(HCGF.Template.Economy.ItemIds.Energy, 10, "gm");
                y += 36;

                if (UnityEngine.GUI.Button(new UnityEngine.Rect(26, y, 210, 32), "Win Current Level"))
                    _liveOps.CompleteLevel(true, 100);
                y += 36;

                if (UnityEngine.GUI.Button(new UnityEngine.Rect(26, y, 210, 32), "Trigger LowMemory Trim"))
                    Cysharp.Threading.Tasks.UniTaskExtensions.Forget(_memory.TrimMemoryAsync(1));
                y += 36;

                if (UnityEngine.GUI.Button(new UnityEngine.Rect(26, y, 210, 32), "Reset All Saves"))
                    _save.DeleteAll();
            }
        }
    }
#endif
}
