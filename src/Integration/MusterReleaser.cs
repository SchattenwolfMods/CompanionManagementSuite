using System;
using System.Collections.Generic;
using CompanionSuite.Config;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Optional release of unwanted troops (D9): weekly, a plan-managed party that is at its size limit lets go of troops that are
    /// on no path to its muster plan, lowest tier first, at most the configured number per week (<see cref="MusterPlanner.ReleaseList"/>).
    /// Executed like vanilla's desertion: the units leave the member roster (healthy ones first) and
    /// <c>OnTroopsDeserted</c> is dispatched. Irreversible, so it is off by default (<see cref="MusterSettings.ReleaseUnwantedTroops"/>).
    /// The per-party weekly count is not saved: a reload inside the same week lets a party release up to the cap once more.
    /// </summary>
    public sealed class MusterReleaser
    {
        private const double DaysPerWeek = 7;

        // Released so far, by party id: the week it counts for (campaign day / 7) and the number.
        private readonly Dictionary<string, WeekCount> _released = new Dictionary<string, WeekCount>(StringComparer.Ordinal);

        private sealed class WeekCount
        {
            public int Week;
            public int Count;
        }

        /// <summary>Weekly pass over the player clan's parties; returns the number of troops released in total.</summary>
        public int RunWeekly()
        {
            if (Clan.PlayerClan == null)
            {
                return 0;
            }

            // Irreversible and reads the MCM values: make sure they are current, like the other rounds do.
            SettingsBridge.Apply();
            if (!MusterSettings.Current.ReleaseUnwantedTroops)
            {
                return 0;
            }

            var parties = new List<MobileParty>();
            foreach (WarPartyComponent component in Clan.PlayerClan.WarPartyComponents)
            {
                if (component.MobileParty != null && !parties.Contains(component.MobileParty))
                {
                    parties.Add(component.MobileParty);
                }
            }

            // Forget the weekly counts of parties that no longer exist.
            var gone = new List<string>();
            foreach (string id in _released.Keys)
            {
                if (!parties.Exists(p => p.StringId == id))
                {
                    gone.Add(id);
                }
            }

            foreach (string id in gone)
            {
                _released.Remove(id);
            }

            int total = 0;
            foreach (MobileParty party in parties)
            {
                try
                {
                    total += ReleaseNow(party);
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("muster release " + party.StringId, ex);
                    SuiteLog.Count("muster", ProofOutcome.Failed);
                }
            }

            return total;
        }

        /// <summary>
        /// Releases for one party when it is plan-managed and the setting is on; returns the number released. Within one campaign
        /// week the cap counts across calls.
        /// </summary>
        public int ReleaseNow(MobileParty party)
        {
            MusterSettings settings = MusterSettings.Current;
            if (party == null || !settings.ReleaseUnwantedTroops || !party.IsActive)
            {
                return 0;
            }

            // Troops leave for good: never in a battle, a siege or a besieging camp (the trips use the same guard).
            if (party.MapEvent != null || party.SiegeEvent != null || party.BesiegerCamp != null
                || party.BesiegedSettlement != null)
            {
                return 0;
            }

            Hero leader = party.LeaderHero;
            MobileParty managed;
            MusterPlan plan;
            MusterService service = SuiteServices.MusterService;
            if (service == null || service.Tree == null
                || !PlanAwareVolunteerModel.TryGetManaged(leader, out managed, out plan) || managed != party)
            {
                return 0;
            }

            int week = (int)Math.Floor(CampaignTime.Now.ToDays / DaysPerWeek);
            WeekCount done;
            if (!_released.TryGetValue(party.StringId, out done) || done.Week != week)
            {
                done = new WeekCount { Week = week };
                _released[party.StringId] = done;
            }

            int size = party.Party.NumberOfAllMembers;
            IReadOnlyList<string> picks = new MusterPlanner(service.Tree).ReleaseList(
                plan, service.GetPartyCounts(leader), size, party.Party.PartySizeLimit, done.Count, settings);
            if (picks.Count == 0)
            {
                return 0;
            }

            var perTroop = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (string id in picks)
            {
                int n;
                perTroop.TryGetValue(id, out n);
                perTroop[id] = n + 1;
            }

            TroopRoster released = TroopRoster.CreateDummyTroopRoster();
            int total = 0;
            foreach (KeyValuePair<string, int> pick in perTroop)
            {
                int number = 0;
                int wounded = 0;
                CharacterObject character = null;
                foreach (TroopRosterElement element in party.MemberRoster.GetTroopRoster())
                {
                    if (element.Character != null && element.Character.StringId == pick.Key)
                    {
                        character = element.Character;
                        number = element.Number;
                        wounded = element.WoundedNumber;
                        break;
                    }
                }

                int count = Math.Min(pick.Value, number);
                if (character == null || count <= 0)
                {
                    continue;
                }

                int woundedPart = MusterPlanner.WoundedPartOfRelease(count, number, wounded);
                party.MemberRoster.AddToCounts(character, -count, false, -woundedPart);
                released.AddToCounts(character, count, false, woundedPart);
                total += count;
                SuiteLog.Decision("muster", Name(leader),
                    "party full " + size + "/" + party.Party.PartySizeLimit + ", " + pick.Key + " is on no path to the plan, week " + (done.Count + total) + "/" + settings.MaxReleasedPerWeek,
                    "release " + count + " x " + pick.Key + " (" + woundedPart + " wounded)",
                    number.ToString(), (number - count).ToString());
                SuiteLog.Count("muster", ProofOutcome.Changed);
            }

            if (total > 0)
            {
                done.Count += total;
                CampaignEventDispatcher.Instance.OnTroopsDeserted(party, released);
            }

            return total;
        }

        private static string Name(Hero hero)
        {
            return hero == null ? "?" : (hero.Name != null ? hero.Name.ToString() : hero.StringId);
        }
    }
}
