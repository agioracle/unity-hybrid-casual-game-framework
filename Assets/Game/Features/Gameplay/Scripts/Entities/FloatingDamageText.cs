using System;
using HCGF.Core.Pooling;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Gameplay
{
    /// <summary>
    /// High-frequency gameplay entity demonstrating <see cref="IPoolable"/> + <c>IGameObjectPool</c>
    /// with zero VContainer DI overhead.
    /// </summary>
    public sealed class FloatingDamageText : MonoBehaviour, IPoolable
    {
        public Text Label;
        private RectTransform _rect;
        private Action<GameObject> _onComplete;
        private float _elapsed;
        private const float Duration = 0.55f;

        public void Play(int damage, Vector2 startPos, Action<GameObject> onComplete)
        {
            _rect ??= GetComponent<RectTransform>();
            if (Label != null) Label.text = $"-{damage}";
            if (_rect != null) _rect.anchoredPosition = startPos;
            _onComplete = onComplete;
            _elapsed = 0f;
        }

        public void OnSpawned() => _elapsed = 0f;

        public void OnDespawned() => _onComplete = null;

        private void Update()
        {
            if (_onComplete == null) return;
            _elapsed += Time.deltaTime;
            if (_rect != null) _rect.anchoredPosition += new Vector2(0f, 160f * Time.deltaTime);
            if (_elapsed >= Duration)
            {
                var cb = _onComplete;
                _onComplete = null;
                cb(gameObject);
            }
        }
    }
}
