using System;
using System.Collections.Generic;
using System.Linq;

namespace CompanionSuite.Core
{
    /// <summary>The blocks of the roster overview, in display order.</summary>
    public enum RosterSection
    {
        /// <summary>The player's own tile: always first, without a heading.</summary>
        Player = 0,
        LeadingParty = 1,
        Governor = 2,
        InMyParty = 3,

        /// <summary>Waiting in a settlement, prisoner, no task, riding with someone else's party.</summary>
        Elsewhere = 4,
    }

    /// <summary>Which block of the roster overview a companion belongs to, and the order inside a block. Engine-free.</summary>
    public static class RosterSections
    {
        /// <summary>
        /// Exactly one section per companion. Priority when several apply: prisoner (Elsewhere) &gt; leading an own
        /// party &gt; governor &gt; in the player's party &gt; Elsewhere. A prisoner does nothing for the clan, so
        /// that wins over anything the game may still list him as; the corner icons show the party roles either way.
        /// </summary>
        public static RosterSection Classify(bool isPrisoner, bool leadsOwnParty, bool isGovernor, bool inPlayerParty)
        {
            if (isPrisoner)
            {
                return RosterSection.Elsewhere;
            }

            if (leadsOwnParty)
            {
                return RosterSection.LeadingParty;
            }

            if (isGovernor)
            {
                return RosterSection.Governor;
            }

            return inPlayerParty ? RosterSection.InMyParty : RosterSection.Elsewhere;
        }

        /// <summary>
        /// The section of a hero from his live state: which party he travels with and who leads it. Generic only so the
        /// mapping runs without the game; the caller passes the engine's own objects, compared by reference.
        /// </summary>
        /// <param name="party">The party the hero travels with; null when he waits somewhere on his own.</param>
        /// <param name="partyLeader">The leader of <paramref name="party"/>; null without party or leader.</param>
        public static RosterSection FromHeroState<THero, TParty>(THero hero, TParty party, TParty playerParty, THero partyLeader,
            bool isPrisoner, bool isGovernor)
            where THero : class
            where TParty : class
        {
            bool inPlayerParty = party != null && ReferenceEquals(party, playerParty);
            bool leadsOwnParty = party != null && !inPlayerParty && ReferenceEquals(partyLeader, hero);
            return Classify(isPrisoner, leadsOwnParty, isGovernor, inPlayerParty);
        }

        /// <summary>Sort rank by the first party role held, in the order of the tile icons; no role comes last.</summary>
        public static int RoleRank(ICollection<PartySupportRole> roles)
        {
            if (roles.Contains(PartySupportRole.Scout))
            {
                return 0;
            }

            if (roles.Contains(PartySupportRole.Quartermaster))
            {
                return 1;
            }

            if (roles.Contains(PartySupportRole.Engineer))
            {
                return 2;
            }

            return roles.Contains(PartySupportRole.Surgeon) ? 3 : 4;
        }

        /// <summary>
        /// The non-empty sections in display order; inside each by role rank, then name (stable: equal entries keep
        /// their incoming order).
        /// </summary>
        public static List<KeyValuePair<RosterSection, List<T>>> Group<T>(IEnumerable<T> items, Func<T, RosterSection> sectionOf,
            Func<T, int> roleRankOf, Func<T, string> nameOf)
        {
            return items.GroupBy(sectionOf)
                .OrderBy(g => g.Key)
                .Select(g => new KeyValuePair<RosterSection, List<T>>(g.Key,
                    g.OrderBy(roleRankOf).ThenBy(nameOf, StringComparer.CurrentCultureIgnoreCase).ToList()))
                .ToList();
        }

        /// <summary>The proof log line of an opened overview: the companion count of every section, zeros included.</summary>
        public static string ProofLine(IEnumerable<KeyValuePair<RosterSection, int>> counts)
        {
            var bySection = counts.ToDictionary(c => c.Key, c => c.Value);
            return "roster sections: " + string.Join(", ", new[]
            {
                RosterSection.LeadingParty, RosterSection.Governor, RosterSection.InMyParty, RosterSection.Elsewhere,
            }.Select(s => s + " " + (bySection.TryGetValue(s, out int n) ? n : 0)));
        }
    }
}
