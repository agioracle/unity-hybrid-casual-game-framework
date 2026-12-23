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
        private ForagerNeeds _needs;
        public int Food => _needs.Food;
        public float Hunger => _needs.Hunger;

        public Forager(Transform self, Transform target, int food, float hunger, float interval = 0.2f)
        {
            if (!self) throw new ArgumentNullException(nameof(self));
            if (!(interval > 0) || float.IsInfinity(interval)) throw new ArgumentOutOfRangeException(nameof(interval));
            _self = self;
            _target = target;
            _interval = interval;
            _needs = new ForagerNeeds(food, hunger);
            _brain = new UtilityReasoner<Sense>(
                new Behavior(null, null, new FixedConsideration<Sense>(0.2f)),
                new Behavior(null, Chase, new CurveConsideration<Sense>(s => s.Distance, 0, 20, t => t)),
                new Behavior(Eat, null, new CurveConsideration<Sense>(s => s.Hunger, 0, 1, t => t),
                    new CurveConsideration<Sense>(s => s.Food, 0, 1, t => t)));
        }

        private void Eat() => _needs.TryEat(_interval);

        private void Chase(float dt)
        {
            if (_target) _self.position = Vector3.MoveTowards(_self.position, _target.position, dt * 3);
        }

        public void Refresh() => _untilDecision = 0;

        public void Step(float dt)
        {
            if (!_self) return;
            _needs.Tick(dt);
            _untilDecision -= dt;
            if (_untilDecision <= 0)
            {
                var distance = _target ? Vector3.Distance(_self.position, _target.position) : 0;
                _brain.Decide(new Sense(distance, Hunger, _needs.AvailableFood));
                _untilDecision = Mathf.Max(0, _untilDecision + _interval);
            }
            _brain.Tick(dt);
        }
    }
}
