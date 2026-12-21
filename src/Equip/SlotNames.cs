namespace CompanionSuite.Equip
{
    /// <summary>
    /// Stable slot names for log lines (game-free). The engine's EquipmentIndex enum has aliased members, so its
    /// ToString() prints "WeaponItemBeginSlot" for Weapon0 and "NumAllWeaponSlots" for Head.
    /// </summary>
    public static class SlotNames
    {
        /// <summary>"Weapon0".."Weapon3" for the four weapon slots.</summary>
        public static string Weapon(int slot)
        {
            return "Weapon" + slot;
        }

        /// <summary>"Head", "Body", "Leg", "Gloves", "Cape", "Horse" (mount) or "HorseHarness".</summary>
        public static string Armor(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Mount: return "Horse";
                case EquipSlot.MountHarness: return "HorseHarness";
                default: return slot.ToString();
            }
        }
    }
}
