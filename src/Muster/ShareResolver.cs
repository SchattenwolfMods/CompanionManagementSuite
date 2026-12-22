using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Turns composition shares into a per-troop <see cref="MusterPlan"/>: the plan size is split over the
    /// classes the culture has (integer largest remainder), each class total equally over the class's fully
    /// trained troops (leaves). Pure and deterministic: depends only on (tree, culture, shares, plan size).
    /// </summary>
    public static class ShareResolver
    {
        /// <summary>Troop slots for the plan: party size limit minus heroes in the party, never negative.</summary>
        public static int PlanSize(int partySizeLimit, int heroCount)
        {
            return Math.Max(0, partySizeLimit - Math.Max(0, heroCount));
        }

        public static ShareResolution Resolve(ITroopTree tree, string cultureId, ClassShares shares, int planSize)
        {
            int classCount = ClassShares.ClassOrder.Length;
            planSize = Math.Max(0, planSize);
            shares = shares ?? ClassShares.Empty;
            cultureId = cultureId ?? string.Empty;

            var lines = new List<ShareLine>[classCount];
            List<TroopNode>[] leavesByClass = LeavesByClass(tree, cultureId);
            var droppedClasses = new List<TroopClass>();
            var explanations = new List<string>();
            var weights = new long[classCount];
            for (int c = 0; c < classCount; c++)
            {
                TroopClass troopClass = ClassShares.ClassOrder[c];
                int weight = shares.Weight(troopClass);
                if (weight <= 0) continue;
                if (leavesByClass[c].Count == 0)
                {
                    droppedClasses.Add(troopClass);
                    explanations.Add("muster shares: dropped " + troopClass + " weight "
                        + weight.ToString(CultureInfo.InvariantCulture) + ": culture " + cultureId + " has no "
                        + troopClass + " troop");
                    continue;
                }
                weights[c] = weight;
            }

            long weightSum = weights.Sum();
            var emptyReason = ShareEmptyReason.None;
            if (shares.IsEmpty) emptyReason = ShareEmptyReason.AllWeightsZero;
            else if (weightSum == 0) emptyReason = ShareEmptyReason.NoUsableClass;
            else if (planSize == 0) emptyReason = ShareEmptyReason.PlanSizeZero;

            int[] percent = weightSum == 0 ? new int[classCount] : Apportion(100, weights);
            int[] totals = emptyReason == ShareEmptyReason.None ? Apportion(planSize, weights) : new int[classCount];

            var targets = new List<KeyValuePair<string, int>>();
            for (int c = 0; c < classCount; c++)
            {
                lines[c] = new List<ShareLine>();
                if (weights[c] == 0) continue;

                List<TroopNode> leaves = leavesByClass[c];
                int each = totals[c] / leaves.Count;
                int extra = totals[c] % leaves.Count;
                var without = new List<string>();
                for (int i = 0; i < leaves.Count; i++)
                {
                    int target = each + (i < extra ? 1 : 0);
                    lines[c].Add(new ShareLine(leaves[i].Id, target));
                    if (target > 0) targets.Add(new KeyValuePair<string, int>(leaves[i].Id, target));
                    else without.Add(leaves[i].Id);
                }

                if (emptyReason == ShareEmptyReason.None && without.Count > 0)
                {
                    explanations.Add("muster shares: " + ClassShares.ClassOrder[c] + " total "
                        + totals[c].ToString(CultureInfo.InvariantCulture) + " is below its "
                        + leaves.Count.ToString(CultureInfo.InvariantCulture) + " lines, no target for "
                        + string.Join(",", without));
                }
            }

            MusterPlan plan = emptyReason == ShareEmptyReason.None
                ? new MusterPlan(cultureId, targets)
                : new MusterPlan(cultureId, null);
            return new ShareResolution(plan, planSize, emptyReason, percent, totals,
                lines.Select(l => (IReadOnlyList<ShareLine>)l).ToArray(), droppedClasses, explanations);
        }

        /// <summary>
        /// Splits <paramref name="total"/> over <paramref name="weights"/> proportionally by integer largest
        /// remainder: floor of total * w / W, leftover units to the largest remainders, ties to the lower index.
        /// All-zero weights give all zeros.
        /// </summary>
        internal static int[] Apportion(long total, long[] weights)
        {
            var result = new int[weights.Length];
            long sum = weights.Sum();
            if (sum <= 0 || total <= 0) return result;

            var remainders = new long[weights.Length];
            long assigned = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                long scaled = total * weights[i];
                result[i] = (int)(scaled / sum);
                remainders[i] = scaled % sum;
                assigned += result[i];
            }

            long leftover = total - assigned;
            List<int> order = Enumerable.Range(0, weights.Length)
                .Where(i => weights[i] > 0)
                .OrderByDescending(i => remainders[i])
                .ThenBy(i => i)
                .ToList();
            for (int k = 0; k < leftover; k++)
            {
                result[order[k % order.Count]]++;
            }
            return result;
        }

        /// <summary>Fully trained troops of the culture per class index, in order tier descending, then ordinal id.</summary>
        private static List<TroopNode>[] LeavesByClass(ITroopTree tree, string cultureId)
        {
            var result = new List<TroopNode>[ClassShares.ClassOrder.Length];
            for (int c = 0; c < result.Length; c++)
            {
                result[c] = new List<TroopNode>();
            }
            if (tree == null) return result;

            foreach (TroopNode troop in TroopLines.Collect(tree, cultureId))
            {
                bool hasTarget = false;
                foreach (string target in troop.UpgradeTargetIds)
                {
                    if (tree.Get(target) != null)
                    {
                        hasTarget = true;
                        break;
                    }
                }
                if (hasTarget) continue;

                int index = ShareResolution.IndexOf(troop.TroopClass);
                if (index >= 0) result[index].Add(troop);
            }

            for (int c = 0; c < result.Length; c++)
            {
                result[c] = result[c]
                    .OrderByDescending(n => n.Tier)
                    .ThenBy(n => n.Id, StringComparer.Ordinal)
                    .ToList();
            }
            return result;
        }
    }
}
