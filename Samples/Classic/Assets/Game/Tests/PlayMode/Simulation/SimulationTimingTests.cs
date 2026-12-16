using System;
using System.Diagnostics;
using Game.Gameplay.Simulation;
using HCGF.Rewind;
using NUnit.Framework;
using UnityEngine;

namespace Game.Simulation.Tests
{
    public sealed class SimulationTimingTests
    {
        // Four Vector4 fields model a 64-byte value frame. Excludes rendering, physics and SDKs.
        private struct Sample
        {
            public Vector4 A, B, C, D;
        }

        [TestCase(1)]
        [TestCase(10)]
        [TestCase(100)]
        public void MeasureDecisionAndRecord(int count)
        {
            var owner = new GameObject("Idle agent benchmark");
            try
            {
                var agents = new Forager[count];
                var histories = new RewindTimeline<Sample>[count];
                var frame = new Sample { A = Vector4.one, B = Vector4.one, C = Vector4.one, D = Vector4.one };
                for (int i = 0; i < count; i++)
                {
                    agents[i] = new Forager(owner.transform, null, 0, 0);
                    histories[i] = new RewindTimeline<Sample>(251);
                    histories[i].Reset(frame);
                }
                var times = new long[500];
                for (int step = -300; step < times.Length; step++)
                {
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < count; i++)
                    {
                        agents[i].Refresh();
                        agents[i].Step(0.02f);
                        histories[i].Record(frame);
                    }
                    if (step >= 0) times[step] = Stopwatch.GetTimestamp() - start;
                }
                Array.Sort(times);
                TestContext.WriteLine($"Simulation agents={count} p95us={times[474] * 1e6 / Stopwatch.Frequency:F3} frameBytes={count * 251 * 64}");
                Assert.AreEqual(251, histories[count - 1].Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(owner); }
        }
    }
}
