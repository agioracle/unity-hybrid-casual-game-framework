using System;
using HCGF.Core.Events;
using UnityEngine;
using VContainer.Unity;
using Object = UnityEngine.Object;

namespace HCGF.Core.Lifecycle
{
    /// <summary>
    /// Bridges Unity application callbacks into <see cref="IEventBus"/> events so pure C# services
    /// (save, audio, analytics) never need to be MonoBehaviours. Mini-game platform adapters publish the same
    /// <see cref="AppPauseEvent"/> from <c>onShow</c>/<c>onHide</c>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class ApplicationLifecycle : IInitializable, IDisposable
    {
        private readonly IEventBus _bus;
        private Forwarder _forwarder;

        [UnityEngine.Scripting.Preserve]
        public ApplicationLifecycle(IEventBus bus)
        {
            _bus = bus;
        }

        public void Initialize()
        {
            if (!Application.isPlaying) return;
            var go = new GameObject("[HCGF.ApplicationLifecycle]") { hideFlags = HideFlags.HideInHierarchy };
            Object.DontDestroyOnLoad(go);
            _forwarder = go.AddComponent<Forwarder>();
            _forwarder.Bus = _bus;
        }

        public void Dispose()
        {
            if (_forwarder != null)
            {
                _forwarder.Bus = null;
                Object.Destroy(_forwarder.gameObject);
            }
        }

        private sealed class Forwarder : MonoBehaviour
        {
            public IEventBus Bus;

            private void OnApplicationPause(bool paused) => Bus?.Publish(new AppPauseEvent(paused));

            private void OnApplicationQuit() => Bus?.Publish(new AppQuitEvent());
        }
    }
}
