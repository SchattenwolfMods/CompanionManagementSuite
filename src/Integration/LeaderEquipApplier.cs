using System.Collections.Generic;
using CompanionSuite.Diagnostics;
using CompanionSuite.Shopping;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Writes items into a party leader's battle equipment from the leader's OWN party roster (for a governor
    /// without a party: the scratch roster of the visit) and puts displaced items back there, where
    /// <see cref="MarketGateway"/> sells them. Unlike
    /// <see cref="EquipApplier"/> it never touches the main party's inventory (D17).
    /// </summary>
    public sealed class LeaderEquipApplier
    {
        /// <summary>Vanilla weapon slots Weapon0..Weapon3.</summary>
        public const int MaxWeaponSlots = 4;

        /// <summary>Vanilla slot of a non-weapon shopping step; <see cref="EquipmentIndex.None"/> for weapons.</summary>
        public static EquipmentIndex SlotFor(ShoppingStep step)
        {
            switch (step)
            {
                case ShoppingStep.Body: return EquipmentIndex.Body;
                case ShoppingStep.Head: return EquipmentIndex.Head;
                case ShoppingStep.Leg: return EquipmentIndex.Leg;
                case ShoppingStep.Gloves: return EquipmentIndex.Gloves;
                case ShoppingStep.Cape: return EquipmentIndex.Cape;
                case ShoppingStep.Horse: return EquipmentIndex.Horse;
                case ShoppingStep.Harness: return EquipmentIndex.HorseHarness;
                default: return EquipmentIndex.None;
            }
        }

        /// <summary>
        /// The slots the acquired items of one step go into, decided before anything is bought. Armor and
        /// mount steps use their fixed slot. Weapons first reuse the slots of the replaced weapons, then
        /// empty weapon slots. Null if the items do not fit.
        /// </summary>
        public List<EquipmentIndex> TargetSlots(Hero leader, ShoppingStep step, int acquiredCount, IList<EquipmentIndex> replacedSlots)
        {
            if (step != ShoppingStep.Weapons)
            {
                EquipmentIndex index = SlotFor(step);
                return acquiredCount == 1 && index != EquipmentIndex.None
                    ? new List<EquipmentIndex> { index }
                    : null;
            }

            var slots = new List<EquipmentIndex>(replacedSlots);
            Equipment equipment = leader.BattleEquipment;
            for (int slot = 0; slot < MaxWeaponSlots; slot++)
            {
                var index = (EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot);
                if (equipment.GetEquipmentFromSlot(index).IsEmpty && !slots.Contains(index))
                {
                    slots.Add(index);
                }
            }

            if (slots.Count < acquiredCount)
            {
                return null;
            }

            return slots.GetRange(0, acquiredCount);
        }

        /// <summary>
        /// Moves one unit of <paramref name="element"/> from the leader's party roster into
        /// <paramref name="index"/>; whatever the slot held goes into that roster and is returned in
        /// <paramref name="displaced"/> (empty if the slot was empty).
        /// </summary>
        public bool TryEquip(Hero leader, EquipmentIndex index, EquipmentElement element, out EquipmentElement displaced)
        {
            displaced = EquipmentElement.Invalid;
            ItemRoster roster = MarketGateway.RosterOf(leader);
            if (!MarketGateway.InStock(roster, element))
            {
                SuiteLog.Warn("    " + ItemViewMapper.SlotName(index) + ": " + MarketGateway.Describe(element) + " not in " + leader.Name + "'s party roster - skipped");
                return false;
            }

            Equipment equipment = leader.BattleEquipment;
            EquipmentElement current = equipment.GetEquipmentFromSlot(index);

            // Take the new item and assign the slot first, return the old one last: a fault in between
            // can lose the old item but never duplicates it.
            roster.AddToCounts(element, -1);
            equipment.AddEquipmentToSlotWithoutAgent(index, element);
            if (!current.IsEmpty)
            {
                roster.AddToCounts(current, 1);
                displaced = current;
            }

            // A change of a directly trading hero (governor, main-party companion) is logged by the shopping service
            // as an "equip" decision with its trigger.
            if (!MarketGateway.TradesDirectly(leader))
            {
                SuiteLog.Decision("shopping", leader.Name.ToString(), "slot " + ItemViewMapper.SlotName(index), "equip bought/looted item",
                    MarketGateway.Describe(current), MarketGateway.Describe(element));
            }

            return true;
        }

        /// <summary>Empties a slot into the leader's party roster; returns the removed item (empty if none).</summary>
        public EquipmentElement Unequip(Hero leader, EquipmentIndex index)
        {
            Equipment equipment = leader.BattleEquipment;
            EquipmentElement current = equipment.GetEquipmentFromSlot(index);
            if (current.IsEmpty)
            {
                return current;
            }

            // Clear the slot before the roster gets the item, so a fault cannot duplicate it.
            equipment.AddEquipmentToSlotWithoutAgent(index, EquipmentElement.Invalid);
            MarketGateway.RosterOf(leader).AddToCounts(current, 1);
            SuiteLog.Trace("    " + ItemViewMapper.SlotName(index) + ": " + MarketGateway.Describe(current) + "  ->  (empty)");
            return current;
        }
    }
}
