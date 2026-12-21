using System;
using System.Collections.Generic;

namespace CompanionSuite.Core
{
    /// <summary>One dictionary entry judged to be an orphan: a key of an earlier game that the current game never reads.</summary>
    public sealed class OrphanEntry<TKey> where TKey : class
    {
        public OrphanEntry(TKey key, string id, int value)
        {
            Key = key;
            Id = id;
            Value = value;
        }

        public TKey Key { get; }

        public string Id { get; }

        /// <summary>The points that were spent on this key.</summary>
        public int Value { get; }
    }

    /// <summary>
    /// Outcome of <see cref="OrphanKeyRepair.Plan{TKey}"/>: either a skip reason (change nothing) or the
    /// orphans to remove and the total number of points to give back.
    /// </summary>
    public sealed class OrphanKeyPlan<TKey> where TKey : class
    {
        private readonly List<OrphanEntry<TKey>> _orphans = new List<OrphanEntry<TKey>>();

        public IReadOnlyList<OrphanEntry<TKey>> Orphans => _orphans;

        /// <summary>Points to refund: the sum of all orphan values.</summary>
        public int Refund { get; private set; }

        /// <summary>Why nothing may be changed, or null when the plan is usable.</summary>
        public string SkipReason { get; private set; }

        public bool Skipped => SkipReason != null;

        internal void Add(OrphanEntry<TKey> orphan)
        {
            _orphans.Add(orphan);
            Refund += orphan.Value;
        }

        internal static OrphanKeyPlan<TKey> Skip(string reason)
        {
            return new OrphanKeyPlan<TKey> { SkipReason = reason };
        }
    }

    /// <summary>
    /// T-0692 save repair, decision part. Before the fix the suite booked focus and attributes through
    /// objects of an earlier game, so the points sit under a second dictionary key with the same StringId
    /// as the live object. This finds those keys without touching anything; the engine part removes them.
    /// </summary>
    public static class OrphanKeyRepair
    {
        /// <summary>
        /// Judges the entries of one property dictionary. An orphan is a key whose id is one of
        /// <paramref name="ownIds"/>, has a registered object, is not that object, and holds a positive value.
        /// Any key the plan cannot judge safely (foreign id that is not the registered object, own id
        /// without registered object, value of 0 or less, null key) turns the whole plan into a skip.
        /// </summary>
        public static OrphanKeyPlan<TKey> Plan<TKey>(
            IEnumerable<KeyValuePair<TKey, int>> entries,
            Func<TKey, string> idOf,
            Func<string, TKey> registered,
            ISet<string> ownIds)
            where TKey : class
        {
            var plan = new OrphanKeyPlan<TKey>();
            foreach (KeyValuePair<TKey, int> entry in entries)
            {
                if (entry.Key == null)
                {
                    return OrphanKeyPlan<TKey>.Skip("null key");
                }

                string id = idOf(entry.Key);
                TKey live = string.IsNullOrEmpty(id) ? null : registered(id);
                if (ReferenceEquals(entry.Key, live))
                {
                    continue; // the live key, whoever owns it
                }

                if (string.IsNullOrEmpty(id) || !ownIds.Contains(id))
                {
                    return OrphanKeyPlan<TKey>.Skip("unknown key '" + id + "' is not registered");
                }

                if (live == null)
                {
                    return OrphanKeyPlan<TKey>.Skip("no registered object for '" + id + "'");
                }

                if (entry.Value <= 0)
                {
                    return OrphanKeyPlan<TKey>.Skip("orphan '" + id + "' has value " + entry.Value);
                }

                plan.Add(new OrphanEntry<TKey>(entry.Key, id, entry.Value));
            }

            return plan;
        }
    }
}
