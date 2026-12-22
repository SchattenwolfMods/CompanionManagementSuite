using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;

namespace CompanionSuite.Equip
{
    /// <summary>Worn weapon slots that have to go back to the inventory, with the reasons for those that stay.</summary>
    public sealed class UnequipDecision
    {
        public UnequipDecision(IReadOnlyList<int> slots, IReadOnlyList<string> notes)
        {
            Slots = slots;
            Notes = notes;
        }

        public IReadOnlyList<int> Slots { get; }

        public IReadOnlyList<string> Notes { get; }
    }

    /// <summary>The weapons picked for a role, together with which loadout wants apply to this pick (G3).</summary>
    public sealed class WeaponKit
    {
        private readonly bool _shieldAvailable;

        public WeaponKit(
            IReadOnlyList<ItemView> weapons,
            LoadoutPreference applied,
            bool shieldAvailable,
            IReadOnlyList<string> notes)
        {
            Weapons = weapons;
            Applied = applied;
            _shieldAvailable = shieldAvailable;
            Notes = notes;
        }

        /// <summary>At most four pieces, in slot priority order.</summary>
        public IReadOnlyList<ItemView> Weapons { get; }

        /// <summary>The weapon wants that can be met; an unmet or dropped axis reads Auto. Armor is not meaningful here.</summary>
        public LoadoutPreference Applied { get; }

        /// <summary>Proof log reasons for unmet or dropped wants.</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>How many applied wants (melee style, polearm) the carried set does not meet.</summary>
        public int UnmetWants(IReadOnlyList<ItemView> carried)
        {
            int unmet = 0;
            if (Applied.Melee == MeleeStyle.OneHandedShield
                && (Has(carried, ItemCategory.TwoHandedWeapon)
                    || !Has(carried, ItemCategory.OneHandedWeapon)
                    || (_shieldAvailable && !Has(carried, ItemCategory.Shield))))
            {
                unmet++;
            }

            if (Applied.Melee == MeleeStyle.TwoHanded
                && (Has(carried, ItemCategory.Shield) || !Has(carried, ItemCategory.TwoHandedWeapon)))
            {
                unmet++;
            }

            if ((Applied.Polearm == PolearmPreference.Yes && !Has(carried, ItemCategory.Polearm))
                || (Applied.Polearm == PolearmPreference.No && Has(carried, ItemCategory.Polearm)))
            {
                unmet++;
            }

            return unmet;
        }

        /// <summary>
        /// Run after slot assignment: a worn weapon that violates an applied want and is not in the kit goes back to the
        /// inventory, but only if both the kit and the worn set really hold the wanted thing, so nobody is disarmed.
        /// </summary>
        /// <param name="worn">The weapon slots after assignment, null = empty.</param>
        /// <param name="locked">Per slot, whether the worn item is locked; same length as <paramref name="worn"/>.</param>
        public UnequipDecision Unequip(IReadOnlyList<ItemView> worn, IReadOnlyList<bool> locked)
        {
            var slots = new List<int>();
            var notes = new List<string>();
            for (int i = 0; i < worn.Count; i++)
            {
                ItemView item = worn[i];
                if (item == null || !Violates(item, worn) || Weapons.Any(w => w.ItemId == item.ItemId))
                {
                    continue;
                }

                if (locked[i])
                {
                    notes.Add(Name(item.Category) + " locked");
                }
                else
                {
                    slots.Add(i);
                }
            }

            return new UnequipDecision(slots, notes);
        }

        private bool Violates(ItemView item, IReadOnlyList<ItemView> worn)
        {
            switch (item.Category)
            {
                case ItemCategory.TwoHandedWeapon:
                    return Applied.Melee == MeleeStyle.OneHandedShield && BothHave(worn, ItemCategory.OneHandedWeapon);
                case ItemCategory.Shield:
                    return Applied.Melee == MeleeStyle.TwoHanded && BothHave(worn, ItemCategory.TwoHandedWeapon);
                case ItemCategory.Polearm:
                    return Applied.Polearm == PolearmPreference.No
                        && (BothHave(worn, ItemCategory.OneHandedWeapon) || BothHave(worn, ItemCategory.TwoHandedWeapon));
                default:
                    return false;
            }
        }

        private bool BothHave(IReadOnlyList<ItemView> worn, ItemCategory category)
        {
            return Has(Weapons, category) && Has(worn, category);
        }

        private static bool Has(IReadOnlyList<ItemView> items, ItemCategory category)
        {
            return items.Any(i => i != null && i.Category == category);
        }

        private static string Name(ItemCategory category)
        {
            if (category == ItemCategory.TwoHandedWeapon)
            {
                return "two-hander";
            }

            return category == ItemCategory.Shield ? "shield" : "polearm";
        }
    }
}
