using System;
using System.Collections.Generic;

namespace CompanionSuite.Allowance
{
    /// <summary>
    /// The weekly net income the allowance percentages apply to: a rolling average of the last
    /// <see cref="Window"/> daily samples (each sample is the clan's projected daily net change x 7). Kept in memory
    /// only; after a load it is seeded with the current projection. Engine-free.
    /// </summary>
    public sealed class IncomeBasis
    {
        public const int Window = 21;

        private readonly Queue<int> _samples = new Queue<int>();
        private long _sum;

        /// <summary>How many samples the average holds right now (0..<see cref="Window"/>).</summary>
        public int Count => _samples.Count;

        /// <summary>The average weekly net income, rounded; 0 before the first sample. May be negative (a loss).</summary>
        public int Weekly => _samples.Count == 0 ? 0 : (int)Math.Round((double)_sum / _samples.Count, MidpointRounding.AwayFromZero);

        /// <summary>Starts over with one sample (after a load: the current projection).</summary>
        public void Seed(int weeklySample)
        {
            _samples.Clear();
            _sum = 0;
            Add(weeklySample);
        }

        /// <summary>Adds one daily sample; the oldest drops out once the window is full.</summary>
        public void Add(int weeklySample)
        {
            _samples.Enqueue(weeklySample);
            _sum += weeklySample;
            while (_samples.Count > Window)
            {
                _sum -= _samples.Dequeue();
            }
        }

        /// <summary>Proof-log text, e.g. "projection only, n=1 of 21" or "rolling average, n=7 of 21".</summary>
        public string Describe()
        {
            return (_samples.Count <= 1 ? "projection only" : "rolling average") + ", n=" + _samples.Count + " of " + Window;
        }

        /// <summary>Daily net change to the weekly sample this basis stores (x 7, clamped to the int range).</summary>
        public static int WeeklyFromDaily(float dailyNet)
        {
            double weekly = Math.Round((double)dailyNet * 7.0, MidpointRounding.AwayFromZero);
            return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, weekly));
        }
    }
}
