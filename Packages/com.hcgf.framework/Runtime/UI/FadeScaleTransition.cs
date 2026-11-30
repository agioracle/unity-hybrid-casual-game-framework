using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace HCGF.UI
{
    /// <summary>
    /// Dependency-free fade + scale-pop transition driven by UniTask (unscaled time, works while the game is paused).
    /// Replace with a PrimeTween/DOTween based <see cref="IViewTransition"/> for richer motion.
    /// </summary>
    public sealed class FadeScaleTransition : MonoBehaviour, IViewTransition
    {
        [SerializeField] private float showDuration = 0.2f;
        [SerializeField] private float hideDuration = 0.12f;
        [SerializeField] private float startScale = 0.9f;
        [SerializeField] private RectTransform scaleTarget;

        public UniTask PlayShowAsync(CanvasGroup group, RectTransform target, CancellationToken cancellationToken)
            => AnimateAsync(group, scaleTarget != null ? scaleTarget : target, 0f, 1f, startScale, 1f, showDuration, true, cancellationToken);

        public UniTask PlayHideAsync(CanvasGroup group, RectTransform target, CancellationToken cancellationToken)
            => AnimateAsync(group, scaleTarget != null ? scaleTarget : target, 1f, 0f, 1f, startScale, hideDuration, false, cancellationToken);

        private static async UniTask AnimateAsync(CanvasGroup group, RectTransform target, float alphaFrom, float alphaTo,
            float scaleFrom, float scaleTo, float duration, bool easeOut, CancellationToken ct)
        {
            var t = 0f;
            while (t < duration)
            {
                ct.ThrowIfCancellationRequested();
                if (group == null || target == null) return;
                var k = t / duration;
                k = easeOut ? 1f - (1f - k) * (1f - k) * (1f - k) : k * k; // cubic out / quad in
                group.alpha = Mathf.LerpUnclamped(alphaFrom, alphaTo, k);
                var s = Mathf.LerpUnclamped(scaleFrom, scaleTo, k);
                target.localScale = new Vector3(s, s, 1f);
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
                t += Time.unscaledDeltaTime;
            }

            if (group == null || target == null) return;
            group.alpha = alphaTo;
            target.localScale = new Vector3(scaleTo, scaleTo, 1f);
        }
    }
}
