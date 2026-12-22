using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Suitability;

namespace CompanionSuite.Equip
{
    /// <summary>
    /// Picks the weapons a given archetype should carry, in priority order, to fill vanilla weapon
    /// slots Weapon0..Weapon3 (at most four). Pure and game-free.
    /// </summary>
    public interface IWeaponSelector
    {
        /// <summary>
        /// Return the chosen weapons/ammo/shield in the order they should occupy the weapon slots.
        /// Must respect archetype (e.g. an archer gets a bow plus matching arrows and a melee sidearm),
        /// exclude items the hero cannot use (skill gate), and return at most four items.
        /// </summary>
        IReadOnlyList<ItemView> SelectWeapons(
            CombatArchetype archetype,
            IReadOnlyList<ItemView> candidates,
            IHeroStats hero,
            LoadoutPreference preference = null);

        /// <summary>
        /// The same pick as <see cref="SelectWeapons"/>, plus which loadout wants apply and why others do not.
        /// </summary>
        WeaponKit SelectKit(
            CombatArchetype archetype,
            IReadOnlyList<ItemView> candidates,
            IHeroStats hero,
            LoadoutPreference preference = null);
    }
}
