using System;
using System.Collections.Generic;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Buys the volunteers a plan-managed party's muster plan wants (D8). Vanilla's AI recruiting takes nobody for such a
    /// party (<see cref="PlanAwareVolunteerModel"/>); on settlement entry this takes over: the volunteers of every notable
    /// below the base model's index limit are the offer, <see cref="RecruitBuyList"/> decides (plan picks, vanilla's
    /// pre-checks, running gold / wage / size), and each buy replays vanilla's <c>ApplyInternal</c> for a volunteer:
    /// cost from <c>PartyWageModel.GetTroopRecruitmentCost</c>, <c>GiveGoldAction</c> from the leader (the party's own gold,
    /// D6), slot cleared, troop added, <c>OnTroopRecruited</c> dispatched.
    /// </summary>
    public sealed class MusterRecruiter
    {
        private const int MaxRememberedLines = 2000;

        // Per party and campaign day: a repeated visit with the same outcome stays silent in the proof log.
        private readonly HashSet<string> _logged = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The registered volunteer decorator, set at module init; gives the base model's index limit. Null = the recruiter does nothing.</summary>
        public PlanAwareVolunteerModel VolunteerModel { get; set; }

        /// <summary>Set at module init; told about every recruit so the recruitment-trip clock starts over. Null = not told.</summary>
        public TripService Trips { get; set; }

        private const string StarvingReason = "party is starving";

        /// <summary>
        /// Daily pass: a plan-managed party that stays in a settlement recruits there too (vanilla recruits every hour
        /// while a party is inside; its AI recruiting is gated to nothing for these parties).
        /// </summary>
        public void RunDaily()
        {
            if (Clan.PlayerClan == null)
            {
                return;
            }

            var parties = new List<MobileParty>();
            foreach (WarPartyComponent component in Clan.PlayerClan.WarPartyComponents)
            {
                MobileParty party = component.MobileParty;
                if (party != null && party.CurrentSettlement != null)
                {
                    parties.Add(party);
                }
            }

            foreach (MobileParty party in parties)
            {
                RecruitNow(party, party.CurrentSettlement);
            }
        }

        /// <summary>
        /// Recruits for the party in the settlement when it is plan-managed; returns the number of troops bought.
        /// Mirrors vanilla's entry conditions (no map event, hostile or raided settlements are skipped).
        /// </summary>
        public int RecruitNow(MobileParty party, Settlement settlement)
        {
            if (party == null || settlement == null || party == MobileParty.MainParty || VolunteerModel == null)
            {
                return 0;
            }

            Hero leader = party.LeaderHero;
            MobileParty managed;
            MusterPlan plan;
            if (!PlanAwareVolunteerModel.TryGetManaged(leader, out managed, out plan) || managed != party || !party.IsActive)
            {
                return 0;
            }

            if (party.MapEvent != null || settlement.IsRaided || settlement.IsUnderRaid)
            {
                return 0;
            }

            if (party.Party.IsStarving)
            {
                LogSkip(party, leader, settlement, StarvingReason, 0, 0); // vanilla recruits nothing for a starving party
                return 0;
            }

            if (!settlement.IsVillage)
            {
                IFaction faction = settlement.MapFaction;
                if (faction == null || faction.IsAtWarWith(party.MapFaction))
                {
                    return 0;
                }
            }

            MusterService service = SuiteServices.MusterService;
            if (service == null || service.Tree == null)
            {
                return 0;
            }

            var planner = new MusterPlanner(service.Tree);
            IReadOnlyDictionary<string, int> counts = service.GetPartyCounts(leader);
            bool deficit = false;
            foreach (KeyValuePair<string, int> d in planner.Deficits(plan, counts))
            {
                deficit |= d.Value > 0;
            }

            if (!deficit)
            {
                return 0; // the plan is met: nothing to buy, nothing to log
            }

            var wages = Campaign.Current.Models.PartyWageModel;
            var notables = new List<Hero>(settlement.Notables);
            var offers = new List<VolunteerOffer>();
            foreach (Hero notable in notables)
            {
                CharacterObject[] slots = notable != null ? notable.VolunteerTypes : null;
                if (slots == null || !notable.IsAlive)
                {
                    continue;
                }

                int max = VolunteerModel.BaseMaximumIndex(leader, notable);
                for (int i = 0; i < slots.Length && i < max; i++)
                {
                    CharacterObject troop = slots[i];
                    if (troop == null)
                    {
                        continue;
                    }

                    offers.Add(new VolunteerOffer(notable.StringId, true, i, max, troop.StringId,
                        wages.GetTroopRecruitmentCost(troop, leader).RoundedResultNumber, wages.GetCharacterWage(troop)));
                }
            }

            var state = new RecruitPartyState(party.PartyTradeGold, party.GetAvailableWageBudget(),
                party.Party.NumberOfAllMembers, party.Party.PartySizeLimit, party.IsWageLimitExceeded());
            RecruitBuyResult result = RecruitBuyList.Decide(planner, plan, counts, offers, state);

            int recruited = 0;
            foreach (VolunteerOffer offer in result.Buy)
            {
                Hero notable = notables.Find(n => n != null && n.StringId == offer.NotableId);
                CharacterObject troop = notable != null && notable.IsAlive && notable.VolunteerTypes != null
                    && offer.Index < notable.VolunteerTypes.Length ? notable.VolunteerTypes[offer.Index] : null;
                if (troop == null || troop.StringId != offer.TroopId)
                {
                    continue; // the slot changed under us (another listener): never buy what was not offered
                }

                int before = party.MemberRoster.GetTroopCount(troop);
                GiveGoldAction.ApplyBetweenCharacters(leader, null, offer.Cost, true);
                notable.VolunteerTypes[offer.Index] = null;
                party.AddElementToMemberRoster(troop, 1);
                CampaignEventDispatcher.Instance.OnTroopRecruited(leader, settlement, notable, troop, 1);
                recruited++;
                LogRecruit(party, leader, settlement, notable, troop, offer.Cost, before);
            }

            if (recruited > 0 && Trips != null)
            {
                Trips.NoteRecruited(leader);
            }

            if (recruited == 0)
            {
                LogNothing(party, leader, settlement, result, offers.Count);
            }

            return recruited;
        }

        private void LogRecruit(MobileParty party, Hero leader, Settlement settlement, Hero notable, CharacterObject troop, int cost, int before)
        {
            SuiteLog.Decision("muster", Name(leader),
                "troop " + troop.StringId + ", cost " + cost,
                "recruit from " + Name(notable) + " in " + Name(settlement),
                before.ToString(), (before + 1).ToString());
            SuiteLog.Count("muster", ProofOutcome.Changed);
        }

        /// <summary>One summary line per party, settlement, day and reason when the plan wanted something but nothing was bought.</summary>
        private void LogNothing(MobileParty party, Hero leader, Settlement settlement, RecruitBuyResult result, int offered)
        {
            string reason;
            if (result.Skipped.Count > 0)
            {
                reason = result.Skipped[0].Reason;
            }
            else if (result.Picks == 0 && result.EligibleOffers > 0)
            {
                reason = "no matching volunteer";
            }
            else
            {
                return; // nothing offered at all, or the plan has no deficit: not worth a line
            }

            LogSkip(party, leader, settlement, reason, offered, result.EligibleOffers);
        }

        private void LogSkip(MobileParty party, Hero leader, Settlement settlement, string reason, int offered, int eligible)
        {
            string key = (int)CampaignTime.Now.ToDays + "|" + party.StringId + "|" + settlement.StringId + "|" + reason;
            if (_logged.Count >= MaxRememberedLines)
            {
                _logged.Clear();
            }

            if (_logged.Add(key))
            {
                SuiteLog.Decision("muster", Name(leader), offered + " volunteer(s), " + eligible + " available",
                    "no recruit in " + Name(settlement) + ": " + reason, null, null);
                SuiteLog.Count("muster", ProofOutcome.Skipped);
            }
        }

        private static string Name(Hero hero)
        {
            return hero == null ? "?" : (hero.Name != null ? hero.Name.ToString() : hero.StringId);
        }

        private static string Name(Settlement settlement)
        {
            return settlement.Name != null ? settlement.Name.ToString() : settlement.StringId;
        }
    }
}
