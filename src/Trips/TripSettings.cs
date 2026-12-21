namespace CompanionSuite.Trips
{
    /// <summary>
    /// Tunables for trips (MCM group "8. Muster and trips"). Plain object so the logic stays game-free.
    /// Defaults are the shipped behaviour.
    /// </summary>
    public sealed class TripSettings
    {
        public static TripSettings Current { get; set; } = new TripSettings();

        /// <summary>Whether leaders go on shopping trips by themselves.</summary>
        public bool AutomaticShoppingTrips { get; set; } = true;

        /// <summary>Days without a purchase after which an automatic trip starts.</summary>
        public int DaysWithoutPurchaseBeforeTrip { get; set; } = 14;

        /// <summary>Smallest available budget (gold) that justifies an automatic trip.</summary>
        public int MinimumTripBudget { get; set; } = 3000;

        /// <summary>Whether plan-managed parties go to a town of their plan culture by themselves to recruit.</summary>
        public bool AutomaticRecruitmentTrips { get; set; } = true;

        /// <summary>Days without a recruit (while the plan has an open deficit) after which a recruitment trip starts.</summary>
        public int DaysWithoutRecruitBeforeTrip { get; set; } = 7;

        /// <summary>Longest a trip may last, in days, before it is cancelled.</summary>
        public int MaxTripDays { get; set; } = 10;
    }
}
