using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC10 (slice M2b): a plan-managed party in a town buys only troops that lead to its plan, paid from the party's
    /// own gold, and vanilla's AI recruiting takes nobody for it.
    /// Setup: a second party of a hired companion sits in a friendly town of the plan culture, leader gold granted, wage
    /// limit off. Every notable's volunteer array of the town is saved and emptied; one notable (relation raised to the
    /// maximum between the clan leaders vanilla's effective-relation reads, so the base model allows all six slots) gets a mix: off-plan troops (a root of another culture) and the
    /// planned culture's root, which is on a path to the planned troop.
    /// (a) The decorated model returns -1 for the leader and the base value for <c>Hero.MainHero</c> (recruit screen) and
    /// for a lord of another clan.
    /// (b) Vanilla's AI entry <c>RecruitmentCampaignBehavior.OnBeforeSettlementEntered</c> (public; reached through the
    /// settlement-entry event in the game) runs 7 rounds of <c>CheckRecruiting</c> for the party: not one volunteer slot
    /// changes. Informational control: the same call without a plan (it may recruit nothing when vanilla's own gold
    /// conditions are not met; then (b) is weaker evidence and the log says so).
    /// (c) <c>MusterRecruiter.RecruitNow</c>: exactly the planned-path troops are recruited, the off-plan volunteers stay
    /// in the notable's slots, the party's gold drops by exactly the sum of vanilla recruitment costs, the player's gold
    /// is unchanged, one proof line per recruit.
    /// (e) The real event path: leaving and re-entering the town recruits again through <c>SettlementEntered</c>.
    /// (f) A party without gold buys nothing and logs one summary skip line per day, however often it is asked.
    /// (d) A party without a plan is not gated.
    /// Never saves; hires and destroys its own companion and party; restores volunteer arrays, the relation pair, gold, plan.
    /// </summary>
    public sealed class MusterRecruitScenario : IScenario
    {
        private const int GoldGrant = 500000;
        private const int Slots = 6;
        private const int PlannedSlots = 3;

        public string Id => "companion.muster-recruit";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            MusterService service = SuiteServices.MusterService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            MusterRecruiter recruiter = SuiteServices.MusterRecruiter;
            AllowanceBehavior allowance = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            RecruitmentCampaignBehavior vanilla = Campaign.Current.GetCampaignBehavior<RecruitmentCampaignBehavior>();
            bool wired = service != null && parties != null && recruiter != null && allowance != null && vanilla != null;
            ctx.Check("setup.recruit-services", wired,
                "MusterService, ClanPartyService, MusterRecruiter, AllowanceBehavior and RecruitmentCampaignBehavior available",
                wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            // Registration proof: the model on top of the chain is ours and names what it wraps.
            VolunteerModel model = Campaign.Current.Models.VolunteerModel;
            var planAware = model as PlanAwareVolunteerModel;
            ctx.Check("model.registered", planAware != null, typeof(PlanAwareVolunteerModel).FullName + " is Models.VolunteerModel",
                model != null ? model.GetType().FullName : "null");
            string wrapped = planAware != null ? planAware.WrappedModelTypeName : null;
            ctx.Check("model.wraps-a-model", !string.IsNullOrEmpty(wrapped), "the decorator wraps another volunteer model", wrapped ?? "null");
            string registration = CompanionFixture.ReadLogSince(0);
            bool registrationLine = registration != null && wrapped != null
                && registration.Split('\n').Any(l => l.Contains("plan-aware volunteer model registered, wraps " + wrapped));
            ctx.Check("log.registration-names-wrapped-model", registrationLine,
                "the log names the wrapped model: " + wrapped, registration == null ? "no mod log file" : (registrationLine ? "ok" : "not found"));
            if (planAware == null)
            {
                yield break;
            }

            VolunteerModel realBase = RealBase(planAware);

            // Plan: a culture whose first root has an upgrade target, with a friendly town; another culture's root is the off-plan troop.
            string cultureId = null;
            string rootId = null;
            string plannedId = null;
            Settlement town = null;
            foreach (string culture in service.CultureIds.OrderBy(c => c == "empire" ? 0 : 1))
            {
                IReadOnlyList<string> roots = service.Tree.GetRoots(culture);
                TroopNode root = roots.Count > 0 ? service.Tree.Get(roots[0]) : null;
                if (root == null || root.UpgradeTargetIds.Count == 0 || Troop(root.Id) == null || Troop(root.UpgradeTargetIds[0]) == null)
                {
                    continue;
                }

                Settlement candidate = Settlement.All.FirstOrDefault(s => s.IsTown && s.Culture != null && s.Culture.StringId == culture
                    && s.Town != null && !s.IsUnderSiege && !s.IsRaided && s.MapFaction != null
                    && !Hero.MainHero.MapFaction.IsAtWarWith(s.MapFaction) && s.Notables.Any(n => n.IsAlive && n.VolunteerTypes != null && n.VolunteerTypes.Length == Slots));
                if (candidate != null)
                {
                    cultureId = culture;
                    rootId = root.Id;
                    plannedId = root.UpgradeTargetIds[0];
                    town = candidate;
                    break;
                }
            }

            string offCulture = service.CultureIds.FirstOrDefault(c => c != cultureId && service.Tree.GetRoots(c).Count > 0 && Troop(service.Tree.GetRoots(c)[0]) != null);
            string offId = offCulture != null ? service.Tree.GetRoots(offCulture)[0] : null;
            bool ready = town != null && offId != null;
            ctx.Check("setup.plan-culture-and-town", ready,
                "a culture with a root -> upgrade target, a friendly town of it, and an off-plan root of another culture",
                ready ? cultureId + ": " + rootId + " -> " + plannedId + " in " + town.StringId + "; off-plan " + offId : "not found");
            if (!ready)
            {
                yield break;
            }

            CharacterObject rootTroop = Troop(rootId);
            CharacterObject offTroop = Troop(offId);
            Hero seeded = town.Notables.First(n => n.IsAlive && n.VolunteerTypes != null && n.VolunteerTypes.Length == Slots);

            // Everything restored in finally: volunteers of every notable of the town, the seeded notable's relation.
            var savedSlots = new Dictionary<Hero, CharacterObject[]>();
            foreach (Hero notable in town.Notables)
            {
                if (notable.VolunteerTypes != null)
                {
                    savedSlots[notable] = (CharacterObject[])notable.VolunteerTypes.Clone();
                }
            }

            Hero leader = CompanionFixture.Hire(ctx, "RecruitLeader");
            MobileParty party = null;
            int goldGranted = 0;
            int originalLimit = 0;
            bool limitChanged = false;
            bool relationChanged = false;
            int originalRelation = 0;
            Hero relationBuyer = null;
            Hero relationSeller = null;
            try
            {
                if (!CompanionFixture.CheckJoined(ctx, leader, "RecruitLeader"))
                {
                    goto cleanupChecks;
                }

                bool created = parties.CreatePartyFor(leader);
                ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
                if (!created)
                {
                    goto cleanupChecks;
                }

                yield return ScenarioStep.Ticks(1);

                party = leader.PartyBelongedTo;
                bool leads = party != null && party != MobileParty.MainParty && HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("setup.leader-of-second-party", leads, "leader leads an own party other than the main party", leads ? "ok" : "no");
                if (!leads)
                {
                    goto cleanupChecks;
                }

                // Everything below runs synchronously, so no vanilla tick can recruit between setup and the calls.
                allowance.RemovePlan(leader);
                originalLimit = party.PaymentLimit;
                party.SetWagePaymentLimit(Campaign.Current.Models.PartyWageModel.MaxWagePaymentLimit);
                limitChanged = true;
                GiveGoldAction.ApplyBetweenCharacters(null, leader, GoldGrant, true);
                goldGranted = GoldGrant;

                // Enter without a plan: the recruiter stays silent on this entry.
                if (party.CurrentSettlement != null)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                // No volunteers on offer during this entry (vanilla recruits for a party without a plan) and whatever it
                // still takes (tavern mercenaries) is taken back, so the party keeps its room for the recruit checks.
                ClearSlots(town);
                Dictionary<CharacterObject, int> entrySnapshot = Snapshot(party);
                EnterSettlementAction.ApplyForParty(party, town);
                Revert(party, entrySnapshot);
                bool inTown = party.CurrentSettlement == town;
                ctx.Check("setup.party-in-town", inTown, "the party is in " + town.StringId, party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "none");
                if (!inTown)
                {
                    goto cleanupChecks;
                }

                // Vanilla reads Hero.GetRelation -> DiplomacyModel.GetEffectiveRelation, which compares the two CLAN LEADERS
                // (the player for a companion of the player clan), not the two heroes. So the relation is raised between the
                // effective pair; setting it between the companion and the notable would change nothing the base model sees.
                Hero effectiveBuyer;
                Hero effectiveSeller;
                Campaign.Current.Models.DiplomacyModel.GetHeroesForEffectiveRelation(leader, seeded, out effectiveBuyer, out effectiveSeller);
                bool pairUsable = effectiveBuyer != null && effectiveSeller != null && effectiveBuyer != effectiveSeller;
                if (pairUsable)
                {
                    relationBuyer = effectiveBuyer;
                    relationSeller = effectiveSeller;
                    originalRelation = CharacterRelationManager.GetHeroRelation(relationBuyer, relationSeller);
                    CharacterRelationManager.SetHeroRelation(relationBuyer, relationSeller, 100);
                    relationChanged = true;
                }

                int effectiveRelation = leader.GetRelation(seeded);
                ctx.Check("setup.relation-raised", pairUsable && effectiveRelation >= 100,
                    "the leader's effective relation to the seeded notable is at the maximum (100)",
                    pairUsable ? "effective pair " + effectiveBuyer.Name + " / " + effectiveSeller.Name + ", effective relation " + effectiveRelation
                        : "no usable effective pair (" + (effectiveBuyer != null ? effectiveBuyer.Name.ToString() : "null") + " / "
                            + (effectiveSeller != null ? effectiveSeller.Name.ToString() : "null") + ")");
                if (!pairUsable || effectiveRelation < 100)
                {
                    goto cleanupChecks;
                }

                int baseMax = realBase.MaximumIndexHeroCanRecruitFromHero(leader, seeded);
                ctx.Check("setup.base-allows-all-slots", baseMax >= Slots, "the base model lets the leader recruit every slot of the seeded notable",
                    "base max index " + baseMax);

                // --- control first, no plan: vanilla itself must take volunteers, else phase b would prove nothing ---
                CharacterObject[] controlSeed = null;
                int takenWithoutPlan = 0;
                Dictionary<CharacterObject, int> controlSnapshot = Snapshot(party);
                for (int attempt = 1; attempt <= 5 && takenWithoutPlan == 0; attempt++)
                {
                    controlSeed = SeedVolunteers(town, seeded, offTroop, rootTroop);
                    vanilla.OnBeforeSettlementEntered(party, town, leader);
                    takenWithoutPlan = Enumerable.Range(0, Slots).Count(i => seeded.VolunteerTypes[i] == null);
                }

                Revert(party, controlSnapshot);
                ctx.Check("setup.vanilla-recruits-without-plan", takenWithoutPlan > 0,
                    "vanilla's AI takes at least one of the " + Slots + " volunteers for the party without a plan (else 'vanilla.takes-nobody' would pass vacuously)",
                    takenWithoutPlan + " taken (a failed precondition means vanilla's own gold, clan-gold or chance conditions kept it from recruiting here)");
                if (takenWithoutPlan == 0)
                {
                    goto cleanupChecks;
                }

                // The plan: the planned troop of the root's line. Off-plan check through the planner itself.
                var plan = new MusterPlan(cultureId, new Dictionary<string, int> { { plannedId, 30 } });
                bool stored = service.SetPlan(leader, plan);
                MusterPlan readBack;
                bool hasPlan = service.TryGetPlan(leader, out readBack) && readBack != null && readBack.GetTarget(plannedId) == 30;
                ctx.Check("setup.plan-stored", stored && hasPlan, "plan with " + plannedId + " x30 stored and readable", (stored && hasPlan) ? "ok" : "no");
                var planner = new MusterPlanner(service.Tree);
                bool offPlan = planner.RecruitList(plan, new Dictionary<string, int>(), new[] { offId }).Count == 0
                    && planner.RecruitList(plan, new Dictionary<string, int>(), new[] { rootId }).Count == 1;
                ctx.Check("setup.root-on-plan-off-troop-not", stored && hasPlan && offPlan,
                    rootId + " is on a path to " + plannedId + ", " + offId + " is not", offPlan ? "ok" : "no");
                if (!stored || !hasPlan || !offPlan)
                {
                    goto cleanupChecks;
                }

                // --- phase a: the model gate ---
                int gated = planAware.MaximumIndexHeroCanRecruitFromHero(leader, seeded);
                ctx.Check("model.leader-gated", gated == -1, "-1 for the leader of a plan-managed party", gated.ToString());
                int mainValue = planAware.MaximumIndexHeroCanRecruitFromHero(Hero.MainHero, seeded);
                int mainBase = realBase.MaximumIndexHeroCanRecruitFromHero(Hero.MainHero, seeded);
                ctx.Check("model.main-hero-unaffected", mainValue == mainBase, "Hero.MainHero gets the base value " + mainBase, mainValue.ToString());
                Hero otherLord = Hero.AllAliveHeroes.FirstOrDefault(h => h != null && h.Clan != null && h.Clan != Clan.PlayerClan
                    && h.PartyBelongedTo != null && h.PartyBelongedTo.LeaderHero == h);
                if (otherLord != null)
                {
                    int otherValue = planAware.MaximumIndexHeroCanRecruitFromHero(otherLord, seeded);
                    int otherBase = realBase.MaximumIndexHeroCanRecruitFromHero(otherLord, seeded);
                    ctx.Check("model.other-clan-unaffected", otherValue == otherBase, "a lord of another clan gets the base value " + otherBase, otherValue.ToString());
                }

                // --- seed the volunteers: off, planned, off, planned, off, planned ---
                CharacterObject[] seed = SeedVolunteers(town, seeded, offTroop, rootTroop);
                int cost = Campaign.Current.Models.PartyWageModel.GetTroopRecruitmentCost(rootTroop, leader).RoundedResultNumber;
                int mainGoldBefore = Hero.MainHero.Gold;
                ctx.Log("seeded " + seeded.Name + " in " + town.StringId + ": " + string.Join(", ", seed.Select(t => t.StringId))
                    + "; recruitment cost per " + rootId + " " + cost + ", trade gold " + party.PartyTradeGold);

                // --- phase b: vanilla's AI recruiting recruits nobody for the plan-managed party ---
                int room = party.Party.PartySizeLimit - party.Party.NumberOfAllMembers;
                ctx.Check("setup.room-for-recruits", room >= 2 * PlannedSlots,
                    "the party has room for the " + (2 * PlannedSlots) + " recruits of phases c and e", "room " + room);
                if (room < 2 * PlannedSlots)
                {
                    goto cleanupChecks;
                }

                seed = SeedVolunteers(town, seeded, offTroop, rootTroop);
                vanilla.OnBeforeSettlementEntered(party, town, leader);
                bool untouched = SameSlots(seeded, seed);
                ctx.Check("vanilla.takes-nobody", untouched, "after vanilla's 7 recruit rounds all six volunteer slots are unchanged (vanilla took " + takenWithoutPlan + " without the plan)",
                    untouched ? "unchanged" : string.Join(", ", seeded.VolunteerTypes.Select(t => t != null ? t.StringId : "null")));
                seed = SeedVolunteers(town, seeded, offTroop, rootTroop);

                // --- phase c: the recruiter ---
                int goldBefore = party.PartyTradeGold;
                int rootBefore = party.MemberRoster.GetTroopCount(rootTroop);
                int offBefore = party.MemberRoster.GetTroopCount(offTroop);
                long logOffset = CompanionFixture.LogLength();
                int bought = recruiter.RecruitNow(party, town);
                int rootAfter = party.MemberRoster.GetTroopCount(rootTroop);
                int offAfter = party.MemberRoster.GetTroopCount(offTroop);
                ctx.Check("recruit.count", bought == PlannedSlots && rootAfter - rootBefore == PlannedSlots,
                    PlannedSlots + " planned-path troops recruited", "returned " + bought + ", " + rootId + " " + rootBefore + " -> " + rootAfter);
                ctx.Check("recruit.off-plan-not-bought", offAfter == offBefore, offId + " count unchanged at " + offBefore, offBefore + " -> " + offAfter);
                bool offLeft = Enumerable.Range(0, Slots).All(i => (i % 2 == 0) == (seeded.VolunteerTypes[i] == seed[i]) && (i % 2 == 0 || seeded.VolunteerTypes[i] == null));
                ctx.Check("recruit.slots", offLeft, "off-plan volunteers (slots 0, 2, 4) stay, planned ones (1, 3, 5) are taken",
                    string.Join(", ", seeded.VolunteerTypes.Select(t => t != null ? t.StringId : "null")));
                int goldAfter = party.PartyTradeGold;
                ctx.Check("recruit.party-gold-exact", goldBefore - goldAfter == PlannedSlots * cost,
                    "party gold dropped by " + PlannedSlots + " x " + cost + " = " + (PlannedSlots * cost), (goldBefore - goldAfter).ToString());
                ctx.Check("recruit.player-gold-unchanged", Hero.MainHero.Gold == mainGoldBefore,
                    "the player's gold is unchanged (" + mainGoldBefore + ")", Hero.MainHero.Gold.ToString());
                ctx.Check("log.recruit-lines", CountLines(logOffset, leader, "recruit from") == PlannedSlots,
                    PlannedSlots + " 'muster <leader>: recruit from ...' lines", CountLines(logOffset, leader, "recruit from").ToString());

                // --- phase e: the real settlement-entry event ---
                SeedVolunteers(town, seeded, offTroop, rootTroop);
                LeaveSettlementAction.ApplyForParty(party);
                int rootBeforeEvent = party.MemberRoster.GetTroopCount(rootTroop);
                EnterSettlementAction.ApplyForParty(party, town);
                int rootAfterEvent = party.MemberRoster.GetTroopCount(rootTroop);
                bool eventSlots = Enumerable.Range(0, Slots).All(i => i % 2 == 0 ? seeded.VolunteerTypes[i] == offTroop : seeded.VolunteerTypes[i] == null);
                ctx.Check("event.recruits-on-entry", rootAfterEvent - rootBeforeEvent == PlannedSlots && eventSlots,
                    "entering the town recruits the " + PlannedSlots + " planned-path volunteers through SettlementEntered and leaves the off-plan ones",
                    rootId + " " + rootBeforeEvent + " -> " + rootAfterEvent + ", slots "
                    + string.Join(", ", seeded.VolunteerTypes.Select(t => t != null ? t.StringId : "null")));

                // --- phase f: no gold -> nothing bought, one summary skip line per day ---
                SeedVolunteers(town, seeded, offTroop, rootTroop);
                if (leader.Gold > 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(leader, null, leader.Gold, true);
                }

                long skipOffset = CompanionFixture.LogLength();
                int none1 = recruiter.RecruitNow(party, town);
                int none2 = recruiter.RecruitNow(party, town);
                int skipLines = CountLines(skipOffset, leader, "no recruit in") ;
                int goldLines = CountLines(skipOffset, leader, "no recruit in " + town.Name + ": " + RecruitBuyList.ReasonGold);
                ctx.Check("nogold.buys-nothing", none1 == 0 && none2 == 0,
                    "without gold nothing is bought", "returned " + none1 + "/" + none2 + ", party gold " + party.PartyTradeGold);
                ctx.Check("log.skip-line-once-per-day", skipLines == 1 && goldLines == 1, "one 'no recruit in <town>: " + RecruitBuyList.ReasonGold + "' line for the repeated visits of the day", skipLines + " skip line(s), " + goldLines + " with the gold reason");

                // --- phase s: a shares plan (Mode 1) drives gate and recruiter through its resolved targets ---
                GiveGoldAction.ApplyBetweenCharacters(null, leader, GoldGrant, true);
                SharesRecruitPhase(ctx, service, allowance, recruiter, planAware, leader, party, town, seeded, cultureId, rootId);

                // --- phase d: no plan -> not gated, recruiter silent ---
                allowance.RemovePlan(leader);
                int free = planAware.MaximumIndexHeroCanRecruitFromHero(leader, seeded);
                int freeBase = realBase.MaximumIndexHeroCanRecruitFromHero(leader, seeded);
                ctx.Check("noplan.not-gated", free == freeBase && free >= 0, "without a plan the leader gets the base value " + freeBase, free.ToString());
                CharacterObject[] silentSeed = SeedVolunteers(town, seeded, offTroop, rootTroop);
                int silent = recruiter.RecruitNow(party, town);
                ctx.Check("noplan.recruiter-silent", silent == 0 && SameSlots(seeded, silentSeed),
                    "the recruiter buys nothing without a plan", "returned " + silent);
            }
            finally
            {
                // Independent steps: a throw in one must not skip the next.
                try
                {
                    foreach (KeyValuePair<Hero, CharacterObject[]> kv in savedSlots)
                    {
                        if (kv.Key.VolunteerTypes != null && kv.Value.Length == kv.Key.VolunteerTypes.Length)
                        {
                            Array.Copy(kv.Value, kv.Key.VolunteerTypes, kv.Value.Length);
                        }
                    }
                }
                finally
                {
                    try
                    {
                        if (relationChanged)
                        {
                            CharacterRelationManager.SetHeroRelation(relationBuyer, relationSeller, originalRelation);
                        }
                    }
                    finally
                    {
                        Restore(allowance, behavior, leader, party, goldGranted, limitChanged ? originalLimit : -1);
                    }
                }
            }

            cleanupChecks:
            ctx.Log("cleanup checks");
            bool slotsBack = savedSlots.All(kv => kv.Key.VolunteerTypes != null && kv.Key.VolunteerTypes.SequenceEqual(kv.Value));
            ctx.Check("cleanup.volunteers-restored", slotsBack, "every notable's volunteer array of " + town.StringId + " is back as found", slotsBack ? "ok" : "differs");
            bool gone = leader == null || (leader.Clan != Clan.PlayerClan && !behavior.HasProfile(leader));
            ctx.Check("cleanup.companion-removed", gone, "the hired companion left the clan and has no profile", gone ? "ok" : "still present");
            bool partyGone = party == null || !party.IsActive;
            ctx.Check("cleanup.party-gone", partyGone, "the second party is destroyed", partyGone ? "ok" : "still active");
            MusterPlan leftover;
            bool planGone = !allowance.TryGetPlan(leader, out leftover) || leftover == null;
            ctx.Check("cleanup.plan-removed", planGone, "no plan stored for the removed leader", planGone ? "ok" : "still stored");
        }

        /// <summary>
        /// Mode 1: one class at full weight; the culture root leads to it, another troop of the culture does not. The
        /// recruiter buys the root volunteers only. Removes the plan again.
        /// </summary>
        private static void SharesRecruitPhase(
            IScenarioContext ctx,
            MusterService service,
            AllowanceBehavior allowance,
            MusterRecruiter recruiter,
            PlanAwareVolunteerModel model,
            Hero leader,
            MobileParty party,
            Settlement town,
            Hero seeded,
            string cultureId,
            string rootId)
        {
            TroopClass wantedClass;
            string unwantedId;
            bool found = MusterSharesRig.TryFindOffClass(service, cultureId, rootId, out wantedClass, out unwantedId);
            ctx.Check("shares.setup-off-class-troop", found,
                "a class " + rootId + " leads to and a troop of " + cultureId + " that does not",
                found ? wantedClass + ", off-class " + unwantedId : "none");
            if (!found)
            {
                return;
            }

            allowance.RemovePlan(leader);
            MusterSharesRig.ClearTroops(party);
            long logOffset = CompanionFixture.LogLength();
            if (!MusterSharesRig.SetAndCheckPlan(ctx, service, leader, cultureId, wantedClass, logOffset))
            {
                return;
            }

            int gated = model.MaximumIndexHeroCanRecruitFromHero(leader, seeded);
            ctx.Check("shares.leader-gated", gated == -1, "-1 for the leader of a shares-managed party", gated.ToString());

            CharacterObject root = Troop(rootId);
            CharacterObject unwanted = Troop(unwantedId);
            SeedVolunteers(town, seeded, unwanted, root);
            int rootBefore = party.MemberRoster.GetTroopCount(root);
            int unwantedBefore = party.MemberRoster.GetTroopCount(unwanted);
            int bought = recruiter.RecruitNow(party, town);
            int rootAfter = party.MemberRoster.GetTroopCount(root);
            int unwantedAfter = party.MemberRoster.GetTroopCount(unwanted);
            bool slots = Enumerable.Range(0, Slots).All(i => i % 2 == 0 ? seeded.VolunteerTypes[i] == unwanted : seeded.VolunteerTypes[i] == null);
            ctx.Check("shares.recruits-wanted-only",
                bought == PlannedSlots && rootAfter - rootBefore == PlannedSlots && unwantedAfter == unwantedBefore && slots,
                PlannedSlots + " x " + rootId + " recruited, " + unwantedId + " stays in the notable's slots",
                "returned " + bought + ", " + rootId + " " + rootBefore + " -> " + rootAfter + ", " + unwantedId + " "
                + unwantedBefore + " -> " + unwantedAfter);
            allowance.RemovePlan(leader);
        }

        /// <summary>Clears every notable's slots in the town, then fills the seeded notable with off, planned, off, planned, off, planned. Returns the array written.</summary>
        private static CharacterObject[] SeedVolunteers(Settlement town, Hero seeded, CharacterObject off, CharacterObject planned)
        {
            foreach (Hero notable in town.Notables)
            {
                if (notable.VolunteerTypes != null)
                {
                    Array.Clear(notable.VolunteerTypes, 0, notable.VolunteerTypes.Length);
                }
            }

            var seed = new CharacterObject[Slots];
            for (int i = 0; i < Slots; i++)
            {
                seed[i] = i % 2 == 0 ? off : planned;
                seeded.VolunteerTypes[i] = seed[i];
            }

            return seed;
        }

        private static void ClearSlots(Settlement town)
        {
            foreach (Hero notable in town.Notables)
            {
                if (notable.VolunteerTypes != null)
                {
                    Array.Clear(notable.VolunteerTypes, 0, notable.VolunteerTypes.Length);
                }
            }
        }

        /// <summary>Counts of the party's non-hero troops.</summary>
        private static Dictionary<CharacterObject, int> Snapshot(MobileParty party)
        {
            var counts = new Dictionary<CharacterObject, int>();
            foreach (TroopRosterElement element in party.MemberRoster.GetTroopRoster())
            {
                if (element.Character != null && !element.Character.IsHero && element.Number > 0)
                {
                    counts[element.Character] = element.Number;
                }
            }

            return counts;
        }

        /// <summary>Takes back every non-hero troop the party gained since the snapshot.</summary>
        private static void Revert(MobileParty party, Dictionary<CharacterObject, int> snapshot)
        {
            foreach (KeyValuePair<CharacterObject, int> now in Snapshot(party))
            {
                int before;
                snapshot.TryGetValue(now.Key, out before);
                if (now.Value > before)
                {
                    party.MemberRoster.AddToCounts(now.Key, before - now.Value);
                }
            }
        }

        private static bool SameSlots(Hero notable, CharacterObject[] expected)
        {
            for (int i = 0; i < expected.Length; i++)
            {
                if (notable.VolunteerTypes[i] != expected[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static int CountLines(long offset, Hero leader, string marker)
        {
            string appended = CompanionFixture.ReadLogSince(offset);
            return appended == null ? -1 : appended.Split('\n').Count(l => l.Contains("muster " + leader.Name + ":") && l.Contains(marker));
        }

        /// <summary>The model this decorator wraps (vanilla's or another mod's), read from its protected BaseModel; falls back to vanilla's default model.</summary>
        private static VolunteerModel RealBase(PlanAwareVolunteerModel model)
        {
            for (Type t = model.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo property = t.GetProperty("BaseModel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                var value = property != null ? property.GetValue(model, null) as VolunteerModel : null;
                if (value != null)
                {
                    return value;
                }
            }

            return new TaleWorlds.CampaignSystem.GameComponents.DefaultVolunteerModel();
        }

        private static CharacterObject Troop(string id)
        {
            return MBObjectManager.Instance.GetObject<CharacterObject>(id);
        }

        /// <summary>Takes back granted gold and the wage limit, destroys the party (and with it the test troops) and removes the hired hero and its plan. Synchronous, runs in finally.</summary>
        private static void Restore(
            AllowanceBehavior allowance,
            CompanionSuiteBehavior behavior,
            Hero leader,
            MobileParty party,
            int goldGranted,
            int originalLimit)
        {
            if (leader != null)
            {
                allowance.RemovePlan(leader);
                if (goldGranted > 0)
                {
                    int takeBack = Math.Min(goldGranted, leader.Gold);
                    if (takeBack > 0)
                    {
                        GiveGoldAction.ApplyBetweenCharacters(leader, null, takeBack, true);
                    }
                }
            }

            if (party != null && party != MobileParty.MainParty && party.IsActive)
            {
                if (originalLimit >= 0)
                {
                    party.SetWagePaymentLimit(originalLimit);
                }

                if (party.CurrentSettlement != null)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                DestroyPartyAction.Apply(null, party);
            }

            if (leader != null)
            {
                if (leader.Clan == Clan.PlayerClan)
                {
                    RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, leader);
                }

                behavior.RemoveProfile(leader);
            }
        }
    }
}
