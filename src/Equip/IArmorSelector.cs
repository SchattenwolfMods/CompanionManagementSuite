using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Suitability;

namespace CompanionSuite.Equip
{
    /// <summary>
    /// Picks the best usable armor (and mount/harness for mounted archetypes) per slot from the
    /// candidate items. Pure and game-free.
    /// </summary>
    public interface IArmorSelector
    {
        /// <summary>
        /// Choose one item per armor/mount slot the archetype should fill. Items whose skill requirement
        /// the hero does not meet must be excluded. Slots with no suitable candidate are simply absent.
        /// With an armor weight preference the closest weight band wins before effectiveness.
        /// </summary>
        IReadOnlyDictionary<EquipSlot, ItemView> SelectArmor(
            CombatArchetype archetype,
            IReadOnlyList<ItemView> candidates,
            IHeroStats hero,
            LoadoutPreference preference = null);
    }
}
