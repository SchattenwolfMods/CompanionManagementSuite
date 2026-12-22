using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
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

        /// <summary>
        /// Kept because a loadout preference replaced it with a less valuable piece (T-0598); it goes to the player's
        /// inventory.
        /// </summary>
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
        /// Whether a replaced piece is kept from any sale: a loadout preference decided the swap and the piece is worth
        /// more than what replaces it (0 if nothing does). Both values are the item value, never a town price.
        /// </summary>
        public static bool KeepsForValue(bool byPreference, int replacedValue, int replacementValue)
        {
            return byPreference && replacedValue > replacementValue;
        }

        /// <summary>
        /// Whether a weapon wish changed the kit of the equip pass, so that every weapon piece it displaces is protected by
        /// <see cref="KeepsForValue"/>: a wished kit also moves pieces that all-Auto would pick too, into other slots.
        /// <paramref name="plain"/> is the all-Auto kit, null without a weapon wish.
        /// </summary>
        public static bool WeaponKitByPreference(IReadOnlyList<ItemView> kit, IReadOnlyList<ItemView> plain)
        {
            return plain != null && NoLongerWorn(kit.Select(w => w.ItemId), plain.Select(w => w.ItemId), string.Equals).Count
                + NoLongerWorn(plain.Select(w => w.ItemId), kit.Select(w => w.ItemId), string.Equals).Count > 0;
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
