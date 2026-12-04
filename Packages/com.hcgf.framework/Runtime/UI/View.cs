using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace HCGF.UI
{
    /// <summary>
    /// MVP "View": a passive MonoBehaviour that only renders state and exposes user input as observables.
    /// It holds no game logic and never talks to models or services.
    /// </summary>
    public interface IView
    {
        RectTransform RectTransform { get; }
        bool IsVisible { get; }
        UniTask ShowAsync(CancellationToken cancellationToken);
        UniTask HideAsync(CancellationToken cancellationToken);

        /// <summary>Hidden by a full-screen window on top (rendering disabled, state preserved).</summary>
        void SetCovered(bool covered);
    }

    /// <summary>Show/hide animation strategy attached next to a view (fade, scale, slide, DOTween/PrimeTween...).</summary>
    public interface IViewTransition
    {
        UniTask PlayShowAsync(CanvasGroup group, RectTransform target, CancellationToken cancellationToken);
        UniTask PlayHideAsync(CanvasGroup group, RectTransform target, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Base class for views. Visibility is toggled via <see cref="Canvas.enabled"/> when the view has its own
    /// (nested) Canvas - which avoids OnEnable/OnDisable, layout rebuilds and parent canvas re-batching that
    /// <c>SetActive</c> causes. Every window prefab root should have Canvas + GraphicRaycaster + CanvasGroup.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public abstract class ViewBase : MonoBehaviour, IView
    {
        private CanvasGroup _group;
        private Canvas _canvas;
        private UnityEngine.UI.GraphicRaycaster _raycaster;
        private IViewTransition _transition;
        private bool _visible;
        private bool _covered;

        private bool _initialized;

        public RectTransform RectTransform => (RectTransform)transform;
        public bool IsVisible => _visible;

        protected virtual void Awake()
        {
            EnsureInitialized();
            ApplyVisibility();
        }

        private void EnsureInitialized()
        {
            if (_initialized || this == null) return;
            _initialized = true;
            _group = GetComponent<CanvasGroup>();
            TryGetComponent(out _canvas);
            TryGetComponent(out _raycaster);
            TryGetComponent(out _transition);
        }

        public async UniTask ShowAsync(CancellationToken cancellationToken)
        {
            EnsureInitialized();
            _visible = true;
            ApplyVisibility();
            if (_group != null) _group.interactable = false;
            try
            {
                if (_transition != null)
                {
                    await _transition.PlayShowAsync(_group, RectTransform, cancellationToken);
                }
            }
            catch
            {
                if (this != null && _group != null)
                {
                    _visible = false;
                    ApplyVisibility();
                }
                throw;
            }
            if (this == null || _group == null) return;
            _group.alpha = 1f;
            _group.interactable = true;
            OnShown();
        }

        public async UniTask HideAsync(CancellationToken cancellationToken)
        {
            EnsureInitialized();
            if (this == null || _group == null) return;
            _group.interactable = false;
            try
            {
                if (_transition != null && _visible && !_covered)
                {
                    await _transition.PlayHideAsync(_group, RectTransform, cancellationToken);
                }
            }
            finally
            {
                if (this != null && _group != null)
                {
                    _visible = false;
                    ApplyVisibility();
                }
            }
            if (this == null || _group == null) return;
            OnHidden();
        }

        public void SetCovered(bool covered)
        {
            EnsureInitialized();
            if (_covered == covered) return;
            _covered = covered;
            ApplyVisibility();
        }

        protected virtual void OnShown() { }
        protected virtual void OnHidden() { }

        private void ApplyVisibility()
        {
            var on = _visible && !_covered;
            if (_group != null) _group.blocksRaycasts = on;
            if (_raycaster != null) _raycaster.enabled = on;

            if (_canvas != null)
            {
                _canvas.enabled = on;
            }
            else if (gameObject.activeSelf != on)
            {
                gameObject.SetActive(on);
            }
        }
    }
}
