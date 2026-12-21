using System;

namespace CompanionSuite.Trips
{
    /// <summary>Lifecycle phase of a trip.</summary>
    public enum TripPhase
    {
        Idle,
        Travelling,
        Arrived,
        Done,
        Cancelled,
    }

    /// <summary>
    /// State machine of one trip: Idle -> Travelling -> Arrived -> Done, or Cancelled with a reason.
    /// Times are campaign days (fractional). The hourly watchdog calls <see cref="Evaluate"/>.
    /// </summary>
    public sealed class TripState
    {
        public TripPhase Phase { get; private set; } = TripPhase.Idle;

        public TripCancelReason CancelReason { get; private set; } = TripCancelReason.None;

        public string TargetSettlementId { get; private set; }

        public double StartedAtDays { get; private set; }

        /// <summary>Why the current (or last) trip was started; Shopping unless started otherwise.</summary>
        public TripPurpose Purpose { get; private set; } = TripPurpose.Shopping;

        /// <summary>Idle/Done/Cancelled -> Travelling toward the target; no effect while Travelling or Arrived.</summary>
        public void Start(string targetSettlementId, double nowDays, TripPurpose purpose = TripPurpose.Shopping)
        {
            if (Phase == TripPhase.Travelling || Phase == TripPhase.Arrived)
            {
                return;
            }

            Phase = TripPhase.Travelling;
            CancelReason = TripCancelReason.None;
            TargetSettlementId = targetSettlementId;
            StartedAtDays = nowDays;
            Purpose = purpose;
        }

        /// <summary>
        /// Watchdog step while Travelling; returns the resulting phase. Cancel precedence: Army, Battle,
        /// Siege, TargetLost, War, TownBesieged, Timeout (elapsed strictly greater than
        /// <see cref="TripSettings.MaxTripDays"/>, never while the party is at the target). If nothing cancels and the party is at the target:
        /// Arrived. In any phase other than Travelling nothing changes.
        /// </summary>
        public TripPhase Evaluate(double nowDays, PartySituation situation, TargetStatus target, TripSettings settings)
        {
            if (Phase != TripPhase.Travelling)
            {
                return Phase;
            }

            TripCancelReason reason = FindCancelReason(nowDays, situation, target, settings);
            if (reason != TripCancelReason.None)
            {
                Phase = TripPhase.Cancelled;
                CancelReason = reason;
            }
            else if (target != null && target.PartyIsAtTarget)
            {
                Phase = TripPhase.Arrived;
            }

            return Phase;
        }

        private TripCancelReason FindCancelReason(double nowDays, PartySituation situation, TargetStatus target,
            TripSettings settings)
        {
            if (situation != null)
            {
                if (situation.InArmy) return TripCancelReason.Army;
                if (situation.InMapEvent) return TripCancelReason.Battle;
                if (situation.InSiege) return TripCancelReason.Siege;
            }

            if (target == null || !target.Exists) return TripCancelReason.TargetLost;
            if (target.AtWarWithOwner) return TripCancelReason.War;
            if (target.IsBesieged) return TripCancelReason.TownBesieged;
            // A party that made it to the town in time or late is an arrival, not a timeout.
            if (settings != null && !target.PartyIsAtTarget && nowDays - StartedAtDays > settings.MaxTripDays)
            {
                return TripCancelReason.Timeout;
            }

            return TripCancelReason.None;
        }

        /// <summary>Travelling -> Arrived (the party is in the target town, shopping is next); otherwise no effect.</summary>
        public void Arrive()
        {
            if (Phase == TripPhase.Travelling)
            {
                Phase = TripPhase.Arrived;
            }
        }

        /// <summary>Arrived -> Done (shopping finished); otherwise no effect.</summary>
        public void Complete()
        {
            if (Phase == TripPhase.Arrived)
            {
                Phase = TripPhase.Done;
            }
        }

        /// <summary>
        /// Travelling/Arrived -> Cancelled with the given reason (None is recorded as Manual); otherwise no effect.
        /// </summary>
        public void Cancel(TripCancelReason reason)
        {
            if (Phase == TripPhase.Travelling || Phase == TripPhase.Arrived)
            {
                Phase = TripPhase.Cancelled;
                CancelReason = reason == TripCancelReason.None ? TripCancelReason.Manual : reason;
            }
        }

        /// <summary>Exports the state as primitives for persistence.</summary>
        public void ToFields(out int phase, out int cancelReason, out string targetId, out double startedAtDays)
        {
            phase = (int)Phase;
            cancelReason = (int)CancelReason;
            targetId = TargetSettlementId;
            startedAtDays = StartedAtDays;
        }

        /// <summary>Rebuilds a state from persisted primitives; never throws, unknown enum values fall back to Idle/None.</summary>
        public static TripState FromFields(int phase, int cancelReason, string targetId, double startedAtDays)
        {
            return FromFields(phase, cancelReason, targetId, startedAtDays, (int)TripPurpose.Shopping);
        }

        /// <summary>As above with the persisted purpose; an unknown value falls back to Shopping (older saves hold 0).</summary>
        public static TripState FromFields(int phase, int cancelReason, string targetId, double startedAtDays, int purpose)
        {
            return new TripState
            {
                Purpose = Enum.IsDefined(typeof(TripPurpose), purpose) ? (TripPurpose)purpose : TripPurpose.Shopping,
                Phase = Enum.IsDefined(typeof(TripPhase), phase) ? (TripPhase)phase : TripPhase.Idle,
                CancelReason = Enum.IsDefined(typeof(TripCancelReason), cancelReason)
                    ? (TripCancelReason)cancelReason : TripCancelReason.None,
                TargetSettlementId = targetId,
                StartedAtDays = startedAtDays,
            };
        }
    }
}
