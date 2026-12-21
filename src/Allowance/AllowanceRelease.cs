namespace CompanionSuite.Allowance
{
    /// <summary>Why a reservation was released (design B of T-0682).</summary>
    public enum ReleaseTrigger
    {
        None = 0,
        Manual,
        Disbanded,
        RejoinedMainParty,
        BecameGovernor,
        Captured,
        Killed,
    }

    /// <summary>
    /// When a leader's reservation is released automatically: as soon as their party ends. The reservation never held
    /// real gold (rule D1), so a release only zeroes the balance (<see cref="AllowanceAccount.HandBack"/>). Engine-free.
    /// </summary>
    public static class AllowanceRelease
    {
        /// <summary>
        /// The trigger for a hero who led an own party at the last check. <see cref="ReleaseTrigger.None"/> while they still
        /// lead one, or when they did not lead one before. Order: killed, captured, governor, back in the main party, and
        /// otherwise the party was disbanded (or ended some other way).
        /// </summary>
        public static ReleaseTrigger TriggerFor(bool wasLeader, bool isLeader, bool dead, bool prisoner, bool governor, bool inMainParty)
        {
            if (!wasLeader || (isLeader && !dead && !prisoner))
            {
                return ReleaseTrigger.None;
            }

            if (dead)
            {
                return ReleaseTrigger.Killed;
            }

            if (prisoner)
            {
                return ReleaseTrigger.Captured;
            }

            if (governor)
            {
                return ReleaseTrigger.BecameGovernor;
            }

            return inMainParty ? ReleaseTrigger.RejoinedMainParty : ReleaseTrigger.Disbanded;
        }

        /// <summary>
        /// Releases the account's reservation for <paramref name="trigger"/>; returns the amount released, 0 when there was
        /// nothing to release (which also makes a second release for the same event a no-op).
        /// </summary>
        public static int Release(AllowanceAccount account, ReleaseTrigger trigger)
        {
            if (account == null || trigger == ReleaseTrigger.None)
            {
                return 0;
            }

            return account.HandBack();
        }

        /// <summary>English proof-log name of a trigger.</summary>
        public static string Describe(ReleaseTrigger trigger)
        {
            switch (trigger)
            {
                case ReleaseTrigger.Manual: return "released by the player";
                case ReleaseTrigger.Disbanded: return "party disbanded";
                case ReleaseTrigger.RejoinedMainParty: return "leader rejoined the main party";
                case ReleaseTrigger.BecameGovernor: return "leader became governor";
                case ReleaseTrigger.Captured: return "leader captured";
                case ReleaseTrigger.Killed: return "leader killed";
                default: return "none";
            }
        }
    }
}
