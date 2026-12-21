using System.Collections.Generic;

namespace CompanionSuite.Suitability
{
    /// <summary>
    /// Load-time health check for the skill reads: a real hero always has some skill, so a hero whose
    /// every known skill reads 0 means the suite is reading through stale or wrong skill objects
    /// (T-0692). Feeds one proof-log line per loaded session.
    /// </summary>
    public sealed class SkillReadCensus
    {
        private readonly List<string> _allZero = new List<string>();

        public int Ok { get; private set; }

        public int AllZero => _allZero.Count;

        /// <summary>Counts one hero as OK when at least one of <paramref name="skillIds"/> reads above 0.</summary>
        public void Add(string heroName, IHeroStats stats, IEnumerable<string> skillIds)
        {
            foreach (string skillId in skillIds)
            {
                if (stats.GetSkill(skillId) > 0)
                {
                    Ok++;
                    return;
                }
            }

            _allZero.Add(heroName);
        }

        /// <summary>The proof-log line, naming the heroes that read all-zero.</summary>
        public string Describe()
        {
            string line = "skills read: " + Ok + " heroes OK, " + AllZero + " heroes all-zero";
            return AllZero == 0 ? line : line + " (" + string.Join(", ", _allZero) + ")";
        }
    }
}
