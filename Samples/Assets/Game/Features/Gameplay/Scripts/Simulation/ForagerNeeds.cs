using System;

namespace Game.Gameplay.Simulation
{
    // Local simulation state only. The caller owns decision timing and movement.
    internal struct ForagerNeeds
    {
        public int Food;
        public float Hunger;
        public float Cooldown;
        internal int AvailableFood => Cooldown > 0 ? 0 : Food;

        public ForagerNeeds(int food, float hunger)
        {
            Food = Math.Max(0, food);
            Hunger = Math.Min(1f, Math.Max(0f, hunger));
            Cooldown = 0;
        }

        public void Tick(float dt)
        {
            Hunger = Math.Min(1f, Hunger + dt * 0.01f);
            Cooldown -= dt;
        }

        public bool TryEat(float interval)
        {
            if (AvailableFood <= 0) return false;
            Food--;
            Cooldown = Math.Max(1f, 2 * interval);
            Hunger = Math.Max(0f, Hunger - 0.3f);
            return true;
        }
    }
}
