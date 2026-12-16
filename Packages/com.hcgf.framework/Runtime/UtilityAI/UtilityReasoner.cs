using System;

namespace HCGF.UtilityAI
{
    public interface IConsideration<T>
    {
        float Score(in T perception);
    }

    public sealed class FixedConsideration<T> : IConsideration<T>
    {
        private readonly float _score;

        public FixedConsideration(float score)
        {
            if (!(score >= 0 && score <= 1)) throw new ArgumentOutOfRangeException(nameof(score));
            _score = score;
        }

        public float Score(in T perception) => _score;
    }

    public sealed class CurveConsideration<T> : IConsideration<T>
    {
        private readonly Func<T, float> _read;
        private readonly Func<float, float> _evaluate;
        private readonly float _min;
        private readonly float _range;

        public CurveConsideration(Func<T, float> read, float min, float max, Func<float, float> evaluate)
        {
            _read = read ?? throw new ArgumentNullException(nameof(read));
            _evaluate = evaluate ?? throw new ArgumentNullException(nameof(evaluate));
            _range = max - min;
            if (!(_range > 0) || float.IsInfinity(_range)) throw new ArgumentOutOfRangeException(nameof(max));
            _min = min;
        }

        public float Score(in T perception)
        {
            float value = _read(perception);
            if (float.IsInfinity(value) || float.IsNaN(value)) return float.NaN;
            float t = (value - _min) / _range;
            return _evaluate(Math.Min(1f, Math.Max(0f, t)));
        }
    }

    public interface IUtilityAction<T>
    {
        float Evaluate(in T perception);
        void Enter();
        void Tick(float deltaTime);
        void Exit();
    }

    public abstract class UtilityActionBase<T> : IUtilityAction<T>
    {
        private readonly IConsideration<T>[] _factors;

        protected UtilityActionBase(params IConsideration<T>[] factors)
        {
            if (factors == null || factors.Length == 0 || Array.IndexOf(factors, null) >= 0)
                throw new ArgumentException("Supply at least one non-null factor.", nameof(factors));
            _factors = (IConsideration<T>[])factors.Clone();
        }

        public float Evaluate(in T perception)
        {
            float product = 1;
            foreach (var factor in _factors)
            {
                float score = factor.Score(in perception);
                if (!(score > 0) || float.IsInfinity(score)) return 0;
                product *= Math.Min(1f, score);
                if (product == 0) break;
            }
            return product;
        }

        public virtual void Enter() { }
        public virtual void Tick(float deltaTime) { }
        public virtual void Exit() { }
    }

    /// <summary>One agent per instance. Evaluate on the decision clock, tick on the simulation clock.</summary>
    public sealed class UtilityReasoner<T>
    {
        private readonly IUtilityAction<T>[] _actions;
        public IUtilityAction<T> Current { get; private set; }

        public UtilityReasoner(params IUtilityAction<T>[] actions)
        {
            if (actions == null || Array.IndexOf(actions, null) >= 0)
                throw new ArgumentException("Invalid action list.", nameof(actions));
            _actions = (IUtilityAction<T>[])actions.Clone();
        }

        public bool TrySelect(in T perception, out IUtilityAction<T> best, out float score)
        {
            best = null;
            score = 0;
            foreach (var action in _actions)
            {
                float value = action.Evaluate(in perception);
                if (!(value > score) || float.IsInfinity(value)) continue;
                score = Math.Min(value, 1f);
                best = action;
                if (score == 1) break;
            }
            return best != null;
        }

        public void Decide(in T perception)
        {
            TrySelect(in perception, out var next, out _);
            if (ReferenceEquals(Current, next)) return;
            Stop();
            // Do not publish an action that failed to initialize.
            next?.Enter();
            Current = next;
        }

        public void Tick(float deltaTime) => Current?.Tick(deltaTime);

        public void Stop()
        {
            var previous = Current;
            Current = null;
            previous?.Exit();
        }
    }
}
