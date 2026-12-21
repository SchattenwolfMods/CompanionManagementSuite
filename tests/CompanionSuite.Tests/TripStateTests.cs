using CompanionSuite.Trips;
using Xunit;

namespace CompanionSuite.Tests
{
    public class TripStateTests
    {
        private static readonly TripSettings Cfg = new TripSettings(); // max 10 days

        private static TripState Travelling(double start = 100)
        {
            var t = new TripState();
            t.Start("town_1", start);
            return t;
        }

        private static TripPhase Eval(TripState t, double now, PartySituation sit = null, TargetStatus tgt = null)
        {
            return t.Evaluate(now, sit ?? PartySituation.Free, tgt ?? TargetStatus.Fine(), Cfg);
        }

        [Fact]
        public void New_IsIdle()
        {
            var t = new TripState();
            Assert.Equal(TripPhase.Idle, t.Phase);
            Assert.Equal(TripCancelReason.None, t.CancelReason);
        }

        [Fact]
        public void Start_MovesToTravelling_RecordsTargetAndTime()
        {
            var t = Travelling(100);
            Assert.Equal(TripPhase.Travelling, t.Phase);
            Assert.Equal("town_1", t.TargetSettlementId);
            Assert.Equal(100, t.StartedAtDays);
        }

        [Fact]
        public void Evaluate_EnRoute_StaysTravelling()
        {
            var t = Travelling();
            Assert.Equal(TripPhase.Travelling, Eval(t, 102));
        }

        [Fact]
        public void Evaluate_AtTarget_Arrives()
        {
            var t = Travelling();
            Assert.Equal(TripPhase.Arrived, Eval(t, 103, tgt: TargetStatus.Fine(partyIsAtTarget: true)));
            Assert.Equal(TripPhase.Arrived, t.Phase);
        }

        [Fact]
        public void Complete_AfterArrival_IsDone()
        {
            var t = Travelling();
            Eval(t, 103, tgt: TargetStatus.Fine(true));
            t.Complete();
            Assert.Equal(TripPhase.Done, t.Phase);
        }

        [Fact]
        public void Complete_WhileTravelling_HasNoEffect()
        {
            var t = Travelling();
            t.Complete();
            Assert.Equal(TripPhase.Travelling, t.Phase);
        }

        // ---- AC4: each cancel reason ----

        private static void AssertCancelled(TripState t, TripPhase result, TripCancelReason reason)
        {
            Assert.Equal(TripPhase.Cancelled, result);
            Assert.Equal(TripPhase.Cancelled, t.Phase);
            Assert.Equal(reason, t.CancelReason);
        }

        [Fact]
        public void Cancel_Army()
        {
            var t = Travelling();
            AssertCancelled(t, Eval(t, 101, new PartySituation(true, false, false)), TripCancelReason.Army);
        }

        [Fact]
        public void Cancel_Battle()
        {
            var t = Travelling();
            AssertCancelled(t, Eval(t, 101, new PartySituation(false, true, false)), TripCancelReason.Battle);
        }

        [Fact]
        public void Cancel_Siege()
        {
            var t = Travelling();
            AssertCancelled(t, Eval(t, 101, new PartySituation(false, false, true)), TripCancelReason.Siege);
        }

        [Fact]
        public void Cancel_War()
        {
            var t = Travelling();
            AssertCancelled(t, Eval(t, 101, tgt: new TargetStatus(true, true, false, false)), TripCancelReason.War);
        }

        [Fact]
        public void Cancel_TownBesieged()
        {
            var t = Travelling();
            AssertCancelled(t, Eval(t, 101, tgt: new TargetStatus(true, false, true, false)), TripCancelReason.TownBesieged);
        }

        [Fact]
        public void Cancel_TargetLost()
        {
            var t = Travelling();
            AssertCancelled(t, Eval(t, 101, tgt: new TargetStatus(false, false, false, false)), TripCancelReason.TargetLost);
        }

        [Fact]
        public void Cancel_Manual()
        {
            var t = Travelling();
            t.Cancel(TripCancelReason.Manual);
            Assert.Equal(TripPhase.Cancelled, t.Phase);
            Assert.Equal(TripCancelReason.Manual, t.CancelReason);
        }

        [Theory]
        [InlineData(TripCancelReason.LeaderLost)]
        [InlineData(TripCancelReason.TargetLost)]
        public void Cancel_RecordsTheGivenReason(TripCancelReason reason)
        {
            var t = Travelling();
            t.Cancel(reason);
            Assert.Equal(TripPhase.Cancelled, t.Phase);
            Assert.Equal(reason, t.CancelReason);
        }

        [Fact]
        public void Cancel_FromArrived_Works_FromIdleAndDone_NoEffect()
        {
            var arrived = Travelling();
            arrived.Arrive();
            arrived.Cancel(TripCancelReason.LeaderLost);
            Assert.Equal(TripCancelReason.LeaderLost, arrived.CancelReason);

            var idle = new TripState();
            idle.Cancel(TripCancelReason.LeaderLost);
            Assert.Equal(TripPhase.Idle, idle.Phase);

            var done = Travelling();
            done.Arrive();
            done.Complete();
            done.Cancel(TripCancelReason.LeaderLost);
            Assert.Equal(TripPhase.Done, done.Phase);
            Assert.Equal(TripCancelReason.None, done.CancelReason);
        }

        [Fact]
        public void Cancel_WithNone_IsRecordedAsManual()
        {
            var t = Travelling();
            t.Cancel(TripCancelReason.None);
            Assert.Equal(TripCancelReason.Manual, t.CancelReason);
        }

        // ---- K1: arriving at once (already in the target town) ----

        [Fact]
        public void Start_Arrive_Complete_IsDone()
        {
            var t = Travelling();
            t.Arrive();
            Assert.Equal(TripPhase.Arrived, t.Phase);
            t.Complete();
            Assert.Equal(TripPhase.Done, t.Phase);
        }

        [Fact]
        public void Complete_WhileStillTravelling_DoesNothing()
        {
            var t = Travelling();
            t.Complete();
            Assert.Equal(TripPhase.Travelling, t.Phase);
        }

        [Fact]
        public void Arrive_OutsideTravelling_DoesNothing()
        {
            var t = new TripState();
            t.Arrive();
            Assert.Equal(TripPhase.Idle, t.Phase);
        }

        // ---- V2: arrival after the deadline is an arrival ----

        [Fact]
        public void Timeout_PartyAtTarget_IsArrivalNotTimeout()
        {
            var t = Travelling(100);
            Assert.Equal(TripPhase.Arrived, Eval(t, 125, tgt: TargetStatus.Fine(true)));
            Assert.Equal(TripCancelReason.None, t.CancelReason);
        }

        // ---- timeout boundary ----

        [Fact]
        public void Timeout_ExactlyAtMax_StillTravelling()
        {
            var t = Travelling(100);
            Assert.Equal(TripPhase.Travelling, Eval(t, 110));
        }

        [Fact]
        public void Timeout_JustPastMax_Cancels()
        {
            var t = Travelling(100);
            AssertCancelled(t, Eval(t, 110.01), TripCancelReason.Timeout);
        }

        [Fact]
        public void Timeout_UsesConfiguredMax()
        {
            var t = Travelling(100);
            var phase = t.Evaluate(103.5, PartySituation.Free, TargetStatus.Fine(), new TripSettings { MaxTripDays = 3 });
            AssertCancelled(t, phase, TripCancelReason.Timeout);
        }

        [Fact]
        public void Arrival_BeforeTimeout_Wins()
        {
            var t = Travelling(100);
            Assert.Equal(TripPhase.Arrived, Eval(t, 109, tgt: TargetStatus.Fine(true)));
        }

        // ---- precedence and terminal states ----

        [Fact]
        public void Cancel_BeatsArrival()
        {
            var t = Travelling();
            var phase = Eval(t, 101, new PartySituation(true, false, false), TargetStatus.Fine(true));
            AssertCancelled(t, phase, TripCancelReason.Army);
        }

        [Fact]
        public void Precedence_ArmyBeforeBattleBeforeSiege()
        {
            var t = Travelling();
            Eval(t, 101, new PartySituation(true, true, true));
            Assert.Equal(TripCancelReason.Army, t.CancelReason);
            var u = Travelling();
            Eval(u, 101, new PartySituation(false, true, true));
            Assert.Equal(TripCancelReason.Battle, u.CancelReason);
        }

        [Fact]
        public void Evaluate_WhenIdle_DoesNothing()
        {
            var t = new TripState();
            Assert.Equal(TripPhase.Idle, Eval(t, 5, new PartySituation(true, true, true)));
        }

        [Fact]
        public void Evaluate_AfterCancelled_KeepsFirstReason()
        {
            var t = Travelling();
            Eval(t, 101, new PartySituation(true, false, false));
            Eval(t, 102, new PartySituation(false, true, false));
            Assert.Equal(TripCancelReason.Army, t.CancelReason);
        }

        [Fact]
        public void Evaluate_WhenArrived_IgnoresLaterChanges()
        {
            var t = Travelling();
            Eval(t, 103, tgt: TargetStatus.Fine(true));
            Assert.Equal(TripPhase.Arrived, Eval(t, 120, new PartySituation(true, false, false)));
        }

        [Fact]
        public void Start_AfterCancelled_BeginsFreshTrip()
        {
            var t = Travelling();
            t.Cancel(TripCancelReason.Manual);
            t.Start("town_2", 200);
            Assert.Equal(TripPhase.Travelling, t.Phase);
            Assert.Equal(TripCancelReason.None, t.CancelReason);
            Assert.Equal("town_2", t.TargetSettlementId);
        }

        // ---- persistence round-trip ----

        [Fact]
        public void Fields_RoundTrip_Travelling()
        {
            var t = Travelling(100.5);
            t.ToFields(out int phase, out int reason, out string target, out double started);
            var r = TripState.FromFields(phase, reason, target, started);
            Assert.Equal(TripPhase.Travelling, r.Phase);
            Assert.Equal(TripCancelReason.None, r.CancelReason);
            Assert.Equal("town_1", r.TargetSettlementId);
            Assert.Equal(100.5, r.StartedAtDays);
        }

        [Fact]
        public void Fields_RoundTrip_CancelledWithReason()
        {
            var t = Travelling();
            Eval(t, 101, new PartySituation(true, false, false));
            t.ToFields(out int phase, out int reason, out string target, out double started);
            var r = TripState.FromFields(phase, reason, target, started);
            Assert.Equal(TripPhase.Cancelled, r.Phase);
            Assert.Equal(TripCancelReason.Army, r.CancelReason);
        }

        [Fact]
        public void Fields_RoundTrip_LeaderLost()
        {
            var t = Travelling();
            t.Cancel(TripCancelReason.LeaderLost);
            t.ToFields(out int phase, out int reason, out string target, out double started);
            Assert.Equal(TripCancelReason.LeaderLost, TripState.FromFields(phase, reason, target, started).CancelReason);
        }

        [Fact]
        public void Purpose_DefaultsToShopping()
        {
            var t = new TripState();
            t.Start("town_1", 1);
            Assert.Equal(TripPurpose.Shopping, t.Purpose);
        }

        [Fact]
        public void Purpose_SetByStart_AndKeptWhileTravelling()
        {
            var t = new TripState();
            t.Start("town_1", 1, TripPurpose.Recruitment);
            t.Start("town_2", 2, TripPurpose.Shopping); // ignored while travelling
            Assert.Equal(TripPurpose.Recruitment, t.Purpose);
            Assert.Equal("town_1", t.TargetSettlementId);
        }

        [Fact]
        public void Purpose_RoundTripsThroughFields_AndOldSavesAreShopping()
        {
            var t = new TripState();
            t.Start("town_1", 1, TripPurpose.Recruitment);
            t.ToFields(out int phase, out int reason, out string target, out double started);
            Assert.Equal(TripPurpose.Recruitment, TripState.FromFields(phase, reason, target, started, (int)TripPurpose.Recruitment).Purpose);
            Assert.Equal(TripPurpose.Shopping, TripState.FromFields(phase, reason, target, started).Purpose);
            Assert.Equal(TripPurpose.Shopping, TripState.FromFields(phase, reason, target, started, 99).Purpose);
        }

        [Fact]
        public void Purpose_NewStartReplacesOldOne()
        {
            var t = new TripState();
            t.Start("town_1", 1, TripPurpose.Recruitment);
            t.Cancel(TripCancelReason.Manual);
            t.Start("town_2", 5);
            Assert.Equal(TripPurpose.Shopping, t.Purpose);
        }

        [Fact]
        public void FromFields_UnknownEnums_FallBackToIdleNone()
        {
            var r = TripState.FromFields(99, -5, null, 0);
            Assert.Equal(TripPhase.Idle, r.Phase);
            Assert.Equal(TripCancelReason.None, r.CancelReason);
            Assert.Null(r.TargetSettlementId);
        }
    }
}
