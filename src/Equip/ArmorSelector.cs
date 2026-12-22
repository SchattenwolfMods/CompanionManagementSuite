using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Suitability;

namespace CompanionSuite.Equip
{
    /// <summary>
    /// Picks the best usable armor (and mount/harness for mounted archetypes) per slot by ranking
    /// candidates on effectiveness, with tier and item id as deterministic tie-breaks.
    /// </summary>
    public sealed class ArmorSelector : IArmorSelector
    {
        public IReadOnlyDictionary<EquipSlot, ItemView> SelectArmor(
            CombatArchetype archetype,
            IReadOnlyList<ItemView> candidates,
            IHeroStats hero,
            LoadoutPreference preference = null)
        {
            preference = preference ?? LoadoutPreference.Default;
            var result = new Dictionary<EquipSlot, ItemView>();
            if (candidates == null || candidates.Count == 0)
            {
                return result;
            }

            bool isMounted = CombatRoles.IsMountedRole(archetype);

            var usable = candidates.Where(item => IsUsable(item, hero)).ToList();

            AssignBestForCategory(result, usable, ItemCategory.HeadArmor, EquipSlot.Head, preference);
            AssignBestForCategory(result, usable, ItemCategory.BodyArmor, EquipSlot.Body, preference);
            AssignBestForCategory(result, usable, ItemCategory.LegArmor, EquipSlot.Leg, preference);
            AssignBestForCategory(result, usable, ItemCategory.HandArmor, EquipSlot.Gloves, preference);
            AssignBestForCategory(result, usable, ItemCategory.Cape, EquipSlot.Cape, preference);

            if (isMounted)
            {
                bool gotMount = AssignBestForCategory(result, usable, ItemCategory.Mount, EquipSlot.Mount, preference);
                if (gotMount)
                {
                    AssignBestForCategory(result, usable, ItemCategory.MountHarness, EquipSlot.MountHarness, preference);
                }
            }

            return result;
        }

        private static bool AssignBestForCategory(
            IDictionary<EquipSlot, ItemView> result,
            IReadOnlyList<ItemView> usable,
            ItemCategory category,
            EquipSlot slot,
            LoadoutPreference preference)
        {
            ItemView best = PickBest(usable, category, preference);
            if (best == null)
            {
                return false;
            }

            result[slot] = best;
            return true;
        }

        private static ItemView PickBest(IReadOnlyList<ItemView> usable, ItemCategory category, LoadoutPreference preference)
        {
            ItemView best = null;
            for (int i = 0; i < usable.Count; i++)
            {
                ItemView candidate = usable[i];
                if (candidate.Category != category)
                {
                    continue;
                }

                if (best == null || IsPreferred(candidate, best, preference))
                {
                    best = candidate;
                }
            }

            return best;
        }

        private static bool IsPreferred(ItemView candidate, ItemView current, LoadoutPreference preference)
        {
            int candidateDistance = preference.ArmorDistance(candidate);
            int currentDistance = preference.ArmorDistance(current);
            return candidateDistance != currentDistance
                ? candidateDistance < currentDistance
                : ItemRanking.IsBetter(candidate, current);
        }

        internal static bool IsUsable(ItemView item, IHeroStats hero)
        {
            if (string.IsNullOrEmpty(item.RequiredSkillId))
            {
                return true;
            }

            return hero.GetSkill(item.RequiredSkillId) >= item.Difficulty;
        }
    }
}

