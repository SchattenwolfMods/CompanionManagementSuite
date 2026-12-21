using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Allowance;
using CompanionSuite.Config;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using CompanionSuite.Persistence;
using CompanionSuite.Trips;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC (slice M2c): recruitment trips and the optional release of unwanted troops.
    /// Setup: a hired companion leads a second party outside any settlement; its allowance account has the shopping switch OFF
    /// (a recruitment trip must not need it); the plan asks for the second troop of a culture's first line; automatic shopping
    /// trips are switched off so the daily pass only has the recruitment rule to run.
    /// (a) The daily trip pass (<c>TripService.RunDaily</c>): the first pass that sees the deficit starts the clock and starts no trip;
    /// with the clock past N days no trip starts while recruitment trips are switched off, nor for a leader without a plan; with
    /// both in place a Recruitment trip starts to the town <c>TripPlanner.ChooseTown</c> picks for the plan culture (TripState
    /// purpose and target, the town is of that culture, the shopping switch stayed off), the clock restarts, one proof line; entering
    /// the target town ends the trip Done and the player's gold is untouched. Trips other leaders of the clan start on the same daily
    /// pass are cancelled again and their trip state and recruit clock are put back from a snapshot (RunDaily has no single-leader entry point).
    /// (b) Release (<c>MusterReleaser</c>): a party at its size limit holding off-plan troops of two tiers (some wounded) and
    /// planned-path troops. Release OFF: nothing is released. Release ON without a plan: nothing. Release ON with the plan and cap 5:
    /// exactly 5 of the lowest-tier off-plan troops go (healthy first, so the wounded count stays), the higher-tier off-plan and the
    /// planned-path troops stay, the player's gold and the party's gold are unchanged, one proof line; a second call in the same
    /// week releases nothing (the cap holds). The weekly pass runs through <c>RunWeekly</c> when no other plan-managed party of the
    /// clan could be hit, else through <c>ReleaseNow</c> for this party only.
    /// Never saves; restores the MCM-backed settings, cancels the trip, destroys its own party and removes companion, plan, account.
    /// </summary>
    public sealed class MusterTripReleaseScenario : IScenario
    {
        private const int OffLowCount = 8;
        private const int OffLowWounded = 2;
        private const int OffHighCount = 6;
        private const int Cap = 5;
        private const int DaysBeforeTrip = 7;
        private const int LeaderGold = 500;

        public string Id => "companion.muster-trip-release";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            MusterService service = SuiteServices.MusterService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            TripService trips = SuiteServices.TripService;
            MusterReleaser releaser = SuiteServices.MusterReleaser;
            AllowanceBehavior allowance = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            bool wired = service != null && parties != null && trips != null && releaser != null && allowance != null;
            ctx.Check("setup.trip-release-services", wired,
                "MusterService, ClanPartyService, TripService, MusterReleaser and AllowanceBehavior available",
                wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            Hero leader = CompanionFixture.Hire(ctx, "TripReleaseLeader");
            if (!CompanionFixture.CheckJoined(ctx, leader, "TripReleaseLeader"))
            {
                yield break;
            }

            // Everything below is put back in the finally: these are the plain settings objects the MCM layer writes into.
            AllowanceSettings allowanceSettings = AllowanceSettings.Current;
            TripSettings tripSettings = TripSettings.Current;
            MusterSettings musterSettings = MusterSettings.Current;
            bool oldEnabled = allowanceSettings.Enabled;
            bool oldShopTrips = tripSettings.AutomaticShoppingTrips;
            bool oldRecruitTrips = tripSettings.AutomaticRecruitmentTrips;
            int oldRecruitDays = tripSettings.DaysWithoutRecruitBeforeTrip;
            bool oldRelease = musterSettings.ReleaseUnwantedTroops;
            int oldCap = musterSettings.MaxReleasedPerWeek;
            // RunWeekly re-applies the MCM values, so the release switch and cap are written through the MCM instance when there is one.
            CompanionSuiteMcmSettings mcm = CompanionSuiteMcmSettings.Instance;
            bool oldMcmRelease = mcm != null && mcm.MusterRelease;
            int oldMcmCap = mcm != null ? mcm.MusterReleaseMaxPerWeek : 0;
            long mainGoldStart = Hero.MainHero.Gold;
            MobileParty party = null;
            int strayCancelled = 0;
            bool partyCreated = false;
            bool tripEnded = false;
            bool tripListed = true;
            string tripPhaseAfterCancel = "not read";
            // RunDaily runs over the whole clan: trip state and recruit clock of every other leader are put back in the finally.
            var otherLeaders = new List<LeaderSnapshot>();

            try
            {
                partyCreated = parties.CreatePartyFor(leader);
                ctx.Check("setup.party-created", partyCreated, "CreatePartyFor returns true", partyCreated ? "ok" : "false");
                if (!partyCreated)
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

                foreach (MobileParty other in ClanParties())
                {
                    AllowanceAccount otherAccount;
                    if (other.LeaderHero != leader && allowance.TryGetAccount(other.LeaderHero, out otherAccount))
                    {
                        otherLeaders.Add(new LeaderSnapshot(other.LeaderHero, allowance.GetTripState(other.LeaderHero), allowance.GetRecruitClockDay(other.LeaderHero)));
                    }
                }

                allowanceSettings.Enabled = true;
                tripSettings.AutomaticShoppingTrips = false;
                tripSettings.AutomaticRecruitmentTrips = true;
                tripSettings.DaysWithoutRecruitBeforeTrip = DaysBeforeTrip;
                allowance.RemovePlan(leader);
                allowance.SetAccount(leader, new AllowanceAccount(0, false, 0, false));
                if (party.CurrentSettlement != null)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                bool outside = party.CurrentSettlement == null && party.Army == null && party.MapEvent == null;
                ctx.Check("setup.outside", outside, "party outside any settlement, no army, no battle", outside ? "ok" : "inside or busy");
                if (!outside)
                {
                    goto cleanupChecks;
                }

                // A culture whose first line has two troops and a town the trip planner would pick for it; an off-plan culture with two tiers.
                string cultureId = null;
                string rootId = null;
                string plannedId = null;
                TownCandidate expected = null;
                List<TownCandidate> candidates = PartyTripController.BuildCandidates(party);
                foreach (string culture in service.CultureIds.OrderBy(c => c == "empire" ? 0 : 1))
                {
                    IReadOnlyList<string> roots = service.Tree.GetRoots(culture);
                    TroopNode root = roots.Count > 0 ? service.Tree.Get(roots[0]) : null;
                    if (root == null || root.UpgradeTargetIds.Count == 0 || Troop(root.Id) == null || Troop(root.UpgradeTargetIds[0]) == null)
                    {
                        continue;
                    }

                    TownCandidate town = TripPlanner.ChooseTown(PartyTripController.ReadSituation(party), candidates, TripPurpose.Recruitment, culture);
                    if (town != null)
                    {
                        cultureId = culture;
                        rootId = root.Id;
                        plannedId = root.UpgradeTargetIds[0];
                        expected = town;
                        break;
                    }
                }

                string offLowId = null;
                string offHighId = null;
                foreach (string culture in service.CultureIds.Where(c => c != cultureId))
                {
                    IReadOnlyList<string> roots = service.Tree.GetRoots(culture);
                    TroopNode root = roots.Count > 0 ? service.Tree.Get(roots[0]) : null;
                    if (root != null && root.UpgradeTargetIds.Count > 0 && Troop(root.Id) != null && Troop(root.UpgradeTargetIds[0]) != null
                        && service.Tree.Get(root.UpgradeTargetIds[0]).Tier > root.Tier)
                    {
                        offLowId = root.Id;
                        offHighId = root.UpgradeTargetIds[0];
                        break;
                    }
                }

                bool ready = expected != null && offLowId != null;
                ctx.Check("setup.culture-town-and-off-plan-line", ready,
                    "a culture with a root -> upgrade target and a town for it, plus an off-plan culture line with two tiers",
                    ready ? cultureId + ": " + rootId + " -> " + plannedId + ", town " + expected.SettlementId + "; off-plan " + offLowId + " -> " + offHighId : "not found");
                if (!ready)
                {
                    goto cleanupChecks;
                }

                var plan = new MusterPlan(cultureId, new Dictionary<string, int> { { plannedId, 30 } });
                bool stored = service.SetPlan(leader, plan);
                ctx.Check("setup.plan-stored", stored, "plan with " + plannedId + " x30 stored", stored ? "ok" : "no");
                if (!stored)
                {
                    goto cleanupChecks;
                }

                // ---------- (a) recruitment trip ----------
                double today = CampaignTime.Now.ToDays;
                ctx.Check("trip.clock-not-running-yet", allowance.GetRecruitClockDay(leader) == 0, "no recruitment clock before the first pass", allowance.GetRecruitClockDay(leader).ToString());

                // A trip needs a leader with gold: without it the deficit does not count and the clock stays stopped.
                SetLeaderGold(leader, 0);
                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                ctx.Check("trip.no-gold-clock-stays-stopped", allowance.GetRecruitClockDay(leader) == 0 && trips.GetTrip(leader).Phase == TripPhase.Idle,
                    "a leader without gold: the clock does not start, no trip", "clock " + allowance.GetRecruitClockDay(leader) + ", trip " + trips.GetTrip(leader).Phase);
                SetLeaderGold(leader, LeaderGold);

                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                bool started = Math.Abs(allowance.GetRecruitClockDay(leader) - today) < 0.001;
                ctx.Check("trip.first-pass-starts-clock-only", started && trips.GetTrip(leader).Phase == TripPhase.Idle,
                    "the first pass that sees the deficit starts the clock (today) and starts no trip",
                    "clock " + allowance.GetRecruitClockDay(leader) + ", trip " + trips.GetTrip(leader).Phase);

                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                ctx.Check("trip.not-due-before-n-days", trips.GetTrip(leader).Phase == TripPhase.Idle,
                    "the same day again: still no trip (" + DaysBeforeTrip + " days needed)", trips.GetTrip(leader).Phase.ToString());

                // Clock past N days from here on.
                allowance.SetRecruitClockDay(leader, today - DaysBeforeTrip);

                tripSettings.AutomaticRecruitmentTrips = false;
                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                ctx.Check("trip.switch-off-no-trip", trips.GetTrip(leader).Phase == TripPhase.Idle && allowance.GetRecruitClockDay(leader) == 0,
                    "with recruitment trips switched off no trip starts and the stale clock is stopped",
                    trips.GetTrip(leader).Phase + ", clock " + allowance.GetRecruitClockDay(leader));
                tripSettings.AutomaticRecruitmentTrips = true;
                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                ctx.Check("trip.switch-on-no-immediate-trip", trips.GetTrip(leader).Phase == TripPhase.Idle && allowance.GetRecruitClockDay(leader) > 0,
                    "switching it on again starts the clock fresh and fires no trip", trips.GetTrip(leader).Phase + ", clock " + allowance.GetRecruitClockDay(leader));
                allowance.SetRecruitClockDay(leader, today - DaysBeforeTrip);

                allowance.RemovePlan(leader);
                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                ctx.Check("trip.no-plan-no-trip", trips.GetTrip(leader).Phase == TripPhase.Idle && allowance.GetRecruitClockDay(leader) == 0,
                    "a party without a plan gets no recruitment trip and its clock is stopped", trips.GetTrip(leader).Phase + ", clock " + allowance.GetRecruitClockDay(leader));
                service.SetPlan(leader, plan);
                strayCancelled += RunDailyGuarded(trips, allowance, leader); // the clock starts fresh with the plan back

                // An account hero who leads no party (the main hero never does) keeps no running recruit clock after a daily pass.
                AllowanceAccount unused;
                bool mainHadAccount = allowance.TryGetAccount(Hero.MainHero, out unused);
                double mainClockBefore = allowance.GetRecruitClockDay(Hero.MainHero);
                try
                {
                    allowance.GetOrCreateAccount(Hero.MainHero);
                    allowance.SetRecruitClockDay(Hero.MainHero, today - 1);
                    bool clockSet = allowance.GetRecruitClockDay(Hero.MainHero) != 0;
                    strayCancelled += RunDailyGuarded(trips, allowance, leader);
                    ctx.Check("trip.clock-reset-without-party", clockSet && allowance.GetRecruitClockDay(Hero.MainHero) == 0,
                        "a running recruit clock of an account hero without a party is stopped by the daily pass",
                        "set " + clockSet + ", clock after " + allowance.GetRecruitClockDay(Hero.MainHero));
                }
                finally
                {
                    if (mainHadAccount)
                    {
                        allowance.SetRecruitClockDay(Hero.MainHero, mainClockBefore);
                    }
                    else
                    {
                        allowance.RemoveAccount(Hero.MainHero);
                    }
                }

                allowance.SetRecruitClockDay(leader, today - DaysBeforeTrip);

                long logOffset = CompanionFixture.LogLength();
                strayCancelled += RunDailyGuarded(trips, allowance, leader);
                TripState trip = trips.GetTrip(leader);
                ctx.Check("trip.recruitment-trip-started",
                    trip.Phase == TripPhase.Travelling && trip.Purpose == TripPurpose.Recruitment && trip.TargetSettlementId == expected.SettlementId,
                    "Travelling, purpose Recruitment, target " + expected.SettlementId + " (the planner's choice for " + cultureId + ")",
                    trip.Phase + ", " + trip.Purpose + ", " + (trip.TargetSettlementId ?? "none"));
                Settlement target = PartyTripController.FindTown(trip.TargetSettlementId ?? string.Empty);
                bool cultureOk = target != null && target.Culture != null && target.Culture.StringId == cultureId;
                ctx.Check("trip.target-is-plan-culture", cultureOk, "the target town is of culture " + cultureId,
                    target != null && target.Culture != null ? target.Culture.StringId : "no town");
                AllowanceAccount account;
                bool shoppingOff = allowance.TryGetAccount(leader, out account) && !account.ShopsOnOwn;
                ctx.Check("trip.needs-no-shopping-switch", shoppingOff && trip.Phase == TripPhase.Travelling,
                    "the trip started although the leader's shopping switch is off", "shops on own " + (account != null && account.ShopsOnOwn));
                ctx.Check("trip.clock-restarts-on-start", Math.Abs(allowance.GetRecruitClockDay(leader) - today) < 0.001,
                    "a started trip restarts the clock (today)", allowance.GetRecruitClockDay(leader).ToString());
                ctx.Check("log.trip-line", CountLines(logOffset, "trip", leader, "recruitment trip to") == 1,
                    "one 'trip <leader>: ... recruitment trip to ...' line", CountLines(logOffset, "trip", leader, "recruitment trip to").ToString());

                // Arrival: entering the target town ends the trip Done and spends nothing of the player's.
                long goldBeforeArrival = Hero.MainHero.Gold;
                if (target != null && cultureOk)
                {
                    // The leader holds no gold on arrival: the real recruiter and shopping run in the town but have nothing to buy
                    // with, so the town's volunteers stay as they were.
                    SetLeaderGold(leader, 0);
                    EnterSettlementAction.ApplyForParty(party, target);
                    TripState after = trips.GetTrip(leader);
                    ctx.Check("trip.arrival-ends-done", after.Phase == TripPhase.Done && after.Purpose == TripPurpose.Recruitment,
                        "entering " + target.StringId + " ends the trip Done", after.Phase + ", " + after.Purpose);
                    ctx.Check("trip.arrival-player-gold-unchanged", Hero.MainHero.Gold == goldBeforeArrival,
                        "the player's gold is unchanged (" + goldBeforeArrival + ")", Hero.MainHero.Gold.ToString());
                    if (party.CurrentSettlement != null)
                    {
                        LeaveSettlementAction.ApplyForParty(party);
                    }
                }

                // ---------- (b) release ----------
                CharacterObject offLow = Troop(offLowId);
                CharacterObject offHigh = Troop(offHighId);
                CharacterObject rootTroop = Troop(rootId);
                party.MemberRoster.AddToCounts(offLow, OffLowCount, false, OffLowWounded);
                party.MemberRoster.AddToCounts(offHigh, OffHighCount);
                int fill = party.Party.PartySizeLimit - party.Party.NumberOfAllMembers;
                if (fill > 0)
                {
                    party.MemberRoster.AddToCounts(rootTroop, fill);
                }

                bool full = party.Party.NumberOfAllMembers >= party.Party.PartySizeLimit;
                IReadOnlyDictionary<string, int> counts = service.GetPartyCounts(leader);
                SetRelease(mcm, musterSettings, true, Cap);
                IReadOnlyList<string> expectedList = new MusterPlanner(service.Tree).ReleaseList(
                    plan, counts, party.Party.NumberOfAllMembers, party.Party.PartySizeLimit, 0, musterSettings);
                bool listOk = expectedList.Count == Cap && expectedList.All(id => id == offLowId);
                SetRelease(mcm, musterSettings, false, Cap);
                ctx.Check("setup.party-full-with-off-plan-troops", full && listOk,
                    "the party is at its size limit and the planner would release " + Cap + " x " + offLowId,
                    "size " + party.Party.NumberOfAllMembers + "/" + party.Party.PartySizeLimit + ", list " + expectedList.Count);
                if (!full || !listOk)
                {
                    goto cleanupChecks;
                }

                int lowBefore = party.MemberRoster.GetTroopCount(offLow);
                int highBefore = party.MemberRoster.GetTroopCount(offHigh);
                int rootBefore = party.MemberRoster.GetTroopCount(rootTroop);
                int lowWoundedBefore = Wounded(party, offLow);
                int partyGoldBefore = party.PartyTradeGold;
                long mainGold = Hero.MainHero.Gold;

                // Release OFF.
                int offResult = releaser.ReleaseNow(party);
                ctx.Check("release.off-releases-nothing", offResult == 0 && party.MemberRoster.GetTroopCount(offLow) == lowBefore,
                    "with the release switch off nothing is released", "returned " + offResult + ", " + offLowId + " " + lowBefore + " -> " + party.MemberRoster.GetTroopCount(offLow));

                // Release ON, no plan.
                SetRelease(mcm, musterSettings, true, Cap);
                allowance.RemovePlan(leader);
                int noPlanResult = releaser.ReleaseNow(party);
                ctx.Check("release.no-plan-releases-nothing", noPlanResult == 0 && party.MemberRoster.GetTroopCount(offLow) == lowBefore,
                    "a party without a plan releases nothing", "returned " + noPlanResult);
                service.SetPlan(leader, plan);

                // Release ON, plan, cap 5.
                bool alone = !ClanParties().Any(p => p != party && PlanAwareVolunteerModel.TryGetManaged(p.LeaderHero, out MobileParty m, out MusterPlan other));
                long releaseOffset = CompanionFixture.LogLength();
                int released = alone ? releaser.RunWeekly() : releaser.ReleaseNow(party);
                ctx.Log("release path: " + (alone ? "RunWeekly (no other plan-managed party in the clan)" : "ReleaseNow (other plan-managed parties exist)"));
                ctx.Check("release.cap-respected", released == Cap && lowBefore - party.MemberRoster.GetTroopCount(offLow) == Cap,
                    "exactly " + Cap + " x " + offLowId + " (lowest tier) released", "returned " + released + ", " + offLowId + " " + lowBefore + " -> " + party.MemberRoster.GetTroopCount(offLow));
                ctx.Check("release.healthy-first", Wounded(party, offLow) == lowWoundedBefore,
                    "the " + OffLowWounded + " wounded " + offLowId + " stay (healthy units go first)", lowWoundedBefore + " -> " + Wounded(party, offLow));
                ctx.Check("release.higher-tier-and-plan-path-untouched",
                    party.MemberRoster.GetTroopCount(offHigh) == highBefore && party.MemberRoster.GetTroopCount(rootTroop) == rootBefore,
                    offHighId + " stays " + highBefore + ", " + rootId + " stays " + rootBefore,
                    offHighId + " " + party.MemberRoster.GetTroopCount(offHigh) + ", " + rootId + " " + party.MemberRoster.GetTroopCount(rootTroop));
                ctx.Check("release.gold-unchanged", Hero.MainHero.Gold == mainGold && party.PartyTradeGold == partyGoldBefore,
                    "the player's gold (" + mainGold + ") and the party's gold (" + partyGoldBefore + ") are unchanged",
                    "player " + Hero.MainHero.Gold + ", party " + party.PartyTradeGold);
                ctx.Check("log.release-line", CountLines(releaseOffset, "muster", leader, "release " + Cap + " x " + offLowId) == 1,
                    "one 'muster <leader>: ... release " + Cap + " x " + offLowId + "' line", CountLines(releaseOffset, "muster", leader, "release ").ToString());

                // Same week again: the party is made full again with planned-path troops, so only the weekly cap can stop a second release.
                party.MemberRoster.AddToCounts(rootTroop, Cap);
                int again = releaser.ReleaseNow(party);
                ctx.Check("release.weekly-cap-holds", again == 0, "a second release in the same week releases nothing", "returned " + again);
            }
            finally
            {
                // Independent steps: a throw in one is logged and must not skip the next.
                Guarded(ctx, "cancel trip", () =>
                {
                    if (leader != null)
                    {
                        trips.CancelTrip(leader);
                    }
                });
                // Read before the account is removed below: afterwards there is no trip state left to look at.
                Guarded(ctx, "read trip state", () =>
                {
                    TripPhase phase = trips.GetTrip(leader).Phase;
                    tripPhaseAfterCancel = phase.ToString();
                    tripEnded = phase != TripPhase.Travelling && phase != TripPhase.Arrived;
                    tripListed = allowance.HeroesWithActiveTrip().Any(h => h == leader);
                });
                Guarded(ctx, "restore settings", () =>
                {
                    // MCM first and Apply (it overwrites the plain objects from the MCM instance), then the plain values as found.
                    if (mcm != null)
                    {
                        mcm.MusterRelease = oldMcmRelease;
                        mcm.MusterReleaseMaxPerWeek = oldMcmCap;
                        SettingsBridge.Apply();
                    }

                    allowanceSettings.Enabled = oldEnabled;
                    tripSettings.AutomaticShoppingTrips = oldShopTrips;
                    tripSettings.AutomaticRecruitmentTrips = oldRecruitTrips;
                    tripSettings.DaysWithoutRecruitBeforeTrip = oldRecruitDays;
                    musterSettings.ReleaseUnwantedTroops = oldRelease;
                    musterSettings.MaxReleasedPerWeek = oldCap;
                });
                foreach (LeaderSnapshot snapshot in otherLeaders)
                {
                    LeaderSnapshot captured = snapshot;
                    Guarded(ctx, "restore trip state of " + captured.Hero.StringId, () =>
                    {
                        bool wasActive = captured.Trip.Phase == TripPhase.Travelling || captured.Trip.Phase == TripPhase.Arrived;
                        if (!wasActive)
                        {
                            trips.CancelTrip(captured.Hero); // ends a trip this run started (party back to the AI)
                        }

                        allowance.SetTripState(captured.Hero, captured.Trip);
                        allowance.SetRecruitClockDay(captured.Hero, captured.RecruitClock);
                    });
                }

                Restore(ctx, allowance, behavior, leader, party);
            }

            cleanupChecks:
            ctx.Log("cleanup checks (" + strayCancelled + " trip(s) of other leaders cancelled again)");
            bool settingsBack = allowanceSettings.Enabled == oldEnabled && tripSettings.AutomaticShoppingTrips == oldShopTrips
                && tripSettings.AutomaticRecruitmentTrips == oldRecruitTrips && tripSettings.DaysWithoutRecruitBeforeTrip == oldRecruitDays
                && musterSettings.ReleaseUnwantedTroops == oldRelease && musterSettings.MaxReleasedPerWeek == oldCap;
            ctx.Check("cleanup.settings-restored", settingsBack, "allowance, trip and muster settings are back as found", settingsBack ? "ok" : "differs");
            // Trip state of the leader was read in the finally, after the cancel and before the account was removed.
            ctx.Check("cleanup.trip-ended", tripEnded, "no active trip for the leader after the cancel", tripPhaseAfterCancel);
            ctx.Check("cleanup.no-active-trip-entry", !tripListed, "the leader is not listed among active trips", tripListed ? "listed" : "ok");
            bool othersBack = true;
            string othersDetail = otherLeaders.Count + " other leader(s) compared";
            try
            {
                foreach (LeaderSnapshot snapshot in otherLeaders)
                {
                    TripPhase nowPhase = allowance.GetTripState(snapshot.Hero).Phase;
                    double nowClock = allowance.GetRecruitClockDay(snapshot.Hero);
                    if (nowPhase != snapshot.Trip.Phase || nowClock != snapshot.RecruitClock)
                    {
                        othersBack = false;
                        othersDetail = snapshot.Hero.StringId + ": trip " + snapshot.Trip.Phase + " -> " + nowPhase + ", clock " + snapshot.RecruitClock + " -> " + nowClock;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                othersBack = false;
                othersDetail = "comparison failed: " + ex.GetType().Name + ": " + ex.Message;
            }

            ctx.Check("cleanup.other-leaders-restored", othersBack, "trip state and recruit clock of the other leaders are as at the start", othersDetail);
            bool gone = leader.Clan != Clan.PlayerClan && !behavior.HasProfile(leader);
            ctx.Check("cleanup.companion-removed", gone, "the hired companion left the clan and has no profile", gone ? "ok" : "still present");
            bool partyGone = party == null || !party.IsActive;
            ctx.Check("cleanup.party-gone", partyGone, "the second party is destroyed", partyGone ? "ok" : "still active");
            MusterPlan leftover;
            bool planGone = !allowance.TryGetPlan(leader, out leftover) || leftover == null;
            ctx.Check("cleanup.plan-removed", planGone, "no plan stored for the removed leader", planGone ? "ok" : "still stored");
            AllowanceAccount leftAccount;
            bool accountGone = !allowance.TryGetAccount(leader, out leftAccount);
            ctx.Check("cleanup.account-removed", accountGone, "no allowance account for the removed leader", accountGone ? "ok" : "still stored");
            ctx.Check("cleanup.player-gold-unchanged", Hero.MainHero.Gold == mainGoldStart, "the player's gold is as at the start (" + mainGoldStart + ")", Hero.MainHero.Gold.ToString());
        }

        /// <summary>Sets release switch and weekly cap in the plain settings and, when MCM is loaded, in its instance (RunWeekly re-applies those).</summary>
        private static void SetRelease(CompanionSuiteMcmSettings mcm, MusterSettings plain, bool release, int cap)
        {
            plain.ReleaseUnwantedTroops = release;
            plain.MaxReleasedPerWeek = cap;
            if (mcm != null)
            {
                mcm.MusterRelease = release;
                mcm.MusterReleaseMaxPerWeek = cap;
                SettingsBridge.Apply();
            }
        }

        /// <summary>One daily trip pass; trips it starts for other leaders of the clan are cancelled again. Returns how many.</summary>
        private static int RunDailyGuarded(TripService trips, AllowanceBehavior allowance, Hero leader)
        {
            var before = new HashSet<Hero>(allowance.HeroesWithActiveTrip());
            trips.RunDaily();
            int cancelled = 0;
            foreach (Hero hero in allowance.HeroesWithActiveTrip())
            {
                if (hero != leader && !before.Contains(hero) && trips.CancelTrip(hero))
                {
                    cancelled++;
                }
            }

            return cancelled;
        }

        private static IEnumerable<MobileParty> ClanParties()
        {
            return Clan.PlayerClan.WarPartyComponents
                .Select(c => c.MobileParty)
                .Where(p => p != null && p.LeaderHero != null && p != MobileParty.MainParty);
        }

        private static int Wounded(MobileParty party, CharacterObject troop)
        {
            foreach (TroopRosterElement element in party.MemberRoster.GetTroopRoster())
            {
                if (element.Character == troop)
                {
                    return element.WoundedNumber;
                }
            }

            return 0;
        }

        private static int CountLines(long offset, string tag, Hero leader, string marker)
        {
            string appended = CompanionFixture.ReadLogSince(offset);
            return appended == null ? -1 : appended.Split('\n').Count(l => l.Contains(tag + " " + leader.Name + ":") && l.Contains(marker));
        }

        private static CharacterObject Troop(string id)
        {
            return MBObjectManager.Instance.GetObject<CharacterObject>(id);
        }

        private sealed class LeaderSnapshot
        {
            public LeaderSnapshot(Hero hero, TripState trip, double recruitClock)
            {
                Hero = hero;
                Trip = trip;
                RecruitClock = recruitClock;
            }

            public Hero Hero { get; }

            public TripState Trip { get; }

            public double RecruitClock { get; }
        }

        /// <summary>Runs one cleanup step; a throw is logged and swallowed so the next step still runs.</summary>
        private static void Guarded(IScenarioContext ctx, string step, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ctx.Log("cleanup step '" + step + "' failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Sets the leader's own gold to the target; the difference goes to or comes from nowhere (no player gold involved).</summary>
        private static void SetLeaderGold(Hero leader, int target)
        {
            int diff = target - leader.Gold;
            if (diff > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, leader, diff, true);
            }
            else if (diff < 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(leader, null, -diff, true);
            }
        }

        /// <summary>Removes plan and account, destroys the party (and with it the test troops) and removes the hired hero. Synchronous, runs in finally; each step on its own.</summary>
        private static void Restore(IScenarioContext ctx, AllowanceBehavior allowance, CompanionSuiteBehavior behavior, Hero leader, MobileParty party)
        {
            if (leader != null)
            {
                Guarded(ctx, "remove plan", () => allowance.RemovePlan(leader));
                Guarded(ctx, "remove account", () => allowance.RemoveAccount(leader));
            }

            if (party != null && party != MobileParty.MainParty && party.IsActive)
            {
                Guarded(ctx, "leave settlement", () =>
                {
                    if (party.CurrentSettlement != null)
                    {
                        LeaveSettlementAction.ApplyForParty(party);
                    }
                });
                Guarded(ctx, "destroy party", () => DestroyPartyAction.Apply(null, party));
            }

            if (leader != null)
            {
                Guarded(ctx, "remove companion", () =>
                {
                    if (leader.Clan == Clan.PlayerClan)
                    {
                        RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, leader);
                    }
                });
                Guarded(ctx, "remove profile", () => behavior.RemoveProfile(leader));
            }
        }
    }
}
