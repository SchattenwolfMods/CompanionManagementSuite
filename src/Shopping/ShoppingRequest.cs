using System;
using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Suitability;

namespace CompanionSuite.Shopping
{
    /// <summary>Everything the planner needs for one hero in one town. Game-free.</summary>
    public sealed class ShoppingRequest
    {
        public ShoppingRequest(
            CombatArchetype archetype,
            IHeroStats hero,
            IReadOnlyDictionary<EquipSlot, WornItem> wornArmor,
            IReadOnlyList<WornItem> wornWeapons,
            IReadOnlyList<MarketOffer> offers,
            int availableBudget,
            ShoppingSettings settings,
            int townGold = int.MaxValue,
            LoadoutPreference preference = null)
        {
            if (hero == null)
            {
                throw new ArgumentNullException("hero");
            }

            Archetype = archetype;
            Hero = hero;
            WornArmor = wornArmor ?? new Dictionary<EquipSlot, WornItem>();
            WornWeapons = wornWeapons ?? new List<WornItem>();
            Offers = offers ?? new List<MarketOffer>();
            AvailableBudget = availableBudget;
            Settings = settings ?? new ShoppingSettings();
            TownGold = Math.Max(0, townGold);
            Preference = preference ?? LoadoutPreference.Default;
        }

        public CombatArchetype Archetype { get; }

        /// <summary>The hero's loadout preference (G3); never null.</summary>
        public LoadoutPreference Preference { get; }

        public IHeroStats Hero { get; }

        /// <summary>Worn armor, mount and harness per slot; absent slot = empty.</summary>
        public IReadOnlyDictionary<EquipSlot, WornItem> WornArmor { get; }

        /// <summary>Currently carried weapons/ammo/shield (at most four).</summary>
        public IReadOnlyList<WornItem> WornWeapons { get; }

        public IReadOnlyList<MarketOffer> Offers { get; }

        /// <summary>Gold the hero may spend (allowance budget), net of resale income per step.</summary>
        public int AvailableBudget { get; }

        public ShoppingSettings Settings { get; }

        /// <summary>
        /// Gold the town can pay out for resale. The planner caps the resale of replaced items at this
        /// (cumulatively over the steps), since a town cannot pay what it does not have.
        /// </summary>
        public int TownGold { get; }
    }
}
