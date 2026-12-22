using System;
using System.Collections;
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
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC9 (slice M2a): a plan-managed party upgrades its troops only along the planned branch. A recruit with two
    /// or more upgrade branches (from the troop tree) gets plenty of experience, the leader plenty of gold and the
    /// party an unlimited wage. The PLANNED branch is the one vanilla's own weights rate LOWEST for this leader
    /// (<c>BaseModel.GetUpgradeChanceForTroopUpgrade</c>, 1 against 9999), so vanilla alone would pick another branch
    /// and the scenario can only pass through the decorator. Vanilla's upgrade entry
    /// (<c>PartyUpgraderCampaignBehavior.UpgradeReadyTroops</c>, public; the daily tick and the end of a battle call
    /// it) then moves units to the planned branch only.
    /// Block path: vanilla's private <c>GetPossibleUpgradeTargets</c> (the candidate list after the xp, wage-limit,
    /// trade-gold and bandit filters; reached by reflection because it is private and is the only place that holds
    /// the real filter result) is compared per branch with <c>PlanAwareTroopUpgradeModel.FeasibleUnits</c> with the
    /// leader's gold at 0 and with a wage limit that fits one branch but not the other; whenever the decorator says
    /// upgradeable, the planned branch must be in vanilla's list. A plan whose troops no branch leads to blocks the
    /// troop. Control: with the plan removed the same party upgrades as vanilla (the troop is not blocked).
    /// Never saves; hires and destroys its own companion and party; restores gold, wage limit and plan.
    /// </summary>
    public sealed class MusterUpgradeScenario : IScenario
    {
        private const int UnitCount = 12;
        private const int XpPerUnit = 100000;
        private const int GoldGrant = 500000;

        public string Id => "companion.muster-upgrade";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            MusterService service = SuiteServices.MusterService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            AllowanceBehavior allowance = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            PartyUpgraderCampaignBehavior upgrader = Campaign.Current.GetCampaignBehavior<PartyUpgraderCampaignBehavior>();
            MethodInfo possibleTargets = typeof(PartyUpgraderCampaignBehavior).GetMethod(
                "GetPossibleUpgradeTargets", BindingFlags.Instance | BindingFlags.NonPublic);
            bool wired = service != null && parties != null && allowance != null && upgrader != null && possibleTargets != null;
            ctx.Check("setup.upgrade-services", wired,
                "MusterService, ClanPartyService, AllowanceBehavior, PartyUpgraderCampaignBehavior and its GetPossibleUpgradeTargets available",
                wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            // Registration proof: the model on top of the chain is ours and names what it wraps.
            PartyTroopUpgradeModel model = Campaign.Current.Models.PartyTroopUpgradeModel;
            var planAware = model as PlanAwareTroopUpgradeModel;
            ctx.Check("model.registered", planAware != null, typeof(PlanAwareTroopUpgradeModel).FullName + " is Models.PartyTroopUpgradeModel",
                model != null ? model.GetType().FullName : "null");
            string wrapped = planAware != null ? planAware.WrappedModelTypeName : null;
            ctx.Check("model.wraps-a-model", !string.IsNullOrEmpty(wrapped), "the decorator wraps another upgrade model", wrapped ?? "null");
            ctx.Log("PartyTroopUpgradeModel wraps " + (wrapped ?? "null")
                + " (NavalDLC's model is expected here when NavalDLC is loaded)");
            if (planAware == null)
            {
                yield break;
            }

            // The troop: a low-tier node with two upgrade branches, from the first culture that has one.
            TroopNode source = null;
            string cultureId = null;
            foreach (string culture in OrderedCultures(service))
            {
                source = TroopLines.Collect(service.Tree, culture)
                    .Where(n => n.UpgradeTargetIds.Count >= 2 && Branches(Troop(n.Id)) != null)
                    .OrderBy(n => WageSpread(Troop(n.Id)) ? 0 : 1).ThenBy(n => n.Tier).ThenBy(n => n.Id, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (source != null)
                {
                    cultureId = culture;
                    break;
                }
            }

            ctx.Check("setup.branching-troop", source != null, "a troop with two upgrade branches exists in the tree",
                source != null ? source.Id + " (tier " + source.Tier + ") -> " + string.Join(", ", source.UpgradeTargetIds)
                    + "; wage spread between branches " + WageSpread(Troop(source.Id)) : "none");
            if (source == null)
            {
                yield break;
            }

            CharacterObject sourceTroop = Troop(source.Id);
            CharacterObject[] branches = Branches(sourceTroop);

            Hero leader = CompanionFixture.Hire(ctx, "UpgradeLeader");
            MobileParty party = null;
            int goldGranted = 0;
            int originalLimit = 0;
            bool limitChanged = false;
            try
            {
                if (!CompanionFixture.CheckJoined(ctx, leader, "UpgradeLeader"))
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

                // Everything below runs synchronously, so no vanilla daily tick can upgrade between setup and the calls.
                // A hired wanderer may prefer a formation neither branch leads to, which ties both at 1. Without a
                // preference vanilla always rates exactly one branch higher.
                leader.PreferredUpgradeFormation = TaleWorlds.Core.FormationClass.NumberOfAllFormations;
                // Plan the branch vanilla's own weights rate LOWEST (ties: the last), so vanilla alone would not pick it.
                PartyTroopUpgradeModel realBase = RealBase(planAware);
                ctx.Check("setup.base-model-resolved", realBase != null, "the decorator's BaseModel is found by reflection",
                    realBase != null ? realBase.GetType().FullName : "BaseModel property not found");
                if (realBase == null)
                {
                    goto cleanupChecks;
                }

                // All weights are measured first: comparing while filling would read slots not measured yet (default 0).
                float[] baseWeights = new float[branches.Length];
                for (int i = 0; i < branches.Length; i++)
                {
                    baseWeights[i] = realBase.GetUpgradeChanceForTroopUpgrade(party.Party, sourceTroop, i);
                }

                int plannedIdx = branches.Length - 1;
                for (int i = 0; i < branches.Length; i++)
                {
                    if (baseWeights[i] <= baseWeights[plannedIdx])
                    {
                        plannedIdx = i;
                    }
                }

                bool weightsDiffer = baseWeights.Any(w => w > baseWeights[plannedIdx]);
                ctx.Check("setup.planned-is-vanilla-loser", weightsDiffer,
                    "the planned branch has a lower vanilla weight than another branch (vanilla alone would not pick it)",
                    string.Join(", ", branches.Select((b, i) => b.StringId + "=" + baseWeights[i]))
                    + "; base " + realBase.GetType().FullName);
                if (!weightsDiffer)
                {
                    goto cleanupChecks;
                }

                string plannedId = branches[plannedIdx].StringId;
                CharacterObject plannedTroop = branches[plannedIdx];
                allowance.RemovePlan(leader);
                var plan = new MusterPlan(cultureId, new Dictionary<string, int> { { plannedId, 30 } });
                bool stored = service.SetPlan(leader, plan);
                MusterPlan readBack;
                bool hasPlan = service.TryGetPlan(leader, out readBack) && readBack != null && readBack.GetTarget(plannedId) == 30;
                ctx.Check("setup.plan-stored", stored && hasPlan, "plan with " + plannedId + " x30 stored and readable", (stored && hasPlan) ? "ok" : "no");
                if (!stored || !hasPlan)
                {
                    goto cleanupChecks;
                }

                // The first chance query of the day writes the redirect line, so the offset is taken before these probes.
                long logOffset = CompanionFixture.LogLength();
                float plannedChance = planAware.GetUpgradeChanceForTroopUpgrade(party.Party, sourceTroop, plannedIdx);
                var otherChances = new List<string>();
                bool othersZero = true;
                for (int i = 0; i < branches.Length; i++)
                {
                    if (i == plannedIdx)
                    {
                        continue;
                    }

                    float c = planAware.GetUpgradeChanceForTroopUpgrade(party.Party, sourceTroop, i);
                    othersZero &= c == 0f;
                    otherChances.Add(branches[i].StringId + "=" + c);
                }

                ctx.Check("chance.planned-positive-others-zero", plannedChance > 0f && othersZero,
                    plannedId + " weight > 0, every other branch 0",
                    plannedId + "=" + plannedChance + ", " + string.Join(", ", otherChances));

                originalLimit = party.PaymentLimit;
                party.SetWagePaymentLimit(Campaign.Current.Models.PartyWageModel.MaxWagePaymentLimit);
                limitChanged = true;
                GiveGoldAction.ApplyBetweenCharacters(null, leader, GoldGrant, true);
                goldGranted = GoldGrant;
                ctx.Check("setup.unlimited-wage-and-gold", !party.HasLimitedWage() && party.PartyTradeGold >= GoldGrant,
                    "party has no wage limit and at least " + GoldGrant + " trade gold",
                    "limited " + party.HasLimitedWage() + ", gold " + party.PartyTradeGold);

                int mainGoldBefore = Hero.MainHero.Gold;

                // --- phase a: planned party -> planned branch only ---
                party.MemberRoster.AddToCounts(sourceTroop, UnitCount, false, 0, UnitCount * XpPerUnit);
                int sourceBefore = party.MemberRoster.GetTroopCount(sourceTroop);
                int plannedBefore = party.MemberRoster.GetTroopCount(plannedTroop);
                int othersBefore = OtherBranchUnits(party, branches, plannedIdx);

                for (int i = 0; i < 3; i++)
                {
                    upgrader.UpgradeReadyTroops(party.Party);
                }

                int sourceAfter = party.MemberRoster.GetTroopCount(sourceTroop);
                int plannedAfter = party.MemberRoster.GetTroopCount(plannedTroop);
                int othersAfter = OtherBranchUnits(party, branches, plannedIdx);
                ctx.Check("planned.upgraded-to-planned", plannedAfter > plannedBefore,
                    plannedId + " gained units (" + plannedBefore + " -> more)", plannedBefore + " -> " + plannedAfter);
                ctx.Check("planned.other-branches-untouched", othersAfter == othersBefore,
                    "the unplanned sibling branch(es) unchanged at " + othersBefore, othersBefore + " -> " + othersAfter);
                ctx.Check("planned.units-conserved", (sourceBefore - sourceAfter) == (plannedAfter - plannedBefore),
                    "units leaving " + source.Id + " equal units arriving in " + plannedId,
                    "left " + (sourceBefore - sourceAfter) + ", arrived " + (plannedAfter - plannedBefore));

                string appended = CompanionFixture.ReadLogSince(logOffset);
                string[] lines = appended == null ? new string[0] : appended.Split('\n');
                int redirectLines = lines.Count(l => l.Contains("muster " + leader.Name + ":") && l.Contains("planned branch") && l.Contains(source.Id));
                ctx.Check("log.redirect-line-once", redirectLines == 1,
                    "one 'muster <leader>: upgrade to the planned branch [troop " + source.Id + "]' line for the repeated checks of the day",
                    appended == null ? "no mod log file" : redirectLines.ToString());

                string registration = CompanionFixture.ReadLogSince(0);
                bool registrationLine = registration != null && wrapped != null
                    && registration.Split('\n').Any(l => l.Contains("plan-aware troop upgrade model registered, wraps " + wrapped));
                ctx.Check("log.registration-names-wrapped-model", registrationLine,
                    "the log names the wrapped model: " + wrapped, registration == null ? "no mod log file" : (registrationLine ? "ok" : "not found"));

                // --- phase g: the leader has no gold ---
                party.MemberRoster.AddToCounts(sourceTroop, UnitCount, false, 0, UnitCount * XpPerUnit);
                if (leader.Gold > 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(leader, null, leader.Gold, true);
                }

                ctx.Log("gold phase: trade gold " + party.PartyTradeGold + ", gold cost per branch "
                    + string.Join(", ", branches.Select((b, i) => b.StringId + "=" + sourceTroop.GetUpgradeGoldCost(party.Party, i))));
                ProbeBlockPath(ctx, "gold", party, sourceTroop, branches, plannedIdx, planAware, possibleTargets, upgrader);
                GiveGoldAction.ApplyBetweenCharacters(null, leader, GoldGrant, true);

                // --- phase w: a wage limit that drops the planned branch while a cheaper sibling survives ---
                // The plan moves to the branch with the largest wage delta; the limit leaves room for less than one unit of it
                // but for at least one unit of a cheaper sibling. This is the state the gate exists for: without it vanilla
                // would draw the surviving, unplanned sibling by default.
                party.MemberRoster.AddToCounts(sourceTroop, UnitCount, false, 0, UnitCount * XpPerUnit);
                PartyWageModel wages = Campaign.Current.Models.PartyWageModel;
                int total = party.TotalWage;
                int wageSource = wages.GetCharacterWage(sourceTroop);
                int[] delta = branches.Select(b => wages.GetCharacterWage(b) - wageSource).ToArray();
                bool higher = branches.All(b => b.Tier > sourceTroop.Tier);
                int dearest = 0;
                for (int i = 1; i < branches.Length; i++)
                {
                    if (delta[i] > delta[dearest])
                    {
                        dearest = i;
                    }
                }

                int cheapest = -1;
                for (int i = 0; i < branches.Length; i++)
                {
                    if (i != dearest && delta[i] > 0 && delta[i] < delta[dearest] && (cheapest < 0 || delta[i] < delta[cheapest]))
                    {
                        cheapest = i;
                    }
                }

                int constructedStates = 0;
                ctx.Log("wage phase: total " + total + ", wage " + wageSource + ", delta per branch "
                    + string.Join(", ", branches.Select((b, i) => b.StringId + "=" + delta[i])) + ", all higher tier " + higher);
                if (higher && cheapest >= 0)
                {
                    service.SetPlan(leader, new MusterPlan(cultureId, new Dictionary<string, int> { { branches[dearest].StringId, 30 } }));
                    party.SetWagePaymentLimit(total + delta[dearest] - 1);
                    if (ProbeBlockPath(ctx, "wage-planned-dropped", party, sourceTroop, branches, dearest, planAware, possibleTargets, upgrader))
                    {
                        constructedStates++;
                    }

                    // The other way round: plan the cheaper branch under the same limit; it survives, so the troop stays upgradeable.
                    service.SetPlan(leader, new MusterPlan(cultureId, new Dictionary<string, int> { { branches[cheapest].StringId, 30 } }));
                    ProbeBlockPath(ctx, "wage-planned-survives", party, sourceTroop, branches, cheapest, planAware, possibleTargets, upgrader);
                    bool stillUpgradeable = model.IsTroopUpgradeable(party.Party, sourceTroop);
                    ctx.Check("wage-planned-survives.upgradeable", stillUpgradeable,
                        "planned branch fits the wage limit: IsTroopUpgradeable true", "upgradeable " + stillUpgradeable);
                    ctx.Check("wage.block-state-constructed", constructedStates >= 1,
                        "the state 'planned branch dropped, a sibling survives' was reached at least once",
                        constructedStates + " time(s)");
                    service.SetPlan(leader, plan);
                }
                else
                {
                    ctx.Log("wage phase: " + source.Id + " has no branch pair with 0 < delta < the dearest delta; the block state could not be built (logged, not asserted)");
                }

                party.SetWagePaymentLimit(Campaign.Current.Models.PartyWageModel.MaxWagePaymentLimit);

                // --- phase n: no branch leads to the plan ---
                string otherCulture = service.CultureIds.FirstOrDefault(c => c != cultureId && service.Tree.GetRoots(c).Count > 0);
                string foreignId = otherCulture != null ? service.Tree.GetRoots(otherCulture)[0] : null;
                ctx.Check("setup.foreign-troop", foreignId != null, "a troop of another culture exists for the off-plan case", foreignId ?? "none");
                if (foreignId != null)
                {
                    service.SetPlan(leader, new MusterPlan(otherCulture, new Dictionary<string, int> { { foreignId, 30 } }));
                    party.MemberRoster.AddToCounts(sourceTroop, UnitCount, false, 0, UnitCount * XpPerUnit);
                    int branchUnitsBefore = branches.Sum(b => party.MemberRoster.GetTroopCount(b));
                    bool blocked = !model.IsTroopUpgradeable(party.Party, sourceTroop);
                    upgrader.UpgradeReadyTroops(party.Party);
                    int branchUnitsAfter = branches.Sum(b => party.MemberRoster.GetTroopCount(b));
                    ctx.Check("offplan.blocked", blocked && branchUnitsAfter == branchUnitsBefore,
                        "no branch of " + source.Id + " leads to the plan: IsTroopUpgradeable false and no unit moves",
                        "blocked " + blocked + ", branch units " + branchUnitsBefore + " -> " + branchUnitsAfter);
                }

                // --- phase c: control, plan removed -> vanilla behaviour (the troop is not blocked) ---
                allowance.RemovePlan(leader);
                party.MemberRoster.AddToCounts(sourceTroop, UnitCount, false, 0, UnitCount * XpPerUnit);
                int sourceControlBefore = party.MemberRoster.GetTroopCount(sourceTroop);
                bool upgradeable = model.IsTroopUpgradeable(party.Party, sourceTroop);
                for (int i = 0; i < 3; i++)
                {
                    upgrader.UpgradeReadyTroops(party.Party);
                }

                int sourceControlAfter = party.MemberRoster.GetTroopCount(sourceTroop);
                ctx.Check("control.not-blocked", upgradeable && sourceControlAfter < sourceControlBefore,
                    "without a plan the troop is upgradeable and units leave " + source.Id + " as in vanilla",
                    "upgradeable " + upgradeable + ", " + sourceControlBefore + " -> " + sourceControlAfter);

                // --- phase s: a shares plan (Mode 1) drives the same decorator through its resolved targets ---
                SharesUpgradePhase(ctx, service, allowance, leader, party, planAware, upgrader);

                ctx.Check("player.gold-unchanged", Hero.MainHero.Gold == mainGoldBefore,
                    "the player's gold is unchanged by the upgrade runs (" + mainGoldBefore + ")", Hero.MainHero.Gold.ToString());
            }
            finally
            {
                Restore(allowance, behavior, leader, party, goldGranted, limitChanged ? originalLimit : -1);
            }

            cleanupChecks:
            ctx.Log("cleanup checks");
            bool gone = leader == null || (leader.Clan != Clan.PlayerClan && !behavior.HasProfile(leader));
            ctx.Check("cleanup.companion-removed", gone, "the hired companion left the clan and has no profile", gone ? "ok" : "still present");
            bool partyGone = party == null || !party.IsActive;
            ctx.Check("cleanup.party-gone", partyGone, "the second party is destroyed", partyGone ? "ok" : "still active");
            // The raw store, not MusterService: that one needs an eligible leader, which a removed hero never is.
            MusterPlan leftover;
            bool planGone = !allowance.TryGetPlan(leader, out leftover) || leftover == null;
            ctx.Check("cleanup.plan-removed", planGone, "no plan stored for the removed leader", planGone ? "ok" : "still stored");
        }

        /// <summary>
        /// Mode 1: one class at full weight, a troop with one branch that leads to that class and one that does not.
        /// Only the leading branch may get a chance and units. Removes the plan again.
        /// </summary>
        private static void SharesUpgradePhase(
            IScenarioContext ctx,
            MusterService service,
            AllowanceBehavior allowance,
            Hero leader,
            MobileParty party,
            PlanAwareTroopUpgradeModel model,
            PartyUpgraderCampaignBehavior upgrader)
        {
            MusterSharesRig.SplitTroop split = MusterSharesRig.FindSplit(service, OrderedCultures(service));
            ctx.Check("shares.setup-split-troop", split != null,
                "a troop with one branch that leads to a wanted class and one that does not",
                split != null ? split.Source.Id + ": wanted " + split.WantedClass + " via " + split.Wanted.Id + ", not via " + split.Unwanted.Id : "none");
            if (split == null)
            {
                return;
            }

            allowance.RemovePlan(leader);
            MusterSharesRig.ClearTroops(party);
            long logOffset = CompanionFixture.LogLength();
            if (!MusterSharesRig.SetAndCheckPlan(ctx, service, leader, split.CultureId, split.WantedClass, logOffset))
            {
                return;
            }

            CharacterObject source = Troop(split.Source.Id);
            CharacterObject wanted = Troop(split.Wanted.Id);
            CharacterObject unwanted = Troop(split.Unwanted.Id);
            party.MemberRoster.AddToCounts(source, UnitCount, false, 0, UnitCount * XpPerUnit);
            CharacterObject[] targets = source.UpgradeTargets;
            float wantedChance = model.GetUpgradeChanceForTroopUpgrade(party.Party, source, Array.IndexOf(targets, wanted));
            float unwantedChance = model.GetUpgradeChanceForTroopUpgrade(party.Party, source, Array.IndexOf(targets, unwanted));
            ctx.Check("shares.chance-wanted-only", wantedChance > 0f && unwantedChance == 0f,
                wanted.StringId + " weight > 0, " + unwanted.StringId + " weight 0",
                wanted.StringId + "=" + wantedChance + ", " + unwanted.StringId + "=" + unwantedChance);

            for (int i = 0; i < 3; i++)
            {
                upgrader.UpgradeReadyTroops(party.Party);
            }

            int wantedUnits = party.MemberRoster.GetTroopCount(wanted);
            int unwantedUnits = party.MemberRoster.GetTroopCount(unwanted);
            ctx.Check("shares.upgraded-to-wanted-only", wantedUnits > 0 && unwantedUnits == 0,
                "units move to " + wanted.StringId + " and none to " + unwanted.StringId,
                wanted.StringId + "=" + wantedUnits + ", " + unwanted.StringId + "=" + unwantedUnits);
            allowance.RemovePlan(leader);
        }

        /// <summary>
        /// Compares, per branch, vanilla's candidate list with the decorator's mirror of its filters in the party's
        /// current state, and checks the gate: when the decorator calls the troop upgradeable the planned branch must
        /// be in vanilla's list (else an unplanned sibling would win by default); when the planned branch is dropped
        /// while a sibling survives, it must call the troop not upgradeable.
        /// </summary>
        private static bool ProbeBlockPath(
            IScenarioContext ctx,
            string label,
            MobileParty party,
            CharacterObject source,
            CharacterObject[] branches,
            int plannedIdx,
            PlanAwareTroopUpgradeModel model,
            MethodInfo possibleTargets,
            PartyUpgraderCampaignBehavior upgrader)
        {
            TroopRoster roster = party.MemberRoster;
            TroopRosterElement element = roster.GetElementCopyAtIndex(roster.FindIndexOfTroop(source));
            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (object candidate in (IEnumerable)possibleTargets.Invoke(upgrader, new object[] { party.Party, element }))
            {
                var target = (CharacterObject)candidate.GetType().GetField("UpgradeTarget").GetValue(candidate);
                present.Add(target.StringId);
            }

            var mismatches = new List<string>();
            var states = new List<string>();
            for (int i = 0; i < branches.Length; i++)
            {
                int feasible = model.FeasibleUnits(party.Party, source, branches[i], i);
                bool inVanilla = present.Contains(branches[i].StringId);
                states.Add(branches[i].StringId + ": vanilla " + (inVanilla ? "keeps" : "drops") + ", mirror " + feasible);
                if (inVanilla != (feasible > 0))
                {
                    mismatches.Add(branches[i].StringId);
                }
            }

            ctx.Check(label + ".mirror-matches-vanilla", mismatches.Count == 0,
                "per branch: in vanilla's candidate list <=> the mirror yields > 0",
                mismatches.Count == 0 ? string.Join("; ", states) : "mismatch at " + string.Join(",", mismatches) + " (" + string.Join("; ", states) + ")");

            bool plannedPresent = present.Contains(branches[plannedIdx].StringId);
            bool siblingPresent = branches.Where((b, i) => i != plannedIdx).Any(b => present.Contains(b.StringId));
            bool upgradeable = model.IsTroopUpgradeable(party.Party, source);
            bool constructed = !plannedPresent && siblingPresent;
            ctx.Check(label + ".gate-safe", !upgradeable || plannedPresent,
                "IsTroopUpgradeable true only when the planned branch is in vanilla's list",
                "upgradeable " + upgradeable + ", planned in list " + plannedPresent);
            if (constructed)
            {
                ctx.Check(label + ".blocks-when-planned-dropped", !upgradeable,
                    "planned branch dropped, sibling survives: IsTroopUpgradeable false", "upgradeable " + upgradeable);
            }
            else
            {
                ctx.Log(label + ": state 'planned dropped, sibling survives' not reached (planned in list " + plannedPresent
                    + ", sibling in list " + siblingPresent + ")");
            }

            return constructed;
        }

        /// <summary>The model this decorator wraps (vanilla's or NavalDLC's), read from its protected BaseModel; null when the property is not found.</summary>
        private static PartyTroopUpgradeModel RealBase(PlanAwareTroopUpgradeModel model)
        {
            for (Type t = model.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo property = t.GetProperty("BaseModel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                var value = property != null ? property.GetValue(model, null) as PartyTroopUpgradeModel : null;
                if (value != null)
                {
                    return value;
                }
            }

            return null;
        }

        /// <summary>
        /// True when the troop's branches differ in wage so that one is dearer than a cheaper (still positive) sibling,
        /// all of a higher tier: the precondition for a wage limit that drops one branch and keeps another.
        /// </summary>
        private static bool WageSpread(CharacterObject troop)
        {
            CharacterObject[] branches = Branches(troop);
            if (branches == null || branches.Any(b => b.Tier <= troop.Tier))
            {
                return false;
            }

            PartyWageModel wages = Campaign.Current.Models.PartyWageModel;
            int[] delta = branches.Select(b => wages.GetCharacterWage(b) - wages.GetCharacterWage(troop)).ToArray();
            int max = delta.Max();
            return delta.Any(d => d > 0 && d < max);
        }

        private static int OtherBranchUnits(MobileParty party, CharacterObject[] branches, int plannedIdx)
        {
            int units = 0;
            for (int i = 0; i < branches.Length; i++)
            {
                if (i != plannedIdx)
                {
                    units += party.MemberRoster.GetTroopCount(branches[i]);
                }
            }

            return units;
        }

        /// <summary>The troop's upgrade targets when there are at least two and none is null or a hero; else null.</summary>
        private static CharacterObject[] Branches(CharacterObject troop)
        {
            CharacterObject[] targets = troop != null ? troop.UpgradeTargets : null;
            return targets != null && targets.Length >= 2 && targets.All(t => t != null && !t.IsHero) ? targets : null;
        }

        private static CharacterObject Troop(string id)
        {
            return MBObjectManager.Instance.GetObject<CharacterObject>(id);
        }

        /// <summary>The empire tree first (the fixture's culture), then the rest in game order.</summary>
        private static IEnumerable<string> OrderedCultures(MusterService service)
        {
            return service.CultureIds.OrderBy(c => c == "empire" ? 0 : 1);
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
