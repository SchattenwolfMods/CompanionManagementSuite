using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Integration;
using CompanionSuite.Trips;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC8: a clan companion leading its own party outside any settlement gets the order to go shopping.
    /// The party targets the chosen friendly town; the AI is never locked (the trip steers through an AI
    /// behaviour score, so fleeing stays possible and nothing locked can be saved). Ordering a party that
    /// already stands in the town shops at once and the trip ends Done (not left Travelling). When war is
    /// declared on the town's owner, the trip is cancelled at once (reason War) and the party no longer
    /// heads for the town. Two refusals are checked as well (no account, a trip already running). The war
    /// is ended again and the party, account and settings are put back at the end; nothing is saved.
    /// </summary>
    public sealed class ShoppingTripScenario : IScenario
    {
        private const int Balance = 5000;
        private const int Weekly = 10;

        public string Id => "companion.shopping-trip";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            TripService trips = SuiteServices.TripService;
            bool wired = service != null && parties != null && trips != null;
            ctx.Check("setup.trip-services", wired,
                "AllowanceService, ClanPartyService and TripService available", wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            Hero leader = CompanionFixture.Hire(ctx, "T");
            if (!CompanionFixture.CheckJoined(ctx, leader, "T"))
            {
                yield break;
            }

            AllowanceSettings settings = AllowanceSettings.Current;
            bool enabled = settings.Enabled;
            bool created = parties.CreatePartyFor(leader);
            ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
            if (!created)
            {
                yield break;
            }

            IFaction warSideA = null;
            IFaction warSideB = null;
            bool warDeclaredByUs = false;

            // From here on the party exists; war, party, account and settings are put back in the finally.
            try
            {
                yield return ScenarioStep.Ticks(1);

                bool eligible = HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("setup.eligible", eligible, "IsOwnPartyLeader == true", eligible.ToString());
                MobileParty party = leader.PartyBelongedTo;
                if (!eligible || party == null || party == MobileParty.MainParty)
                {
                    yield break;
                }

                settings.Enabled = true;

                // Outside any settlement (a fresh party may start inside one).
                if (party.CurrentSettlement != null)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                bool outside = party.CurrentSettlement == null && party.Army == null && party.MapEvent == null;
                ctx.Check("setup.outside", outside, "party outside any settlement, not in an army, no battle",
                    "settlement " + (party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "none")
                        + ", army " + (party.Army != null) + ", battle " + (party.MapEvent != null));
                if (!outside)
                {
                    yield break;
                }

                // ---- Refusal 1: no allowance account (a trip needs one).
                service.RemoveAccount(leader);
                TripResult noAccount = trips.SendToMarket(leader);
                ctx.Check("refuse.no-account", !noAccount.Started && noAccount.Refusal == TripRefusal.NoAccount,
                    "SendToMarket refused with NoAccount while the leader has no account",
                    noAccount.Started ? "started" : noAccount.Refusal.ToString());
                ctx.Check("refuse.no-account-idle", trips.GetTrip(leader).Phase != TripPhase.Travelling && !party.Ai.DoNotMakeNewDecisions,
                    "refused order leaves no trip and no AI lock", trips.GetTrip(leader).Phase + ", lock " + party.Ai.DoNotMakeNewDecisions);
                if (noAccount.Started)
                {
                    yield break;
                }

                // Account with budget and "shops on own" on.
                service.Save(leader, new AllowanceAccount(Weekly, false, Balance, true));
                bool lockBefore = party.Ai.DoNotMakeNewDecisions;
                ctx.Check("setup.ai-free", !lockBefore, "DoNotMakeNewDecisions == false before the order", lockBefore.ToString());

                // What the planner will choose, to make sure war on its owner is possible.
                TownCandidate preview = TripPlanner.ChooseTown(
                    PartyTripController.ReadSituation(party), PartyTripController.BuildCandidates(party), TripPurpose.Shopping, null);
                Settlement previewTown = preview != null ? PartyTripController.FindTown(preview.SettlementId) : null;
                ctx.Check("setup.friendly-town", previewTown != null && !FactionManager.IsAtWarAgainstFaction(party.MapFaction, previewTown.MapFaction),
                    "the planner finds a friendly reachable town", previewTown != null ? previewTown.StringId : "none");
                if (previewTown == null)
                {
                    yield break;
                }

                IFaction playerSide = party.MapFaction;
                IFaction owner = previewTown.MapFaction;
                bool canWar = playerSide != null && owner != null && playerSide != owner;
                ctx.Check("setup.war-possible", canWar,
                    "town owner's faction differs from the party's faction, so war can be declared",
                    "party faction " + (playerSide != null ? playerSide.StringId : "none") + ", town owner " + (owner != null ? owner.StringId : "none"));
                if (!canWar)
                {
                    yield break;
                }

                // ---- K1: ordering a party that already stands in the target town shops at once and ends Done.
                EnterSettlementAction.ApplyForParty(party, previewTown);
                bool inTown = party.CurrentSettlement == previewTown;
                ctx.Check("atonce.in-town", inTown, "party entered " + previewTown.StringId,
                    party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "none");
                if (!inTown)
                {
                    yield break;
                }

                TripResult atOnce = trips.SendToMarket(leader);
                ctx.Check("atonce.started", atOnce.Started && atOnce.ArrivedAtOnce,
                    "SendToMarket in the target town returns ArrivedAtOnce",
                    atOnce.Started ? "started, arrivedAtOnce " + atOnce.ArrivedAtOnce : atOnce.Refusal.ToString());
                TripState atOnceState = trips.GetTrip(leader);
                ctx.Check("atonce.done", atOnceState.Phase == TripPhase.Done && !party.Ai.DoNotMakeNewDecisions,
                    "the trip ended Done (not left Travelling) and the AI is free",
                    atOnceState.Phase + ", lock " + party.Ai.DoNotMakeNewDecisions);
                if (party.CurrentSettlement != null)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                bool leftAgain = party.CurrentSettlement == null;
                ctx.Check("atonce.left", leftAgain, "party left the town again before the real order", leftAgain.ToString());
                if (!leftAgain)
                {
                    yield break;
                }

                // ---- Order.
                TripResult order = trips.SendToMarket(leader);
                ctx.Check("order.started", order.Started && !order.ArrivedAtOnce,
                    "SendToMarket starts a trip that travels (not an instant arrival)",
                    order.Started ? "started, arrivedAtOnce " + order.ArrivedAtOnce : order.Refusal.ToString());
                if (!order.Started || order.ArrivedAtOnce)
                {
                    yield break;
                }

                TripState state = trips.GetTrip(leader);
                ctx.Check("order.phase", state.Phase == TripPhase.Travelling && state.TargetSettlementId == order.TownId,
                    "GetTrip: Travelling toward " + order.TownId, state.Phase + " -> " + (state.TargetSettlementId ?? "(none)"));

                Settlement town = PartyTripController.FindTown(order.TownId);
                ctx.Check("order.target", town != null && party.TargetSettlement == town && party.DefaultBehavior == AiBehavior.GoToSettlement,
                    "party.TargetSettlement == " + order.TownId + " and DefaultBehavior == GoToSettlement",
                    (party.TargetSettlement != null ? party.TargetSettlement.StringId : "(none)") + ", " + party.DefaultBehavior);
                ctx.Check("order.ai-never-locked", !party.Ai.DoNotMakeNewDecisions, "DoNotMakeNewDecisions == false (we never lock)",
                    party.Ai.DoNotMakeNewDecisions.ToString());
                if (town == null)
                {
                    yield break;
                }

                // ---- Refusal 2: a second order while travelling.
                TripResult second = trips.SendToMarket(leader);
                ctx.Check("refuse.already-travelling", !second.Started && second.Refusal == TripRefusal.AlreadyOnTrip,
                    "a second SendToMarket is refused with AlreadyOnTrip", second.Started ? "started" : second.Refusal.ToString());
                ctx.Check("refuse.already-travelling-intact",
                    trips.GetTrip(leader).Phase == TripPhase.Travelling && party.TargetSettlement == town && !party.Ai.DoNotMakeNewDecisions,
                    "the running trip is untouched by the refused order",
                    trips.GetTrip(leader).Phase + ", lock " + party.Ai.DoNotMakeNewDecisions);

                // ---- War on the town's owner (own faction vs. the owner's faction), then the trip must end at once.
                owner = town.MapFaction;
                playerSide = party.MapFaction;
                bool preWar = FactionManager.IsAtWarAgainstFaction(playerSide, owner);
                ctx.Check("war.precondition", !preWar && playerSide != owner,
                    "no war between " + playerSide.StringId + " and " + owner.StringId + " yet", preWar ? "already at war" : "at peace");
                if (preWar || playerSide == owner)
                {
                    yield break;
                }

                warSideA = playerSide;
                warSideB = owner;
                DeclareWarAction.ApplyByDefault(playerSide, owner);
                warDeclaredByUs = true;
                bool atWar = FactionManager.IsAtWarAgainstFaction(party.MapFaction, town.MapFaction);
                ctx.Check("war.declared", atWar, "party faction at war with the town's faction after DeclareWarAction", atWar.ToString());
                if (!atWar)
                {
                    yield break;
                }

                // The WarDeclared event runs the watchdog synchronously; no tick is waited for on purpose.
                TripState after = trips.GetTrip(leader);
                ctx.Check("war.cancelled", after.Phase == TripPhase.Cancelled && after.CancelReason == TripCancelReason.War,
                    "trip Cancelled with reason War right after the declaration", after.Phase + " / " + after.CancelReason);
                ctx.Check("war.ai-never-locked", !party.Ai.DoNotMakeNewDecisions, "DoNotMakeNewDecisions == false",
                    party.Ai.DoNotMakeNewDecisions.ToString());
                ctx.Check("war.not-heading-to-town", !(party.TargetSettlement == town && party.DefaultBehavior == AiBehavior.GoToSettlement),
                    "party is no longer ordered to the hostile town",
                    (party.TargetSettlement != null ? party.TargetSettlement.StringId : "(none)") + ", " + party.DefaultBehavior);

                if (after.Phase != TripPhase.Cancelled)
                {
                    // Diagnostic only (does not change the verdict above): would the hourly watchdog catch it?
                    trips.CheckParty(party);
                    ctx.Log("diagnostic: after an explicit CheckParty the phase is " + trips.GetTrip(leader).Phase
                        + " (the WarDeclared hook did not cancel by itself)");
                }
            }
            finally
            {
                if (warDeclaredByUs && warSideA != null && warSideB != null
                    && FactionManager.IsAtWarAgainstFaction(warSideA, warSideB))
                {
                    MakePeaceAction.Apply(warSideA, warSideB);
                }

                settings.Enabled = enabled;

                // End a trip a failed assertion path may have left running (needs the account), then drop the account.
                trips.CancelTrip(leader);
                service.RemoveAccount(leader);

                MobileParty leaderParty = leader.PartyBelongedTo;
                if (leaderParty != null && leaderParty != MobileParty.MainParty)
                {
                    if (leaderParty.CurrentSettlement != null)
                    {
                        LeaveSettlementAction.ApplyForParty(leaderParty);
                    }

                    DestroyPartyAction.Apply(null, leaderParty);
                }
            }

            // ---- Cleanup, asserted after the finally block's work.
            if (warSideA != null && warSideB != null)
            {
                bool peace = !FactionManager.IsAtWarAgainstFaction(warSideA, warSideB);
                ctx.Check("cleanup.peace", peace, "war made peace again", peace ? "at peace" : "still at war");
            }

            AllowanceAccount leftover;
            bool noAccountLeft = !service.TryGetAccount(leader, out leftover);
            ctx.Check("cleanup.account-removed", noAccountLeft, "allowance account removed", noAccountLeft ? "removed" : "still stored");
            bool partyGone = leader.PartyBelongedTo == null || leader.PartyBelongedTo == MobileParty.MainParty
                || !leader.PartyBelongedTo.IsActive;
            ctx.Check("cleanup.party-gone", partyGone, "leader no longer leads an active own party", partyGone ? "ok" : "party still active");
            ctx.Check("cleanup.settings", settings.Enabled == enabled, "AllowanceSettings.Enabled restored", settings.Enabled.ToString());
        }
    }
}
