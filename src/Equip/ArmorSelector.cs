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
            IHeroStats hero)
        {
            var result = new Dictionary<EquipSlot, ItemView>();
            if (candidates == null || candidates.Count == 0)
            {
                return result;
            }

            bool isMounted = CombatRoles.IsMountedRole(archetype);

            var usable = candidates.Where(item => IsUsable(item, hero)).ToList();

            AssignBestForCategory(result, usable, ItemCategory.HeadArmor, EquipSlot.Head);
            AssignBestForCategory(result, usable, ItemCategory.BodyArmor, EquipSlot.Body);
            AssignBestForCategory(result, usable, ItemCategory.LegArmor, EquipSlot.Leg);
            AssignBestForCategory(result, usable, ItemCategory.HandArmor, EquipSlot.Gloves);
            AssignBestForCategory(result, usable, ItemCategory.Cape, EquipSlot.Cape);

            if (isMounted)
            {
                bool gotMount = AssignBestForCategory(result, usable, ItemCategory.Mount, EquipSlot.Mount);
                if (gotMount)
                {
                    AssignBestForCategory(result, usable, ItemCategory.MountHarness, EquipSlot.MountHarness);
                }
            }

            return result;
        }

        private static bool AssignBestForCategory(
            IDictionary<EquipSlot, ItemView> result,
            IReadOnlyList<ItemView> usable,
            ItemCategory category,
            EquipSlot slot)
        {
            ItemView best = PickBest(usable, category);
            if (best == null)
            {
                return false;
            }

            result[slot] = best;
            return true;
        }

        private static ItemView PickBest(IReadOnlyList<ItemView> usable, ItemCategory category)
        {
            ItemView best = null;
            for (int i = 0; i < usable.Count; i++)
            {
                ItemView candidate = usable[i];
                if (candidate.Category != category)
                {
                    continue;
                }

                if (best == null || ItemRanking.IsBetter(candidate, best))
                {
                    best = candidate;
                }
            }

            return best;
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

