using System;
using HCGF.UtilityAI;
using UnityEngine;

namespace Game.Gameplay.Simulation
{
    /// <summary>Local demonstration agent. Never consumes persistent inventory.</summary>
    public sealed class Forager
    {
        private readonly struct Sense
        {
            public readonly float Distance, Hunger;
            public readonly int Food;
            public Sense(float distance, float hunger, int food)
            {
                Distance = distance;
                Hunger = hunger;
                Food = food;
            }
        }

        private sealed class Behavior : UtilityActionBase<Sense>
        {
            private readonly Action _enter;
            private readonly Action<float> _tick;

            public Behavior(Action enter, Action<float> tick, params IConsideration<Sense>[] factors) : base(factors)
            {
                _enter = enter;
                _tick = tick;
            }

            public override void Enter() => _enter?.Invoke();
            public override void Tick(float dt) => _tick?.Invoke(dt);
        }

        private readonly UtilityReasoner<Sense> _brain;
        private readonly Transform _self;
        private readonly Transform _target;
        private readonly float _interval;
        private float _untilDecision;
        private float _eatCooldown;
        public int Food { get; private set; }
        public float Hunger { get; private set; }

        public Forager(Transform self, Transform target, int food, float hunger, float interval = 0.2f)
        {
            if (!self) throw new ArgumentNullException(nameof(self));
            if (!(interval > 0) || float.IsInfinity(interval)) throw new ArgumentOutOfRangeException(nameof(interval));
            _self = self;
            _target = target;
            _interval = interval;
            Food = Mathf.Max(0, food);
            Hunger = Mathf.Clamp01(hunger);
            _brain = new UtilityReasoner<Sense>(
                new Behavior(null, null, new FixedConsideration<Sense>(0.2f)),
                new Behavior(null, Chase, new CurveConsideration<Sense>(s => s.Distance, 0, 20, t => t)),
                new Behavior(Eat, null, new CurveConsideration<Sense>(s => s.Hunger, 0, 1, t => t),
                    new CurveConsideration<Sense>(s => s.Food, 0, 1, t => t)));
        }

        private void Eat()
        {
            if (Food == 0) return;
            Food--;
            _eatCooldown = Mathf.Max(1f, 2 * _interval);
            Hunger = Mathf.Max(0, Hunger - 0.3f);
        }

        private void Chase(float dt)
        {
            if (_target) _self.position = Vector3.MoveTowards(_self.position, _target.position, dt * 3);
        }

        public void Refresh() => _untilDecision = 0;

        public void Step(float dt)
        {
            if (!_self) return;
            Hunger = Mathf.Min(1, Hunger + dt * 0.01f);
            _eatCooldown -= dt;
            _untilDecision -= dt;
            if (_untilDecision <= 0)
            {
                var distance = _target ? Vector3.Distance(_self.position, _target.position) : 0;
                _brain.Decide(new Sense(distance, Hunger, _eatCooldown > 0 ? 0 : Food));
                _untilDecision = Mathf.Max(0, _untilDecision + _interval);
            }
            _brain.Tick(dt);
        }
    }
}
