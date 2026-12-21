using CompanionSuite.Integration;
using CompanionSuite.PartyRoles;

namespace CompanionSuite.UI
{
    /// <summary>
    /// Holds the service instances the roster screens call into. Wired up once during module init.
    /// </summary>
    public static class SuiteServices
    {
        /// <summary>Set during module init; equips heroes on demand from the roster UI.</summary>
        public static AutoEquipService EquipService { get; set; }

        /// <summary>Set during module init; assigns party support roles from the roster UI.</summary>
        public static PartyRoleService RoleService { get; set; }

        /// <summary>Set during module init; spends development points from the roster UI.</summary>
        public static DevelopmentService DevelopmentService { get; set; }

        /// <summary>Set during module init; assigns governors from the roster UI.</summary>
        public static GovernorService GovernorService { get; set; }

        /// <summary>Set during module init; suggests clan party leaders from the roster UI.</summary>
        public static ClanPartyService ClanPartyService { get; set; }

        /// <summary>Set during module init; reads and edits leader allowance accounts from the UI.</summary>
        public static AllowanceService AllowanceService { get; set; }

        /// <summary>Set during module init; runs market shopping of party leaders (also called by the in-game test rig).</summary>
        public static LeaderShoppingService ShoppingService { get; set; }

        /// <summary>Set during module init; the town visit of the companions in the main party (D19; also called by the in-game test rig).</summary>
        public static MainPartyShoppingService MainPartyShoppingService { get; set; }

        /// <summary>Set during module init; sends leaders to market, cancels and reads their shopping trips (dialog, Clan panel button, test rig).</summary>
        public static TripService TripService { get; set; }

        /// <summary>Set during module init; reads and edits leader muster plans and presets for the Muster window.</summary>
        public static MusterService MusterService { get; set; }

        /// <summary>Set during module init; the muster recruiter (settlement entry hook, also called by the in-game test rig).</summary>
        public static MusterRecruiter MusterRecruiter { get; set; }

        /// <summary>Set during module init; the optional weekly release of unwanted troops (also called by the in-game test rig).</summary>
        public static MusterReleaser MusterReleaser { get; set; }

        /// <summary>Set during module init; the shared archetype, development-level and Autonomous setup of a hero (Muster window, Clan panel).</summary>
        public static LeaderSetupService LeaderSetupService { get; set; }

        /// <summary>Set during module init; the daily equip pass for Auto heroes outside the main party (members, leaders, governors).</summary>
        public static AwayEquipService AwayEquipService { get; set; }
    }
}
