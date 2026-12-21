using System;
using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Engine-free Muster decisions. Shared definitions:
    /// "on a path": troop A is on a path to B when A == B or B is reachable from A via upgrade targets
    /// (cycle-safe). Counts are troop id -> number of troops in the party. Unknown ids (not in the tree)
    /// never count as lower-tier troops.
    /// Deficits are computed by a deterministic allocation that never counts one troop twice:
    /// (1) the own-type count of each planned troop P is subtracted first: deficit(P) = max(0, target(P) - count(P));
    /// (2) every other troop unit (surplus of a planned type included) is a lower-tier unit that may fill
    /// a planned troop of a strictly higher tier that is on a path from it. Troop types are processed by tier
    /// descending, then ordinal id; each unit goes to the reachable planned troop with the largest remaining
    /// deficit (ties: ordinal id of the planned troop). Higher/equal-tier troops of another type never count.
    /// Order of the unit groups: ascending number of planned troops (with an initial deficit) they can
    /// still reach, then tier descending, then ordinal id. This is optimal for nested or disjoint reach sets
    /// and also resolves merge nodes (a troop with two parents), where a plain tier order starves a branch.
    /// A planned id that is not in the tree counts its own type only (nothing is allocated to it).
    /// <see cref="RecruitList"/> and <see cref="ChooseUpgradeTarget"/> use the same allocation.
    /// </summary>
    public sealed class MusterPlanner
    {
        private static readonly IReadOnlyDictionary<string, int> NoCounts = new Dictionary<string, int>();

        public MusterPlanner(ITroopTree tree)
        {
            Tree = tree;
        }

        public ITroopTree Tree { get; }

        /// <summary>
        /// Share per class: count of troops of that class / total of known troops. All four classes
        /// are always present; all 0.0 when the total is 0. Unknown ids are ignored.
        /// Used for the plan targets and for the current party alike.
        /// </summary>
        public IReadOnlyDictionary<TroopClass, double> CompositionShares(IReadOnlyDictionary<string, int> counts)
        {
            var sums = new Dictionary<TroopClass, long>();
            foreach (TroopClass c in Enum.GetValues(typeof(TroopClass))) sums[c] = 0;
            long total = 0;
            foreach (var kv in counts ?? NoCounts)
            {
                var node = kv.Value > 0 ? Lookup(kv.Key) : null;
                if (node == null) continue;
                sums[node.TroopClass] += kv.Value;
                total += kv.Value;
            }
            var shares = new Dictionary<TroopClass, double>();
            foreach (var kv in sums) shares[kv.Key] = total == 0 ? 0.0 : (double)kv.Value / total;
            return shares;
        }

        /// <summary>Remaining deficits (&gt; 0 only) per planned troop, sorted by ordinal troop id.</summary>
        public IReadOnlyDictionary<string, int> Deficits(MusterPlan plan, IReadOnlyDictionary<string, int> current)
        {
            var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in Allocate(plan, current))
            {
                if (kv.Value > 0) result[kv.Key] = kv.Value;
            }
            return result;
        }

        /// <summary>
        /// Upgrade target for <paramref name="troopId"/>. Candidates are the direct upgrade targets that
        /// are on a path to a planned troop (target &gt; 0). Among them prefer those leading to a deficit
        /// (highest sum of reachable deficits, ties: first in tree order); if none has a deficit, the first
        /// planned candidate in tree order. Returns null ("no preference") for an empty plan, an unknown
        /// troop, a troop without upgrade targets or when no branch is planned; never an unplanned branch.
        /// </summary>
        public string ChooseUpgradeTarget(MusterPlan plan, IReadOnlyDictionary<string, int> current, string troopId)
        {
            var source = Lookup(troopId);
            if (plan == null || plan.IsEmpty || source == null) return null;

            // The unit being upgraded is still in the party but is leaving its type: do not let it fill a deficit.
            var without = Copy(current);
            int own;
            if (without.TryGetValue(source.Id, out own) && own > 0) SetCount(without, source.Id, own - 1);
            var deficits = Allocate(plan, without);
            string firstPlanned = null;
            string best = null;
            long bestSum = 0;
            foreach (var candidate in source.UpgradeTargetIds)
            {
                var reach = Reachable(candidate);
                if (!LeadsToPlan(plan, reach)) continue;
                if (firstPlanned == null) firstPlanned = candidate;
                long sum = DeficitSum(deficits, reach);
                if (sum > bestSum)
                {
                    best = candidate;
                    bestSum = sum;
                }
            }
            return best ?? firstPlanned;
        }

        /// <summary>
        /// Which of the offered volunteers to recruit. <paramref name="offered"/> holds one troop id per
        /// volunteer (repeats allowed). Walks the list in order; a volunteer is taken only when it is on a
        /// path to a planned troop whose deficit (after the volunteers already taken) is still &gt; 0.
        /// Returns the taken ids in offered order.
        /// </summary>
        public IReadOnlyList<string> RecruitList(MusterPlan plan, IReadOnlyDictionary<string, int> current, IReadOnlyList<string> offered)
        {
            var taken = new List<string>();
            if (plan == null || plan.IsEmpty || offered == null) return taken;

            var simulated = Copy(current);
            long remaining = DeficitTotal(Allocate(plan, simulated));
            foreach (var id in offered)
            {
                if (remaining <= 0) break;
                if (string.IsNullOrEmpty(id)) continue;
                int old;
                simulated.TryGetValue(id, out old);
                simulated[id] = old + 1;
                long after = DeficitTotal(Allocate(plan, simulated));
                if (after < remaining)
                {
                    taken.Add(id);
                    remaining = after;
                }
                else
                {
                    SetCount(simulated, id, old);
                }
            }
            return taken;
        }

        /// <summary>
        /// Troops to release, one id per troop. Empty unless <c>settings.ReleaseUnwantedTroops</c>, the plan
        /// is non-empty and partySize &gt;= partySizeLimit. At most
        /// max(0, settings.MaxReleasedPerWeek - releasedThisWeek) entries, lowest tier first (ties: ordinal
        /// id), only troops known to the tree that are on no path to any planned troop (target &gt; 0).
        /// </summary>
        public IReadOnlyList<string> ReleaseList(MusterPlan plan, IReadOnlyDictionary<string, int> current,
            int partySize, int partySizeLimit, int releasedThisWeek, MusterSettings settings)
        {
            var result = new List<string>();
            if (settings == null || !settings.ReleaseUnwantedTroops) return result;
            if (plan == null || plan.IsEmpty || current == null || partySize < partySizeLimit) return result;
            int budget = (int)Math.Min(int.MaxValue, Math.Max(0L, (long)settings.MaxReleasedPerWeek - releasedThisWeek));

            foreach (var troop in SortedTroops(current, true))
            {
                if (result.Count >= budget) break;
                if (LeadsToPlan(plan, Reachable(troop.Id))) continue;
                for (int i = 0; i < current[troop.Id] && result.Count < budget; i++) result.Add(troop.Id);
            }
            return result;
        }

        /// <summary>
        /// How many of <paramref name="releasing"/> units taken out of a troop stack of <paramref name="number"/> (of which
        /// <paramref name="wounded"/> are wounded) must be wounded ones: healthy units go first, so only what exceeds the healthy
        /// part is wounded. Always within 0..releasing.
        /// </summary>
        public static int WoundedPartOfRelease(int releasing, int number, int wounded)
        {
            int healthy = Math.Max(0, number - Math.Max(0, wounded));
            return Math.Max(0, Math.Min(releasing, releasing - healthy));
        }

        // ---- allocation ----

        /// <summary>Remaining deficit (incl. 0) for every planned troop after the greedy allocation.</summary>
        private Dictionary<string, int> Allocate(MusterPlan plan, IReadOnlyDictionary<string, int> current)
        {
            var deficits = new Dictionary<string, int>(StringComparer.Ordinal);
            if (plan == null || plan.IsEmpty) return deficits;
            current = current ?? NoCounts;

            var plannedIds = new List<string>(plan.Targets.Keys);
            plannedIds.Sort(StringComparer.Ordinal);
            foreach (var id in plannedIds) deficits[id] = Math.Max(0, plan.GetTarget(id) - Count(current, id));

            var groups = new List<UnitGroup>();
            foreach (var source in SortedTroops(current, false))
            {
                int own = Count(current, source.Id);
                int units = own - Math.Min(own, plan.GetTarget(source.Id));
                if (units <= 0) continue;
                var candidates = new List<string>();
                var reach = Reachable(source.Id);
                foreach (var id in plannedIds)
                {
                    var planned = Lookup(id);
                    if (planned != null && planned.Tier > source.Tier && deficits[id] > 0 && reach.Contains(id)) candidates.Add(id);
                }
                if (candidates.Count > 0) groups.Add(new UnitGroup(source, units, candidates));
            }
            // SortedTroops is already tier desc, ordinal id; List.Sort is unstable, so compare all keys.
            groups.Sort((a, b) =>
            {
                int byReach = a.Candidates.Count.CompareTo(b.Candidates.Count);
                if (byReach != 0) return byReach;
                int byTier = b.Source.Tier.CompareTo(a.Source.Tier);
                return byTier != 0 ? byTier : string.CompareOrdinal(a.Source.Id, b.Source.Id);
            });
            foreach (var g in groups) AllocateUnits(g, deficits);
            return deficits;
        }

        private sealed class UnitGroup
        {
            public UnitGroup(TroopNode source, int units, List<string> candidates)
            {
                Source = source;
                Units = units;
                Candidates = candidates;
            }

            public TroopNode Source { get; }
            public int Units { get; }
            public List<string> Candidates { get; }
        }

        private static void AllocateUnits(UnitGroup group, Dictionary<string, int> deficits)
        {
            for (int i = 0; i < group.Units; i++)
            {
                string pick = null;
                foreach (var id in group.Candidates)
                {
                    if (deficits[id] > 0 && (pick == null || deficits[id] > deficits[pick])) pick = id;
                }
                if (pick == null) return;
                deficits[pick]--;
            }
        }

        // ---- helpers ----

        private TroopNode Lookup(string troopId)
        {
            return string.IsNullOrEmpty(troopId) || Tree == null ? null : Tree.Get(troopId);
        }

        private static int Count(IReadOnlyDictionary<string, int> counts, string id)
        {
            int v;
            return counts.TryGetValue(id, out v) && v > 0 ? v : 0;
        }

        /// <summary>Known troops with a positive count, by tier (ascending or descending), then ordinal id.</summary>
        private List<TroopNode> SortedTroops(IReadOnlyDictionary<string, int> counts, bool ascending)
        {
            var troops = new List<TroopNode>();
            foreach (var kv in counts)
            {
                var troop = kv.Value > 0 ? Lookup(kv.Key) : null;
                if (troop != null) troops.Add(troop);
            }
            int sign = ascending ? 1 : -1;
            troops.Sort((a, b) =>
            {
                int byTier = sign * a.Tier.CompareTo(b.Tier);
                return byTier != 0 ? byTier : string.CompareOrdinal(a.Id, b.Id);
            });
            return troops;
        }

        /// <summary>The id itself plus everything reachable via upgrade targets; terminates on cycles.</summary>
        private HashSet<string> Reachable(string troopId)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { troopId };
            var stack = new Stack<string>();
            stack.Push(troopId);
            while (stack.Count > 0)
            {
                var troop = Lookup(stack.Pop());
                if (troop == null) continue;
                foreach (var next in troop.UpgradeTargetIds)
                {
                    if (seen.Add(next)) stack.Push(next);
                }
            }
            return seen;
        }

        private static bool LeadsToPlan(MusterPlan plan, HashSet<string> reach)
        {
            foreach (var id in reach)
            {
                if (plan.GetTarget(id) > 0) return true;
            }
            return false;
        }

        private static long DeficitSum(Dictionary<string, int> deficits, HashSet<string> reach)
        {
            long sum = 0;
            foreach (var kv in deficits)
            {
                if (kv.Value > 0 && reach.Contains(kv.Key)) sum += kv.Value;
            }
            return sum;
        }

        private static long DeficitTotal(Dictionary<string, int> deficits)
        {
            long sum = 0;
            foreach (var kv in deficits) sum += kv.Value;
            return sum;
        }

        private static Dictionary<string, int> Copy(IReadOnlyDictionary<string, int> counts)
        {
            var copy = new Dictionary<string, int>(StringComparer.Ordinal);
            if (counts == null) return copy;
            foreach (var kv in counts)
            {
                if (kv.Key != null) copy[kv.Key] = kv.Value;
            }
            return copy;
        }

        private static void SetCount(Dictionary<string, int> counts, string id, int value)
        {
            if (value == 0) counts.Remove(id);
            else counts[id] = value;
        }
    }
}
