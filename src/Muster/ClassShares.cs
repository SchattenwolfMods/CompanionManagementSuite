using System;
using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Immutable relative weights per <see cref="TroopClass"/> (composition shares). Weights are relative, not
    /// percentages; each is an integer 0..<see cref="MaxWeight"/> (0 = class not wanted).
    /// </summary>
    public sealed class ClassShares
    {
        /// <summary>Largest accepted weight; larger values are capped to it.</summary>
        public const int MaxWeight = 100;

        /// <summary>The class order used everywhere (storage, tie breaks): Infantry, Ranged, Cavalry, HorseArcher.</summary>
        public static readonly TroopClass[] ClassOrder =
        {
            TroopClass.Infantry, TroopClass.Ranged, TroopClass.Cavalry, TroopClass.HorseArcher
        };

        public static readonly ClassShares Empty = new ClassShares(null);

        private readonly int[] _weights = new int[ClassOrder.Length];

        /// <summary>Negative weights count as 0, weights above <see cref="MaxWeight"/> are capped; a later entry of a class wins.</summary>
        public ClassShares(IEnumerable<KeyValuePair<TroopClass, int>> weights)
        {
            if (weights == null) return;
            foreach (var kv in weights)
            {
                int index = Array.IndexOf(ClassOrder, kv.Key);
                if (index < 0) continue;
                _weights[index] = Math.Max(0, Math.Min(kv.Value, MaxWeight));
            }
        }

        /// <summary>True when no class has a positive weight.</summary>
        public bool IsEmpty
        {
            get
            {
                foreach (int w in _weights)
                {
                    if (w > 0) return false;
                }
                return true;
            }
        }

        /// <summary>Weight of a class; 0 when unset.</summary>
        public int Weight(TroopClass troopClass)
        {
            int index = Array.IndexOf(ClassOrder, troopClass);
            return index < 0 ? 0 : _weights[index];
        }

        public bool SameAs(ClassShares other)
        {
            if (other == null) return false;
            for (int i = 0; i < _weights.Length; i++)
            {
                if (_weights[i] != other._weights[i]) return false;
            }
            return true;
        }

        /// <summary>
        /// The class distribution of per-troop <paramref name="targets"/> as weights that sum to 100 (integer
        /// largest remainder, ties in class order). Troop ids unknown to the tree are ignored; no known troop
        /// gives <see cref="Empty"/>. A class whose share rounds to 0 gets weight 0.
        /// <paramref name="cultureId"/> is informational only: troop ids are global in the tree, so the lookup
        /// does not depend on it.
        /// </summary>
        public static ClassShares FromTargets(ITroopTree tree, string cultureId, IReadOnlyDictionary<string, int> targets)
        {
            if (tree == null || targets == null) return Empty;

            var counts = new long[ClassOrder.Length];
            long total = 0;
            foreach (var kv in targets)
            {
                TroopNode found = kv.Value > 0 ? tree.Get(kv.Key) : null;
                if (found == null) continue;
                int index = Array.IndexOf(ClassOrder, found.TroopClass);
                if (index < 0) continue;
                counts[index] += kv.Value;
                total += kv.Value;
            }

            if (total == 0) return Empty;

            int[] parts = ShareResolver.Apportion(100, counts);
            var result = new List<KeyValuePair<TroopClass, int>>();
            for (int i = 0; i < ClassOrder.Length; i++)
            {
                result.Add(new KeyValuePair<TroopClass, int>(ClassOrder[i], parts[i]));
            }
            return new ClassShares(result);
        }
    }
}
