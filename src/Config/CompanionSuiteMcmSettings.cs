using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Development;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using CompanionSuite.Trips;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace CompanionSuite.Config
{
    /// <summary>
    /// Global settings surface. MCM owns the values; <see cref="Apply"/> bridges them into the plain
    /// settings objects the logic reads, so no game logic depends on MCM being installed.
    /// </summary>
    public sealed class CompanionSuiteMcmSettings : AttributeGlobalSettings<CompanionSuiteMcmSettings>
    {
        private const string DevelopmentGroup = "1. Development";
        private const string PerksGroup = "2. Perk excellence";
        private const string SettlementsGroup = "3. Settlements";
        private const string LordsGroup = "4. Lords";
        private const string DiagnosticsGroup = "5. Diagnostics";
        private const string AllowanceGroup = "6. Allowance";
        private const string ShoppingGroup = "7. Shopping";
        private const string MusterTripsGroup = "8. Muster & trips";
        private const string PlayerGroup = "9. Your character";

        public override string Id => "CompanionManagementSuite_v1";

        public override string DisplayName => "Companion Management Suite";

        public override string FolderName => "CompanionManagementSuite";

        public override string FormatType => "json2";

        // --- 1. Development --------------------------------------------------

        [SettingPropertyBool("Allow irreversible automation", Order = 0, RequireRestart = false,
            HintText = "Master switch. While off, heroes set to Auto are still only previewed - spent points "
                       + "and granted perks cannot be undone in a save, so this stays off until you decide otherwise.")]
        [SettingPropertyGroup(DevelopmentGroup, GroupOrder = 0)]
        public bool AllowIrreversibleAutomation { get; set; }

        [SettingPropertyBool("Spend focus points", Order = 1, RequireRestart = false,
            HintText = "Invest unspent focus points along the hero's combat role priorities.")]
        [SettingPropertyGroup(DevelopmentGroup, GroupOrder = 0)]
        public bool SpendFocusPoints { get; set; } = true;

        [SettingPropertyBool("Spend attribute points", Order = 2, RequireRestart = false,
            HintText = "Invest unspent attribute points into the attribute governing the hero's primary skill.")]
        [SettingPropertyGroup(DevelopmentGroup, GroupOrder = 0)]
        public bool SpendAttributePoints { get; set; } = true;

        [SettingPropertyInteger("Focus cap per skill", 1, 5, "0", Order = 3, RequireRestart = false,
            HintText = "How far a single skill is topped up before investment moves to the next priority.")]
        [SettingPropertyGroup(DevelopmentGroup, GroupOrder = 0)]
        public int FocusCapPerSkill { get; set; } = 5;

        // --- 2. Perk excellence ----------------------------------------------

        [SettingPropertyBool("Enable perk excellence", Order = 0, RequireRestart = false,
            HintText = "Grants the perk a hero gave up at a milestone once their skill has clearly outgrown it, "
                       + "instead of forcing the choice to stand forever.")]
        [SettingPropertyGroup(PerksGroup, GroupOrder = 1)]
        public bool PerkExcellenceEnabled { get; set; } = true;

        [SettingPropertyInteger("Skill offset", 0, 200, "0", Order = 1, RequireRestart = false,
            HintText = "How far past the milestone the skill must be. With 50, the perk pair at skill 50 "
                       + "completes at 100. Lower is more generous; 0 grants both at the milestone itself.")]
        [SettingPropertyGroup(PerksGroup, GroupOrder = 1)]
        public int PerkExcellenceSkillOffset { get; set; } = PerkExcellenceRule.DefaultSkillOffset;

        [SettingPropertyBool("Exclude Doctor's Oath", Order = 2, RequireRestart = false,
            HintText = "Doctor's Oath turns enemy casualties into prisoners, so granting it retroactively changes "
                       + "how battles resolve rather than just strengthening a hero. Turn this off to let the rule "
                       + "grant it like any other perk.")]
        [SettingPropertyGroup(PerksGroup, GroupOrder = 1)]
        public bool ExcludeDoctorsOath { get; set; } = true;

        // --- 3. Settlements --------------------------------------------------

        [SettingPropertyBool("Keep settlements building", Order = 0, RequireRestart = false,
            HintText = "When one of your settlements has nothing queued, start the next sensible project and "
                       + "tell you what and why. It never touches a queue you filled yourself - only an empty one.")]
        [SettingPropertyGroup(SettlementsGroup, GroupOrder = 2)]
        public bool AutoBuild { get; set; } = true;

        // --- 4. Lords --------------------------------------------------------

        [SettingPropertyBool("Role-aware lord equipment", Order = 0, RequireRestart = false,
            HintText = "Vanilla picks a lord's gear at random from the culture templates, so their kit often "
                       + "has nothing to do with their skills. This picks the best-fitting set instead. Applies "
                       + "when the game generates equipment (coming of age, becoming a lord or ruler).")]
        [SettingPropertyGroup(LordsGroup, GroupOrder = 3)]
        public bool RoleAwareLordEquipment { get; set; } = true;

        [SettingPropertyBool("Role badges in the clan screen", Order = 1, RequireRestart = false,
            HintText = "Prefixes each clan hero's name in the vanilla clan screen with their combat role, "
                       + "e.g. [Bow] Lyn. Requires UIExtenderEx; only the row's display text is changed.")]
        [SettingPropertyGroup(LordsGroup, GroupOrder = 3)]
        public bool RoleBadgesInClanScreen { get; set; } = true;

        // --- 4. Diagnostics --------------------------------------------------

        // The property keeps its old name (saved MCM files stay valid); the label is the new meaning.
        [SettingPropertyBool("{=CMS_Diag_McmProofLog}Proof logging", Order = 0, RequireRestart = false,
            HintText = "{=CMS_Diag_McmProofLogHint}Writes what proves a feature works to the session log: decisions, "
                       + "results (before -> after), clicks, skip reasons. One line per real event. Off keeps only "
                       + "the header, warnings, errors and the daily summaries.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 4)]
        public bool VerboseLog { get; set; } = true;

        [SettingPropertyBool("{=CMS_Diag_McmDebugTrace}Debug trace", Order = 1, RequireRestart = false,
            HintText = "{=CMS_Diag_McmDebugTraceHint}Adds the full candidate tables, rejected alternatives and every "
                       + "unchanged pass to the session log. Long output; turn on only to trace a decision.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 4)]
        public bool DebugTrace { get; set; }

        // --- 6. Allowance ----------------------------------------------------

        [SettingPropertyBool("Enable allowance", Order = 0, RequireRestart = false,
            HintText = "Master switch for the weekly allowance of your party leaders and of the companions in your party. "
                       + "While off, no new allowance is set aside and nobody shops; balances already saved stay as they are. "
                       + "The allowance panel in the Clan screen is hidden while this is off.")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public bool AllowanceEnabled { get; set; } = true;

        [SettingPropertyInteger("Default allowance (% of income)", 0, AllowanceAccount.MaxPercent, "0", Order = 1, RequireRestart = false,
            HintText = "Share of the clan's weekly net income for a party leader whose allowance has not been set yet. Leave at 0 so "
                       + "no leader gets to spend your gold until you decide it per leader.")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public int AllowanceDefaultPercent { get; set; } = 0;

        [SettingPropertyInteger("Allowance cap", 0, 200000, "0", Order = 2, RequireRestart = false,
            HintText = "Highest balance a leader can save up. Set to 0 for no cap.")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public int AllowanceCap { get; set; } = 30000;

        [SettingPropertyInteger("Player minimum reserve", 0, 1000000, "0", Order = 3, RequireRestart = false,
            HintText = "Gold you always keep. No leader, governor or companion spends your purse below this amount, whatever "
                       + "their balance says. The reserve is the larger of this and the wages you keep (see below).")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public int PlayerMinimumReserve { get; set; } = 5000;

        [SettingPropertyInteger("{=CMS_Allowance_McmWageDays}Keep wages (days)", 0, 30, "0", Order = 4, RequireRestart = false,
            HintText = "{=CMS_Allowance_McmWageDaysHint}Your reserve is the larger of the minimum reserve and this many days of your "
                       + "party's wages. 0 keeps only the minimum reserve.")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public int AllowanceWageDays { get; set; } = 3;

        [SettingPropertyBool("Show allowance messages", Order = 5, RequireRestart = false,
            HintText = "Show a message on payday and when a leader or your companions spend from the allowance.")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public bool ShowAllowanceMessages { get; set; } = true;

        [SettingPropertyInteger("{=CMS_Allowance_McmAutonomousDefault}Autonomous default allowance", 1, AllowanceAccount.MaxPercent, "0", Order = 6, RequireRestart = false,
            HintText = "{=CMS_Allowance_McmAutonomousDefaultPctHint}Share of the clan's weekly net income (in %) the Autonomous toggle sets, and the share a new party leader starts with, "
                       + "for a hero who has no allowance yet. A hero who already has one keeps it.")]
        [SettingPropertyGroup(AllowanceGroup, GroupOrder = 5)]
        public int AllowanceAutonomousDefaultPercent { get; set; } = 5;

        // --- 7. Shopping -----------------------------------------------------

        [SettingPropertyFloatingInteger("{=CMS_Shopping_McmMaxShare}Max share per item", 0.05f, 1f, "0%", Order = 0, RequireRestart = false,
            HintText = "{=CMS_Shopping_McmMaxShareHint}Highest share of a leader's available budget a single purchase may "
                       + "cost, so one expensive piece does not eat the whole allowance.")]
        [SettingPropertyGroup(ShoppingGroup, GroupOrder = 6)]
        public float ShoppingMaxSharePerItem { get; set; } = 0.40f;

        [SettingPropertyFloatingInteger("{=CMS_Shopping_McmMargin}Improvement margin", 0f, 1f, "0%", Order = 1, RequireRestart = false,
            HintText = "{=CMS_Shopping_McmMarginHint}How much better a new item must be than the one worn before a leader "
                       + "buys it. Stops gold being spent on barely better gear.")]
        [SettingPropertyGroup(ShoppingGroup, GroupOrder = 6)]
        public float ShoppingImprovementMargin { get; set; } = 0.10f;

        [SettingPropertyBool("{=CMS_Shopping_McmBuyHorse}Buy a horse if none", Order = 2, RequireRestart = false,
            HintText = "{=CMS_Shopping_McmBuyHorseHint}Mounted leaders without a horse buy one once their Riding is high "
                       + "enough.")]
        [SettingPropertyGroup(ShoppingGroup, GroupOrder = 6)]
        public bool ShoppingBuyHorseIfNone { get; set; } = true;

        [SettingPropertyInteger("{=CMS_Shopping_McmMinRiding}Minimum Riding for a first horse", 0, 300, "0", Order = 3, RequireRestart = false,
            HintText = "{=CMS_Shopping_McmMinRidingHint}Riding skill a leader needs before buying a first horse.")]
        [SettingPropertyGroup(ShoppingGroup, GroupOrder = 6)]
        public int ShoppingMinRidingForFirstHorse { get; set; } = 30;

        [SettingPropertyBool("{=CMS_Shopping_McmLootFirst}Use own party loot first", Order = 4, RequireRestart = false,
            HintText = "{=CMS_Shopping_McmLootFirstHint}Leaders equip fitting items from their own party's loot before "
                       + "buying at the market. Your own inventory is never touched.")]
        [SettingPropertyGroup(ShoppingGroup, GroupOrder = 6)]
        public bool ShoppingUseOwnLootFirst { get; set; } = true;

        // --- 8. Muster & trips -----

        [SettingPropertyBool("{=CMS_Trip_McmAuto}Automatic shopping trips", Order = 0, RequireRestart = false,
            HintText = "{=CMS_Trip_McmAutoHint}Party leaders with an allowance travel to a friendly town by themselves "
                       + "when they have not bought anything for a while. Never while in an army, battle or siege.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public bool TripsAutomatic { get; set; } = true;

        [SettingPropertyInteger("{=CMS_Trip_McmDays}Days without purchase before a trip", 1, 60, "0", Order = 1, RequireRestart = false,
            HintText = "{=CMS_Trip_McmDaysHint}How many days a leader may go without buying anything before an automatic trip starts.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public int TripsDaysWithoutPurchase { get; set; } = 14;

        [SettingPropertyInteger("{=CMS_Trip_McmMinBudget}Minimum budget for a trip", 0, 50000, "0", Order = 2, RequireRestart = false,
            HintText = "{=CMS_Trip_McmMinBudgetHint}An automatic trip only starts when the leader can spend at least this much gold.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public int TripsMinimumBudget { get; set; } = 3000;

        [SettingPropertyInteger("{=CMS_Trip_McmMaxDays}Maximum trip duration (days)", 1, 30, "0", Order = 3, RequireRestart = false,
            HintText = "{=CMS_Trip_McmMaxDaysHint}A trip that has not reached its town after this many days is cancelled.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public int TripsMaxDays { get; set; } = 10;

        [SettingPropertyBool("{=CMS_Trip_McmRecruit}Recruitment trips", Order = 4, RequireRestart = false,
            HintText = "{=CMS_Trip_McmRecruitHint}A party with a muster plan that still lacks troops goes to a town of the plan's culture "
                       + "by itself when it has recruited nobody for a while. Never while in an army, battle or siege.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public bool TripsRecruitment { get; set; } = true;

        [SettingPropertyInteger("{=CMS_Trip_McmRecruitDays}Days without recruits before a recruitment trip", 1, 60, "0", Order = 5, RequireRestart = false,
            HintText = "{=CMS_Trip_McmRecruitDaysHint}How many days a party with an open muster plan may recruit nobody before a recruitment trip starts.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public int TripsDaysWithoutRecruit { get; set; } = 7;

        [SettingPropertyBool("{=CMS_Muster_McmRelease}Release unwanted troops", Order = 6, RequireRestart = false,
            HintText = "{=CMS_Muster_McmReleaseHint}Once a week a party with a muster plan that is at its size limit lets go of troops that lead to no "
                       + "planned troop, lowest tier first. Releasing cannot be undone, so this is off by default.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public bool MusterRelease { get; set; }

        [SettingPropertyInteger("{=CMS_Muster_McmReleaseMax}Max released per week", 0, 50, "0", Order = 7, RequireRestart = false,
            HintText = "{=CMS_Muster_McmReleaseMaxHint}Most troops one party releases per week.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public int MusterReleaseMaxPerWeek { get; set; } = 5;

        [SettingPropertyBool("{=CMS_Role_McmDropHorse}Foot roles put down the horse", Order = 8, RequireRestart = false,
            HintText = "{=CMS_Role_McmDropHorseHint}When you pick a foot role (Infantry, Archer, Crossbow, Skirmisher) for a companion, "
                       + "the horse and its harness go into the party inventory; a mounted role takes the best usable horse back. "
                       + "A hero leading their own party keeps the horse worn, because towns sell horses stored there. "
                       + "Your own character's horse moves only when 'Auto-equip armor for the player' is on. Picking a foot role again also takes off a horse you put on by hand. "
                       + "Only your own role clicks do this - never the automatic suggestion. Nothing is sold or lost.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public bool RoleDropsHorse { get; set; } = true;

        [SettingPropertyBool("{=CMS_Banner_McmName}Equip companions with banners", Order = 9, RequireRestart = false,
            HintText = "{=CMS_Banner_McmHint}Auto-equip puts the best banner from the party inventory for a companion's role into his banner slot, "
                       + "and swaps in a strictly better one later; the old banner goes back into the inventory. Only companions on Auto are touched, never your own character. "
                       + "A banner buffs the whole formation its holder leads in battle. It leaves with the companion. Lock a banner in the inventory to keep it out of reach. On by default.")]
        [SettingPropertyGroup(MusterTripsGroup, GroupOrder = 7)]
        public bool BannerAutoEquip { get; set; } = true;

        // --- 9. Your character ------------------------------------------------

        [SettingPropertyBool("{=CMS_Player_McmArmor}Auto-equip armor for the player", Order = 0, RequireRestart = false,
            HintText = "{=CMS_Player_McmArmorHint}Puts better armor from the party inventory on your own character "
                       + "(head, body, hands, legs, cape - never weapons or the horse, never a downgrade, never gold). "
                       + "Turning it on may once replace worn armor with strictly better armor from the party inventory; "
                       + "pieces you change afterwards stay locked. Off by default.")]
        [SettingPropertyGroup(PlayerGroup, GroupOrder = 8)]
        public bool PlayerArmorAutoEquip { get; set; }

        /// <summary>
        /// Push the current values into the plain settings objects. Called on load and whenever a
        /// setting changes, so the logic never reads MCM types directly.
        /// </summary>
        public void Apply()
        {
            DevelopmentSettings settings = DevelopmentSettings.Current;
            settings.PerkExcellenceEnabled = PerkExcellenceEnabled;
            settings.PerkExcellenceSkillOffset = PerkExcellenceSkillOffset;
            settings.SpendFocusPoints = SpendFocusPoints;
            settings.SpendAttributePoints = SpendAttributePoints;
            settings.FocusCapPerSkill = FocusCapPerSkill;

            if (ExcludeDoctorsOath)
            {
                settings.ExcludedPerkIds.Add(DevelopmentSettings.DoctorsOathPerkId);
            }
            else
            {
                settings.ExcludedPerkIds.Remove(DevelopmentSettings.DoctorsOathPerkId);
            }

            AllowanceSettings allowance = AllowanceSettings.Current;
            allowance.Enabled = AllowanceEnabled;
            // Percentages of the clan's weekly net income; clamped like the Clan panel slider (0..25 in steps of 1).
            allowance.DefaultPercent = System.Math.Max(0, System.Math.Min(AllowanceAccount.MaxPercent, AllowanceDefaultPercent));
            allowance.AutonomousDefaultPercent = System.Math.Max(0, System.Math.Min(AllowanceAccount.MaxPercent, AllowanceAutonomousDefaultPercent));
            allowance.AllowanceCap = AllowanceCap;
            allowance.PlayerMinimumReserve = PlayerMinimumReserve;
            allowance.WageDays = AllowanceWageDays;
            allowance.ShowMessages = ShowAllowanceMessages;

            Shopping.ShoppingSettings shopping = LeaderShoppingService.Settings;
            // Rounded so the float slider value (0.4f = 0.4000000059) reaches the planner as the intended percentage.
            shopping.MaxShareOfBudgetPerItem = System.Math.Round(ShoppingMaxSharePerItem, 2);
            shopping.ImprovementMargin = System.Math.Round(ShoppingImprovementMargin, 2);
            shopping.BuyHorseIfNone = ShoppingBuyHorseIfNone;
            shopping.MinRidingForFirstHorse = ShoppingMinRidingForFirstHorse;
            shopping.UseOwnLootFirst = ShoppingUseOwnLootFirst;

            TripSettings trips = TripSettings.Current;
            trips.AutomaticShoppingTrips = TripsAutomatic;
            trips.DaysWithoutPurchaseBeforeTrip = TripsDaysWithoutPurchase;
            trips.MinimumTripBudget = TripsMinimumBudget;
            trips.MaxTripDays = TripsMaxDays;
            trips.AutomaticRecruitmentTrips = TripsRecruitment;
            trips.DaysWithoutRecruitBeforeTrip = TripsDaysWithoutRecruit;

            MusterSettings muster = MusterSettings.Current;
            muster.ReleaseUnwantedTroops = MusterRelease;
            muster.MaxReleasedPerWeek = MusterReleaseMaxPerWeek;

            PlayerArmorSettings.Enabled = PlayerArmorAutoEquip;
            RoleMountSettings.Enabled = RoleDropsHorse;
            BannerSettings.Enabled = BannerAutoEquip;
            DevelopmentService.AllowIrreversibleAutomation = AllowIrreversibleAutomation;
            AutoBuildBehavior.Enabled = AutoBuild;
            RoleAwareEquipmentSelectionModel.Enabled = RoleAwareLordEquipment;
            UI.ClanLordRoleBadgeMixin.Enabled = RoleBadgesInClanScreen;
            SuiteLog.ProofLogging = VerboseLog;
            SuiteLog.DebugTrace = DebugTrace;
        }
    }
}

