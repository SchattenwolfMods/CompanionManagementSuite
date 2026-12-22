using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Equip;

namespace CompanionSuite.Shopping
{
    /// <summary>Where a piece of gear goes once a purchase has replaced it.</summary>
    public enum ReplacedGearFate
    {
        /// <summary>Sold back to the town.</summary>
        Sell,

        /// <summary>Kept because the player locked it.</summary>
        KeepLocked,

        /// <summary>Kept because the player forged it; it goes to the player's inventory.</summary>
        KeepCrafted,

        /// <summary>Kept because a less valuable piece replaced it (T-0598); it goes to the player's inventory.</summary>
        KeepValuable
    }

    /// <summary>
    /// What happens to a replaced piece (D19). A forged piece is never sold: vanilla deletes player-crafted items
    /// from the town's stock daily, so a sale would be final. It wins over a lock as the reason, because it must
    /// end up in the player's inventory either way.
    /// </summary>
    public static class ReplacedGearRule
    {
        public static ReplacedGearFate Decide(bool locked, bool playerCrafted, bool keptForValue = false)
        {
            if (playerCrafted)
            {
                return ReplacedGearFate.KeepCrafted;
            }

            if (locked)
            {
                return ReplacedGearFate.KeepLocked;
            }

            return keptForValue ? ReplacedGearFate.KeepValuable : ReplacedGearFate.Sell;
        }

        /// <summary>
        /// Whether a replaced piece is kept from any sale: it is worth more than its successor (<see cref="SuccessorValues"/>),
        /// whatever triggered the swap. Both values are the item value, never a town price.
        /// </summary>
        public static bool KeepsForValue(int replacedValue, int replacementValue)
        {
            return replacedValue > replacementValue;
        }

        /// <summary>
        /// The value each replaced piece is compared with, in the order of <paramref name="replaced"/>. One new piece
        /// replaces exactly one old piece: per kind, both sides are sorted by value and paired in order; old pieces left
        /// over (the dearest) get 0, so they are kept. One-handed, two-handed and polearm are one kind, so are bow,
        /// crossbow and thrown, and arrows and bolts; shield and every armor slot stand alone. A banner (category
        /// <see cref="ItemCategory.Other"/>) is compared with the banner.
        /// </summary>
        public static int[] SuccessorValues(IReadOnlyList<ItemView> replaced, IEnumerable<ItemView> acquired)
        {
            var successors = new int[replaced.Count];
            ILookup<ItemCategory, int> offered = acquired.ToLookup(a => KindOf(a.Category), a => a.Value);
            foreach (IGrouping<ItemCategory, int> kind in Enumerable.Range(0, replaced.Count)
                .GroupBy(i => KindOf(replaced[i].Category)))
            {
                foreach (var pair in kind.OrderBy(i => replaced[i].Value)
                    .Zip(offered[kind.Key].OrderBy(v => v), (index, value) => new { index, value }))
                {
                    successors[pair.index] = pair.value;
                }
            }

            return successors;
        }

        /// <summary>
        /// The pieces a finished pass took off that are worth more than their successor among the newly worn ones, each with
        /// that successor's value. A piece that only moved to another slot is neither taken off nor new.
        /// </summary>
        public static List<KeyValuePair<T, int>> TakenOffForLess<T>(
            IReadOnlyList<T> before, IReadOnlyList<T> after, Func<T, T, bool> same, Func<T, ItemView> view)
        {
            List<T> takenOff = NoLongerWorn(before, after, same);
            List<ItemView> replaced = takenOff.Select(view).ToList();
            int[] successors = SuccessorValues(replaced, NoLongerWorn(after, before, same).Select(view));
            var kept = new List<KeyValuePair<T, int>>();
            for (int i = 0; i < takenOff.Count; i++)
            {
                if (KeepsForValue(replaced[i].Value, successors[i]))
                {
                    kept.Add(new KeyValuePair<T, int>(takenOff[i], successors[i]));
                }
            }

            return kept;
        }

        private static ItemCategory KindOf(ItemCategory category)
        {
            switch (category)
            {
                case ItemCategory.TwoHandedWeapon:
                case ItemCategory.Polearm:
                    return ItemCategory.OneHandedWeapon;
                case ItemCategory.Crossbow:
                case ItemCategory.Thrown:
                    return ItemCategory.Bow;
                case ItemCategory.Bolts:
                    return ItemCategory.Arrows;
                default:
                    return category;
            }
        }

        /// <summary>Gold counted for a worn piece when planning: nothing for a forged piece, which is never sold.</summary>
        public static int ResaleValue(bool playerCrafted, int price)
        {
            return playerCrafted ? 0 : price;
        }

        /// <summary>
        /// The pieces worn before a pass that are no longer worn after it, counted per unit: of two equal pieces of which
        /// one is still worn, one is returned. The slot does not matter, so a piece that only moved is not returned.
        /// </summary>
        public static List<T> NoLongerWorn<T>(IEnumerable<T> before, IEnumerable<T> after, Func<T, T, bool> same)
        {
            var stillWorn = new List<T>(after);
            var missing = new List<T>();
            foreach (T piece in before)
            {
                int index = stillWorn.FindIndex(w => same(w, piece));
                if (index >= 0)
                {
                    stillWorn.RemoveAt(index);
                }
                else
                {
                    missing.Add(piece);
                }
            }

            return missing;
        }
    }
}
