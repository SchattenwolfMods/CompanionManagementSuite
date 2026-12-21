using System;
using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using CompanionSuite.Trips;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Shopping trips of party leaders: the manual order (dialog, Clan panel button, test rig), the automatic
    /// trip after N days without a purchase, the hourly watchdog and arrival handling. The trip state is saved
    /// in the leader's <see cref="Persistence.AllowanceData"/> entry, so a trip needs an allowance account.
    /// </summary>
    public sealed class TripService
    {
        private readonly AllowanceBehavior _behavior;
        private readonly PartyTripController _controller;

        // Not saved: the party each active trip was started with, by trip owner. The hero's own PartyBelongedTo is
        // unreliable once he died or lost the party, so cancel and cleanup go through this map. After a load it fills
        // again from the hourly and AI ticks.
        private readonly Dictionary<Hero, MobileParty> _tripParties = new Dictionary<Hero, MobileParty>();

        public TripService(AllowanceBehavior behavior, PartyTripController controller)
        {
            _behavior = behavior;
            _controller = controller;
        }

        private static double NowDays
        {
            get { return CampaignTime.Now.ToDays; }
        }

        #region Orders

        /// <summary>
        /// Manual order: sends the leader's party to the nearest friendly, reachable, unbesieged town with a market
        /// and starts the trip. When the party already is in that town it shops right away. Refused (with a reason)
        /// while a trip is active, in an army, battle or siege, without an allowance account, or without any town.
        /// </summary>
        public TripResult SendToMarket(Hero leader)
        {
            try
            {
                TripResult result = Start(leader, TripPurpose.Shopping, null);
                string who = leader != null ? leader.Name.ToString() : "(null hero)";
                if (result.Started)
                {
                    SuiteLog.Decision("trip", who, "manual order", "send to market " + result.TownName, "idle",
                        result.ArrivedAtOnce ? "arrived at once" : "travelling");
                    SuiteLog.Count("trip", ProofOutcome.Changed);
                }
                else
                {
                    SuiteLog.Skip("trip", who, "manual order refused: " + result.Refusal);
                }

                return result;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("trip send to market", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
                return TripResult.Refused(TripRefusal.Error);
            }
        }

        /// <summary>Cancels the leader's active trip (manual); false if there was none. The AI takes over at once.</summary>
        public bool CancelTrip(Hero leader)
        {
            try
            {
                TripState state = _behavior.GetTripState(leader);
                if (state.Phase != TripPhase.Travelling && state.Phase != TripPhase.Arrived)
                {
                    return false;
                }

                state.Cancel(TripCancelReason.Manual);
                _behavior.SetTripState(leader, state);
                _controller.Restore(TakeTripParty(leader), true);
                SuiteLog.Decision("trip", leader.Name.ToString(), "manual order", "cancel trip", "travelling", "cancelled");
                SuiteLog.Count("trip", ProofOutcome.Changed);
                return true;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("trip cancel", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
                return false;
            }
        }

        /// <summary>A copy of the leader's trip state (Idle if none); changing it does not change the save.</summary>
        public TripState GetTrip(Hero leader)
        {
            return _behavior.GetTripState(leader);
        }

        private TripResult Start(Hero leader, TripPurpose purpose, string cultureId)
        {
            TripRefusal refusal = CheckCanStart(leader, purpose);
            if (refusal != TripRefusal.None)
            {
                return TripResult.Refused(refusal);
            }

            MobileParty party = leader.PartyBelongedTo;
            TownCandidate chosen = TripPlanner.ChooseTown(
                PartyTripController.ReadSituation(party),
                PartyTripController.BuildCandidates(party),
                purpose,
                cultureId);
            if (chosen == null)
            {
                return TripResult.Refused(TripRefusal.NoTown);
            }

            Settlement town = PartyTripController.FindTown(chosen.SettlementId);
            if (town == null)
            {
                return TripResult.Refused(TripRefusal.NoTown);
            }

            string townName = town.Name.ToString();
            TripState state = _behavior.GetTripState(leader);
            state.Start(town.StringId, NowDays, purpose);

            if (party.CurrentSettlement == town)
            {
                // Already there: no travelling, shop right now. Arrive first, Complete only works from Arrived.
                state.Arrive();
                _behavior.SetTripState(leader, state);
                FinishArrival(leader, party, town, state);
                return TripResult.Success(town.StringId, townName, true);
            }

            if (!_controller.Begin(party, town))
            {
                return TripResult.Refused(TripRefusal.NoRoute, townName);
            }

            _behavior.SetTripState(leader, state);
            _tripParties[leader] = party;
            if (purpose == TripPurpose.Recruitment)
            {
                PlayerMessages.TripStartedRecruit(leader.Name.ToString(), townName, AllowanceSettings.Current.ShowMessages);
            }
            else
            {
                PlayerMessages.TripStarted(leader.Name.ToString(), townName, AllowanceSettings.Current.ShowMessages);
            }

            return TripResult.Success(town.StringId, townName, false);
        }

        /// <summary><see cref="TripRefusal.None"/> if a trip may start for this leader now, else the reason why not.</summary>
        private TripRefusal CheckCanStart(Hero leader, TripPurpose purpose)
        {
            if (!AllowanceSettings.Current.Enabled)
            {
                return TripRefusal.AllowanceOff;
            }

            if (leader == null || !HeroEligibility.IsManageable(leader) || !HeroEligibility.IsOwnPartyLeader(leader))
            {
                return TripRefusal.NotLeader;
            }

            MobileParty party = leader.PartyBelongedTo;
            if (party == null || party == MobileParty.MainParty)
            {
                return TripRefusal.InMainParty;
            }

            AllowanceAccount account;
            if (!_behavior.TryGetAccount(leader, out account))
            {
                return TripRefusal.NoAccount;
            }

            if (purpose == TripPurpose.Shopping && !account.ShopsOnOwn)
            {
                return TripRefusal.ShoppingOff;
            }

            TripState state = _behavior.GetTripState(leader);
            if (state.Phase == TripPhase.Travelling || state.Phase == TripPhase.Arrived)
            {
                return TripRefusal.AlreadyOnTrip;
            }

            PartySituation situation = PartyTripController.ReadSituation(party);
            if (situation.InArmy) return TripRefusal.InArmy;
            if (situation.InMapEvent) return TripRefusal.InBattle;
            if (situation.InSiege) return TripRefusal.InSiege;
            return TripRefusal.None;
        }

        #endregion

        #region Automatic trips

        private static List<Hero> ClanLeaders()
        {
            var leaders = new List<Hero>();
            foreach (WarPartyComponent component in Clan.PlayerClan.WarPartyComponents)
            {
                Hero leader = component.MobileParty != null ? component.MobileParty.LeaderHero : null;
                if (HeroEligibility.IsOwnPartyLeader(leader) && !leaders.Contains(leader))
                {
                    leaders.Add(leader);
                }
            }

            return leaders;
        }

        /// <summary>Stops every running recruitment clock, also those of account heroes who no longer lead a party.</summary>
        private void ResetAllRecruitClocks()
        {
            foreach (Hero hero in _behavior.HeroesWithRecruitClock())
            {
                ResetRecruitClock(hero);
            }
        }

        /// <summary>A hero who lost the party keeps no running clock: on a new party the first pass would otherwise see a stale one.</summary>
        private void ResetRecruitClocksOutside(List<Hero> leaders)
        {
            foreach (Hero hero in _behavior.HeroesWithRecruitClock())
            {
                if (!leaders.Contains(hero))
                {
                    ResetRecruitClock(hero);
                }
            }
        }

        /// <summary>
        /// Daily pass: ends trips of heroes who no longer lead their own party, then starts an automatic trip for every
        /// leader whose days since the last purchase and available budget reach the thresholds. A leader never seen before
        /// starts its clock now; a started trip counts as a purchase day, so a cancelled trip does not restart at once.
        /// Then, per leader, the recruitment pass runs (after the shopping check, so a trip just started counts as active),
        /// and the recruit clock of every account hero who no longer leads a party is stopped (<see cref="ResetRecruitClocksOutside"/>).
        /// </summary>
        public void RunDaily()
        {
            if (Clan.PlayerClan == null)
            {
                return;
            }

            if (!AllowanceSettings.Current.Enabled)
            {
                // Recruitment trips depend on the allowance switch: the clocks stop, so switching it on again cannot fire a trip at once.
                ResetAllRecruitClocks();
                return;
            }

            foreach (Hero hero in _behavior.HeroesWithActiveTrip())
            {
                if (!HeroEligibility.IsOwnPartyLeader(hero))
                {
                    Drop(hero, TripCancelReason.LeaderLost);
                }
            }

            TripSettings settings = TripSettings.Current;
            if (!settings.AutomaticRecruitmentTrips)
            {
                ResetAllRecruitClocks();
            }

            if (!settings.AutomaticShoppingTrips && !settings.AutomaticRecruitmentTrips)
            {
                return;
            }

            List<Hero> leaders = ClanLeaders();
            ResetRecruitClocksOutside(leaders);

            double now = NowDays;
            foreach (Hero leader in leaders)
            {
                try
                {
                    if (settings.AutomaticShoppingTrips)
                    {
                        TryAutomaticTrip(leader, settings, now);
                    }

                    // After the shopping check: a trip it just started counts as active here.
                    if (settings.AutomaticRecruitmentTrips)
                    {
                        TryRecruitmentTrip(leader, settings, now);
                    }
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("trip automatic " + leader.Name, ex);
                    SuiteLog.Count("trip", ProofOutcome.Failed);
                }
            }
        }

        private void TryAutomaticTrip(Hero leader, TripSettings settings, double now)
        {
            AllowanceAccount account;
            if (!_behavior.TryGetAccount(leader, out account) || !account.ShopsOnOwn)
            {
                SuiteLog.Count("trip", ProofOutcome.Skipped); // every day for every leader: counted, not written
                return;
            }

            double last = _behavior.GetLastPurchaseDay(leader);
            if (last <= 0)
            {
                // The clock starts now, staggered per hero so a clan's leaders do not all set off on the same day.
                _behavior.SetLastPurchaseDay(leader, TripPlanner.ClockStartDay(leader.StringId, now));
                return;
            }

            TripState state = _behavior.GetTripState(leader);
            bool active = state.Phase == TripPhase.Travelling || state.Phase == TripPhase.Arrived;
            double reference = TripPlanner.ShoppingReferenceDay(last, state.StartedAtDays, state.Purpose);
            int daysSince = (int)Math.Floor(now - reference);
            int budget = account.AvailableBudget(Hero.MainHero.Gold, PlayerReserve.Current());
            PartySituation situation = PartyTripController.ReadSituation(leader.PartyBelongedTo);
            if (!TripPlanner.ShouldStartAutomaticTrip(settings, daysSince, budget, situation, active))
            {
                SuiteLog.Count("trip", ProofOutcome.Skipped); // not due yet: counted, not written
                return;
            }

            TripResult result = Start(leader, TripPurpose.Shopping, null);
            if (result.Started)
            {
                SuiteLog.Decision("trip", leader.Name.ToString(),
                    daysSince + " days without purchase, budget " + budget,
                    "automatic trip to " + result.TownName, "idle",
                    result.ArrivedAtOnce ? "arrived at once" : "travelling");
                SuiteLog.Count("trip", ProofOutcome.Changed);
            }
            else
            {
                SuiteLog.Skip("trip", leader.Name.ToString(), "automatic trip not started: " + result.Refusal);
            }
        }

        /// <summary>
        /// Recruitment trip (slice M2c) for a plan-managed party: the plan still has an open deficit and nobody was recruited for
        /// the configured number of days (the clock starts at the first pass that sees the deficit, see
        /// <see cref="TripPlanner.AdvanceRecruitClock"/>, and is reset by every recruit and by every recruitment trip started). The target is the
        /// nearest eligible town of the plan's culture. Needs an allowance entry (the trip state is saved there) but not the
        /// shopping switch.
        /// </summary>
        private void TryRecruitmentTrip(Hero leader, TripSettings settings, double now)
        {
            AllowanceAccount account;
            if (!_behavior.TryGetAccount(leader, out account))
            {
                SuiteLog.Count("trip", ProofOutcome.Skipped); // no account: no saved clock either
                return;
            }

            MobileParty party;
            MusterPlan plan;
            MusterService muster = SuiteServices.MusterService;
            if (muster == null || muster.Tree == null || !PlanAwareVolunteerModel.TryGetManaged(leader, out party, out plan))
            {
                ResetRecruitClock(leader); // not managed (any more): the clock must not run stale
                SuiteLog.Count("trip", ProofOutcome.Skipped); // every day for every leader: counted, not written
                return;
            }

            var planner = new MusterPlanner(muster.Tree);
            bool deficit = false;
            foreach (KeyValuePair<string, int> d in planner.Deficits(plan, muster.GetPartyCounts(leader)))
            {
                deficit |= d.Value > 0;
            }

            // A deficit the party cannot act on (full, no gold, starving) counts like no deficit for the clock: it only starts at
            // the first pass where a trip would be possible, so a party that is stuck for another reason never builds up a due trip.
            bool wanted = TripPlanner.RecruitTripWanted(deficit, party.Party.NumberOfAllMembers, party.Party.PartySizeLimit,
                leader.Gold, party.Party.IsStarving);
            double clock = _behavior.GetRecruitClockDay(leader);
            double advanced = TripPlanner.AdvanceRecruitClock(clock, wanted, now);
            if (advanced != clock)
            {
                _behavior.SetRecruitClockDay(leader, advanced);
            }

            if (!wanted || clock <= 0)
            {
                SuiteLog.Count("trip", ProofOutcome.Skipped);
                return; // nothing to recruit or no way to, or the clock just started
            }

            TripState state = _behavior.GetTripState(leader);
            bool active = state.Phase == TripPhase.Travelling || state.Phase == TripPhase.Arrived;
            int daysWithout = (int)Math.Floor(now - advanced);
            if (!TripPlanner.ShouldStartRecruitmentTrip(settings, wanted, daysWithout, PartyTripController.ReadSituation(party), active))
            {
                SuiteLog.Count("trip", ProofOutcome.Skipped); // not due yet: counted, not written
                return;
            }

            // A started trip restarts the clock, so a refused or cancelled one does not retry every day.
            _behavior.SetRecruitClockDay(leader, now);
            TripResult result = Start(leader, TripPurpose.Recruitment, plan.CultureId);
            if (result.Started)
            {
                SuiteLog.Decision("trip", leader.Name.ToString(),
                    daysWithout + " days without a recruit, open deficit (culture " + plan.CultureId + ")",
                    "recruitment trip to " + result.TownName, "idle",
                    result.ArrivedAtOnce ? "arrived at once" : "travelling");
                SuiteLog.Count("trip", ProofOutcome.Changed);
            }
            else
            {
                SuiteLog.Skip("trip", leader.Name.ToString(), "recruitment trip not started: " + result.Refusal);
            }
        }

        /// <summary>Stops a stale recruitment clock (0 = stopped); the next pass with something to recruit starts it fresh.</summary>
        private void ResetRecruitClock(Hero leader)
        {
            AllowanceAccount account;
            if (_behavior.TryGetAccount(leader, out account) && _behavior.GetRecruitClockDay(leader) != 0)
            {
                _behavior.SetRecruitClockDay(leader, 0);
            }
        }

        /// <summary>A plan-managed leader's party recruited someone: the recruitment clock starts over.</summary>
        public void NoteRecruited(Hero leader)
        {
            _behavior.SetRecruitClockDay(leader, NowDays);
        }

        #endregion

        #region Watchdog and arrival

        /// <summary>
        /// Hourly, for every party and before any leader filter: ends the trip of a leader who no longer leads the party it
        /// was started with (died, was replaced, party gone), and hands that party back to the AI.
        /// </summary>
        public void CancelIfLeaderLost(MobileParty party)
        {
            if (party == null || _tripParties.Count == 0)
            {
                return;
            }

            Hero owner = null;
            foreach (KeyValuePair<Hero, MobileParty> entry in _tripParties)
            {
                if (entry.Value == party && entry.Key != party.LeaderHero)
                {
                    owner = entry.Key;
                    break;
                }
            }

            if (owner != null)
            {
                Drop(owner, TripCancelReason.LeaderLost);
            }
        }

        /// <summary>
        /// Hourly watchdog step for one party; does nothing unless its leader is on a trip. It evaluates cancel and arrival
        /// and asks the AI to rethink when the party is not heading for the town; it never issues a move order (the AI tick
        /// scoring, <see cref="OnAiTick"/>, keeps the party going).
        /// </summary>
        public void CheckParty(MobileParty party)
        {
            Hero leader = party != null ? party.LeaderHero : null;
            if (leader == null)
            {
                return;
            }

            TripState state = _behavior.GetTripState(leader);
            if (state.Phase != TripPhase.Travelling)
            {
                return;
            }

            MobileParty owned;
            if (_tripParties.TryGetValue(leader, out owned) && owned != party)
            {
                // The leader moved to another party: the trip belonged to the old one.
                Drop(leader, TripCancelReason.LeaderLost);
                return;
            }

            _tripParties[leader] = party;

            if (!AllowanceSettings.Current.Enabled)
            {
                // Master switch off: no trips; the party goes back to the AI without a message.
                state.Cancel(TripCancelReason.Manual);
                _behavior.SetTripState(leader, state);
                _tripParties.Remove(leader);
                _controller.Restore(party, true);
                SuiteLog.Decision("trip", leader.Name.ToString(), "allowance switched off", "cancel trip", "travelling", "cancelled");
                SuiteLog.Count("trip", ProofOutcome.Changed);
                return;
            }

            Settlement town = PartyTripController.FindTown(state.TargetSettlementId);
            TripPhase phase = state.Evaluate(
                NowDays, PartyTripController.ReadSituation(party), PartyTripController.ReadTarget(party, town), TripSettings.Current);
            switch (phase)
            {
                case TripPhase.Cancelled:
                    _behavior.SetTripState(leader, state);
                    EndCancelled(leader, party, state.CancelReason);
                    break;
                case TripPhase.Arrived:
                    _behavior.SetTripState(leader, state);
                    FinishArrival(leader, party, town, state);
                    break;
                default:
                    if (!_controller.IsHeadingTo(party, town))
                    {
                        MobileParty.NavigationType navType;
                        float distance;
                        bool fromPort;
                        if (!PartyTripController.TryGetRoute(party, town, out navType, out distance, out fromPort))
                        {
                            state.Cancel(TripCancelReason.TargetLost);
                            _behavior.SetTripState(leader, state);
                            EndCancelled(leader, party, TripCancelReason.TargetLost);
                        }
                        else
                        {
                            _controller.Rethink(party);
                        }
                    }

                    break;
            }
        }

        /// <summary>
        /// AI think tick (<c>CampaignEvents.AiHourlyTickEvent</c>): while the party's leader is on a trip, adds the
        /// high-scoring visit behaviour for the target town to the party's think table.
        /// </summary>
        public void OnAiTick(MobileParty party, PartyThinkParams think)
        {
            Hero leader = party != null ? party.LeaderHero : null;
            if (leader == null || !AllowanceSettings.Current.Enabled)
            {
                return;
            }

            TripState state = _behavior.GetTripState(leader);
            if (state.Phase != TripPhase.Travelling)
            {
                return;
            }

            MobileParty owned;
            if (_tripParties.TryGetValue(leader, out owned) && owned != party)
            {
                return;
            }

            Settlement town = PartyTripController.FindTown(state.TargetSettlementId);
            if (town != null)
            {
                _controller.AddTripScore(party, town, think);
            }
        }

        /// <summary>Re-checks every active trip now (war declared, siege started) instead of waiting for the hourly tick.</summary>
        public void CheckAllTrips()
        {
            foreach (Hero hero in _behavior.HeroesWithActiveTrip())
            {
                try
                {
                    MobileParty party;
                    CheckParty(_tripParties.TryGetValue(hero, out party) ? party : hero.PartyBelongedTo);
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("trip check " + hero.Name, ex);
                    SuiteLog.Count("trip", ProofOutcome.Failed);
                }
            }
        }

        /// <summary>
        /// The party entered a town. If that is the target of its leader's trip: re-check the cancel rules, shop (ignoring any
        /// earlier visit mark), finish the trip and give the party back to the AI. Returns true when the entry was a trip
        /// arrival and has been dealt with (also when a cancel rule ended the trip instead).
        /// </summary>
        public bool TryHandleArrival(MobileParty party, Settlement settlement)
        {
            Hero leader = party != null ? party.LeaderHero : null;
            if (leader == null || settlement == null)
            {
                return false;
            }

            TripState state = _behavior.GetTripState(leader);
            if (state.Phase != TripPhase.Travelling
                || !string.Equals(state.TargetSettlementId, settlement.StringId, StringComparison.Ordinal))
            {
                return false;
            }

            TripPhase phase = state.Evaluate(
                NowDays, PartyTripController.ReadSituation(party), PartyTripController.ReadTarget(party, settlement), TripSettings.Current);
            _behavior.SetTripState(leader, state);
            if (phase == TripPhase.Cancelled)
            {
                EndCancelled(leader, party, state.CancelReason);
                return false;
            }

            FinishArrival(leader, party, settlement, state);

            // A recruitment trip only ended; the visit is otherwise a normal town entry (the leader shops as on any visit).
            return state.Purpose != TripPurpose.Recruitment;
        }

        private void FinishArrival(Hero leader, MobileParty party, Settlement town, TripState state)
        {
            try
            {
                if (state.Purpose == TripPurpose.Recruitment)
                {
                    // The recruiter runs on the settlement entry that follows (and daily while the party stays).
                    SuiteLog.Decision("trip", leader.Name.ToString(), "town " + town.Name, "arrived, recruiting", "travelling", "completed");
                    SuiteLog.Count("trip", ProofOutcome.Changed);
                    return;
                }

                ShoppingResult result = _behavior.ShopOnArrival(party, town);
                SuiteLog.Decision("trip", leader.Name.ToString(), "town " + town.Name,
                    "arrived, shopping " + (result != null && result.Ran ? "ran" : "skipped: " + (result != null ? result.SkipReason : "no shopping service")),
                    "travelling", "completed");
                SuiteLog.Count("trip", ProofOutcome.Changed);
            }
            finally
            {
                state.Complete();
                _behavior.SetTripState(leader, state);
                _tripParties.Remove(leader);
                _controller.Restore(party, false);
            }
        }

        private void EndCancelled(Hero leader, MobileParty party, TripCancelReason reason)
        {
            _tripParties.Remove(leader);
            bool halt = reason == TripCancelReason.War || reason == TripCancelReason.TownBesieged
                || reason == TripCancelReason.Timeout || reason == TripCancelReason.TargetLost;
            _controller.Restore(party, halt);
            SuiteLog.Decision("trip", leader.Name.ToString(), "reason " + reason, "cancel trip", "travelling", "cancelled");
            SuiteLog.Count("trip", ProofOutcome.Changed);
            PlayerMessages.TripCancelled(leader.Name.ToString(), reason, _behavior.GetTripState(leader).Purpose, AllowanceSettings.Current.ShowMessages);
        }

        /// <summary>
        /// The leader is gone (died, lost the party) or lost the account: ends an active trip without a message and gives
        /// the party the trip was started with back to the AI. The party comes from the runtime owner map, because the
        /// hero's own <c>PartyBelongedTo</c> is already null or another party once he died or was replaced.
        /// </summary>
        public void Drop(Hero hero, TripCancelReason reason)
        {
            try
            {
                TripState state = _behavior.GetTripState(hero);
                MobileParty party = TakeTripParty(hero);
                if (state.Phase != TripPhase.Travelling && state.Phase != TripPhase.Arrived)
                {
                    return;
                }

                state.Cancel(reason);
                _behavior.SetTripState(hero, state);
                _controller.Restore(party, hero.IsAlive && reason != TripCancelReason.LeaderLost);
                SuiteLog.Decision("trip", hero.Name.ToString(), "reason " + reason, "drop trip", "travelling", "cancelled");
                SuiteLog.Count("trip", ProofOutcome.Changed);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("trip drop", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
            }
        }

        /// <summary>Removes and returns the party a hero's trip belongs to (the owner map; falls back to his current party).</summary>
        private MobileParty TakeTripParty(Hero hero)
        {
            MobileParty party;
            if (hero != null && _tripParties.TryGetValue(hero, out party))
            {
                _tripParties.Remove(hero);
                return party;
            }

            return hero != null ? hero.PartyBelongedTo : null;
        }

        #endregion
    }
}
