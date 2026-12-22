using System;
using System.Collections.Generic;
using CompanionSuite.Equip;

namespace CompanionSuite.Shopping
{
    /// <summary>Ordered purchases (priority order) for one hero in one town.</summary>
    public sealed class ShoppingPlan
    {
        public ShoppingPlan(IReadOnlyList<Purchase> purchases)
            : this(purchases, null, 0, 0)
        {
        }

        public ShoppingPlan(
            IReadOnlyList<Purchase> purchases,
            IReadOnlyList<KeyValuePair<EquipSlot, bool>> unfilledArmor,
            int unfilledWeapons,
            int remainingBudget,
            IReadOnlyList<string> loadoutNotes = null)
        {
            if (purchases == null)
            {
                throw new ArgumentNullException("purchases");
            }

            Purchases = purchases;
            UnfilledArmor = unfilledArmor ?? new List<KeyValuePair<EquipSlot, bool>>();
            UnfilledWeapons = unfilledWeapons;
            RemainingBudget = remainingBudget;
            LoadoutNotes = loadoutNotes ?? new List<string>();
            int total = 0;
            for (int i = 0; i < purchases.Count; i++)
            {
                total += purchases[i].NetCost;
            }

            TotalNetCost = total;
        }

        public IReadOnlyList<Purchase> Purchases { get; }

        /// <summary>
        /// Armor/mount slots the role wants but the hero lacks and this plan does not fill; the flag tells whether a usable
        /// offer for the slot exists (false = nothing on offer).
        /// </summary>
        public IReadOnlyList<KeyValuePair<EquipSlot, bool>> UnfilledArmor { get; }

        /// <summary>Weapon pieces of the role kit that are neither worn nor bought by this plan.</summary>
        public int UnfilledWeapons { get; }

        /// <summary>Proof log reasons for loadout wants this plan leaves unmet or drops; empty for the default preference.</summary>
        public IReadOnlyList<string> LoadoutNotes { get; }

        /// <summary>Budget left after all planned purchases.</summary>
        public int RemainingBudget { get; }

        /// <summary>Sum of <see cref="Purchase.NetCost"/> over all purchases.</summary>
        public int TotalNetCost { get; }
    }
}
