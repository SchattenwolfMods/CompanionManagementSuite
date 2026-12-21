using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Suitability;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Adapts a game <see cref="Hero"/> onto <see cref="IHeroStats"/>, mapping the mod's skill
    /// StringIds to vanilla <see cref="DefaultSkills"/> objects. This is the only place the
    /// suitability engine touches the game.
    /// </summary>
    public sealed class HeroStatsAdapter : IHeroStats
    {
        // Resolvers, not SkillObjects: DefaultSkills belongs to Game.Current and is created anew for every
        // loaded save. A cached SkillObject from the first save misses every lookup in the next one (reference
        // equality), which read all skills and focus as 0 and spent focus points on dead keys (T-0692).
        private static readonly LiveLookup<SkillObject> SkillMap = CreateSkillMap();

        private static LiveLookup<SkillObject> CreateSkillMap()
        {
            var map = new LiveLookup<SkillObject>();
            map.Add(Skills.OneHanded, () => DefaultSkills.OneHanded);
            map.Add(Skills.TwoHanded, () => DefaultSkills.TwoHanded);
            map.Add(Skills.Polearm, () => DefaultSkills.Polearm);
            map.Add(Skills.Bow, () => DefaultSkills.Bow);
            map.Add(Skills.Crossbow, () => DefaultSkills.Crossbow);
            map.Add(Skills.Throwing, () => DefaultSkills.Throwing);
            map.Add(Skills.Riding, () => DefaultSkills.Riding);
            map.Add(Skills.Athletics, () => DefaultSkills.Athletics);

            // Party support role skills. Missing entries here read as 0, which silently made every
            // role candidate score zero and left the roles permanently unassigned.
            map.Add(Skills.Scouting, () => DefaultSkills.Scouting);
            map.Add(Skills.Steward, () => DefaultSkills.Steward);
            map.Add(Skills.Engineering, () => DefaultSkills.Engineering);
            map.Add(Skills.Medicine, () => DefaultSkills.Medicine);

            // Governing skills.
            map.Add(Skills.Leadership, () => DefaultSkills.Leadership);
            map.Add(Skills.Charm, () => DefaultSkills.Charm);
            map.Add(Skills.Trade, () => DefaultSkills.Trade);
            map.Add(Skills.Tactics, () => DefaultSkills.Tactics);
            return map;
        }

        /// <summary>The vanilla skill behind one of the mod's skill ids, or null if unknown.</summary>
        public static SkillObject SkillFor(string skillId)
        {
            return SkillMap.Get(skillId);
        }

        /// <summary>Every skill id the adapter can resolve.</summary>
        public static IEnumerable<string> KnownSkillIds()
        {
            return SkillMap.Ids;
        }

        private readonly Hero _hero;

        public HeroStatsAdapter(Hero hero)
        {
            _hero = hero;
        }

        public int GetSkill(string skillId)
        {
            SkillObject skill = _hero != null ? SkillMap.Get(skillId) : null;
            return skill != null ? _hero.GetSkillValue(skill) : 0;
        }
    }
}
