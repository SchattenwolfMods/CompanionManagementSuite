using CompanionSuite.Core;

namespace CompanionSuite.Suitability
{
    /// <summary>
    /// Derives a suggested <see cref="CombatArchetype"/> from a hero's weapon and riding skills.
    /// Deterministic and game-free so it is fully unit-testable; the game-side adapter only has to
    /// feed skill values through <see cref="IHeroStats"/>.
    /// </summary>
    public sealed class CombatArchetypeAdvisor
    {
        // Weapon skills in tie-break priority order: on an exact tie the earliest one wins,
        // keeping the suggestion deterministic.
        private static readonly string[] WeaponSkills =
        {
            Skills.OneHanded,
            Skills.TwoHanded,
            Skills.Polearm,
            Skills.Bow,
            Skills.Crossbow,
            Skills.Throwing,
        };

        /// <summary>
        /// Minimum Riding skill before a hero counts as mounted. Without a floor, a raw recruit with
        /// Riding 15 and Athletics 0 would be classed as cavalry purely because 15 beats 0 - the
        /// comparison is meaningless when both values are near zero.
        /// </summary>
        internal const int MinimumRidingForMounted = 50;

        /// <summary>
        /// How far a new deciding skill (or Riding versus the mounted floor and Athletics) must beat the
        /// current role before the suggestion switches. Without it a hero hovering at a tie (Bow 100 vs
        /// One-handed 101) would swap gear back and forth from one day to the next.
        /// </summary>
        public const int SwitchMargin = 15;

        public ArchetypeSuggestion Suggest(IHeroStats stats)
        {
            return Suggest(stats, CombatArchetype.Undefined);
        }

        /// <summary>
        /// Like <see cref="Suggest(IHeroStats)"/>, but an unpinned hero keeps its <paramref name="current"/>
        /// (last applied) role unless the new one wins by <see cref="SwitchMargin"/>. Undefined means no
        /// history and gives the plain suggestion.
        /// </summary>
        public ArchetypeSuggestion Suggest(IHeroStats stats, CombatArchetype current)
        {
            string dominant = null;
            int dominantValue = 0;
            foreach (string skill in WeaponSkills)
            {
                int value = stats.GetSkill(skill);
                if (value > dominantValue)
                {
                    dominantValue = value;
                    dominant = skill;
                }
            }

            if (dominant == null)
            {
                return new ArchetypeSuggestion(CombatArchetype.Undefined, "no weapon skills");
            }

            int riding = stats.GetSkill(Skills.Riding);
            int athletics = stats.GetSkill(Skills.Athletics);
            bool mounted = riding >= MinimumRidingForMounted && riding > athletics;
            ArchetypeSuggestion plain = Resolve(dominant, dominantValue, mounted, riding, athletics);
            if (current == CombatArchetype.Undefined || current == plain.Archetype)
            {
                return plain;
            }

            // Keep the current weapon group unless the new one beats it by the margin.
            string currentSkill = BestSkillOf(current, stats);
            if (currentSkill != null && GroupOf(currentSkill) != GroupOf(dominant))
            {
                int currentValue = stats.GetSkill(currentSkill);
                if (dominantValue < currentValue + SwitchMargin)
                {
                    dominant = currentSkill;
                    dominantValue = currentValue;
                }
            }

            // Same for mounted versus on foot: the Riding rule gets the margin on both edges.
            bool currentlyMounted = CombatRoles.IsMountedRole(current);
            mounted = currentlyMounted
                ? riding >= MinimumRidingForMounted - SwitchMargin && riding > athletics - SwitchMargin
                : riding >= MinimumRidingForMounted + SwitchMargin && riding > athletics + SwitchMargin;

            ArchetypeSuggestion result = Resolve(dominant, dominantValue, mounted, riding, athletics);
            return result.Archetype != current || result.Archetype == plain.Archetype
                ? result
                : new ArchetypeSuggestion(
                    result.Archetype,
                    result.Reason + " (kept " + current + ", no clear change)",
                    result.SkillId,
                    result.SkillValue,
                    result.Mounted,
                    true);
        }

        private static ArchetypeSuggestion Resolve(string dominant, int dominantValue, bool mounted, int riding, int athletics)
        {
            switch (dominant)
            {
                case Skills.Bow:
                    return mounted
                        ? Suggestion(CombatArchetype.HorseArcher, dominant, dominantValue, riding, athletics)
                        : Suggestion(CombatArchetype.Bow, dominant, dominantValue);
                case Skills.Crossbow:
                    return Suggestion(CombatArchetype.Crossbow, dominant, dominantValue);
                case Skills.Throwing:
                    return mounted
                        ? Suggestion(CombatArchetype.MountedSkirmisher, dominant, dominantValue, riding, athletics)
                        : Suggestion(CombatArchetype.Skirmisher, dominant, dominantValue);
                default: // OneHanded / TwoHanded / Polearm
                    return mounted
                        ? Suggestion(CombatArchetype.Cavalry, dominant, dominantValue, riding, athletics)
                        : Suggestion(CombatArchetype.Infantry, dominant, dominantValue);
            }
        }

        /// <summary>Melee skills form one group (they all lead to Infantry or Cavalry).</summary>
        private static string GroupOf(string skill)
        {
            return skill == Skills.OneHanded || skill == Skills.TwoHanded || skill == Skills.Polearm
                ? Skills.OneHanded
                : skill;
        }

        /// <summary>The strongest skill of the weapon group an archetype stands for, or null for Undefined.</summary>
        private static string BestSkillOf(CombatArchetype archetype, IHeroStats stats)
        {
            switch (archetype)
            {
                case CombatArchetype.Bow:
                case CombatArchetype.HorseArcher:
                    return Skills.Bow;
                case CombatArchetype.Crossbow:
                    return Skills.Crossbow;
                case CombatArchetype.Skirmisher:
                case CombatArchetype.MountedSkirmisher:
                    return Skills.Throwing;
                case CombatArchetype.Infantry:
                case CombatArchetype.Cavalry:
                    string best = Skills.OneHanded;
                    foreach (string skill in new[] { Skills.TwoHanded, Skills.Polearm })
                    {
                        if (stats.GetSkill(skill) > stats.GetSkill(best))
                        {
                            best = skill;
                        }
                    }

                    return best;
                default:
                    return null;
            }
        }

        private static ArchetypeSuggestion Suggestion(CombatArchetype archetype, string skill, int value)
        {
            return new ArchetypeSuggestion(archetype, skill + " " + value, skill, value, false, false);
        }

        private static ArchetypeSuggestion Suggestion(
            CombatArchetype archetype, string skill, int value, int riding, int athletics)
        {
            string reason = skill + " " + value + ", mounted (Riding " + riding + " > Athletics " + athletics + ")";
            return new ArchetypeSuggestion(archetype, reason, skill, value, true, false);
        }
    }
}
