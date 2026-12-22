using CompanionSuite.Allowance;
using CompanionSuite.Diagnostics;
using CompanionSuite.Shopping;
using TaleWorlds.CampaignSystem;

namespace CompanionSuite.Integration
{
    /// <summary>Gives the UI layer access to the allowance accounts of eligible heroes (party leaders, governors, main-party companions).</summary>
    public sealed class AllowanceService
    {
        private readonly AllowanceBehavior _behavior;

        public AllowanceService(AllowanceBehavior behavior)
        {
            _behavior = behavior;
        }

        /// <summary>
        /// Who may hold an allowance account: an own party leader, a governor in place in a town of the
        /// player's clan (so the governor can shop at that town's market, see <see cref="AwayEquipService"/>), a
        /// companion who travels with the main party (D19, they shop at the town they enter), or a hero idle in a town of the player clan.
        /// </summary>
        public bool IsEligible(Hero hero)
        {
            return HeroEligibility.IsOwnPartyLeader(hero)
                || HeroEligibility.IsMainPartyCompanion(hero)
                || HeroEligibility.IsIdleInPlayerTown(hero)
                || (hero != Hero.MainHero && HeroEligibility.IsGovernorInPlace(hero) && HeroEligibility.IsManageable(hero));
        }

        /// <summary>The stored account of an eligible leader; false if none exists yet or the hero is not eligible.</summary>
        public bool TryGetAccount(Hero hero, out AllowanceAccount account)
        {
            account = null;
            return IsEligible(hero) && _behavior.TryGetAccount(hero, out account);
        }

        /// <summary>The leader's account, created with the default settings if missing; null if not eligible.</summary>
        public AllowanceAccount GetOrCreate(Hero hero)
        {
            return IsEligible(hero) ? _behavior.GetOrCreateAccount(hero) : null;
        }

        /// <summary>
        /// D19 default, once per hero: opens the account of a companion in the main party whose Equip level is Auto and who
        /// has none yet - income percentage = MCM "Autonomous default allowance", balance 0, not unlimited, shops on own. The
        /// account itself is the "already considered" marker (no new save field): switching self-shopping off keeps the
        /// account, so the default does not come back. Returns true when an account was opened.
        /// </summary>
        public bool OpenMainPartyDefault(Hero hero, bool equipIsAuto)
        {
            AllowanceAccount existing;
            if (!MainPartyShoppingRules.ShouldOpenDefaultAccount(
                AllowanceSettings.Current.Enabled,
                equipIsAuto,
                _behavior.TryGetAccount(hero, out existing),
                HeroEligibility.IsMainPartyCompanion(hero)))
            {
                return false;
            }

            OpenDefaultAccount(hero, "main party companion, equip Auto, no account");
            return true;
        }

        /// <summary>
        /// Opens the account of an eligible hero with the "Autonomous default allowance" (income percentage from MCM for a party leader, 0 for everybody else, balance 0, not
        /// unlimited, shops on own). Used by the automation round and by the shopping toggle in view C. Returns the new account, or
        /// null if the hero is not eligible or already has one (never replaces an existing account).
        /// </summary>
        public AllowanceAccount OpenDefaultAccount(Hero hero, string reason)
        {
            AllowanceAccount existing;
            if (!IsEligible(hero) || _behavior.TryGetAccount(hero, out existing))
            {
                return null;
            }

            // Only party leaders get the MCM percent; everybody else is paid from the equipment pool (percent 0).
            int weekly = EquipPoolRound.DefaultPercentFor(HeroEligibility.IsOwnPartyLeader(hero), AllowanceSettings.Current.AutonomousDefaultPercent);
            var account = new AllowanceAccount(weekly, false, 0, true);
            _behavior.SetAccount(hero, account);
            SuiteLog.Decision("allowance", hero.Name.ToString(), reason,
                "open default account", "no account", weekly + " % of income, balance 0, shops on own");
            SuiteLog.Count("allowance", ProofOutcome.Changed);
            return account;
        }

        /// <summary>Removes the hero's stored account; false if none existed.</summary>
        public bool RemoveAccount(Hero hero)
        {
            return _behavior.RemoveAccount(hero);
        }

        /// <summary>Records today as the leader's last purchase day (the trip trigger counts from it).</summary>
        public void NotePurchase(Hero hero)
        {
            _behavior.SetLastPurchaseDay(hero, CampaignTime.Now.ToDays);
        }

        /// <summary>The equipment pool setting in percent (0 = off; non-leaders may not spend then). Writing clamps to 0..<see cref="EquipPool.MaxPercent"/>.</summary>
        public int EquipPoolPercent
        {
            get { return _behavior.EquipPoolPercent; }
            set { _behavior.EquipPoolPercent = value; }
        }

        /// <summary>Pool, share and head count right now (see <see cref="AllowanceBehavior.PreviewEquipPool"/>).</summary>
        public EquipPoolPreview PreviewEquipPool(Hero hero, out bool heroIsRecipient)
        {
            return _behavior.PreviewEquipPool(hero, out heroIsRecipient);
        }

        /// <summary>The clan's weekly net income the percentages apply to (rolling average; 0 or less = no surplus).</summary>
        public int WeeklyIncomeBasis => _behavior.WeeklyIncomeBasis;

        /// <summary>Gold one payday adds for <paramref name="percent"/> at the current basis (0 without a surplus).</summary>
        public int WeeklyAmountFor(int percent)
        {
            return AllowanceIncome.AmountFor(percent, _behavior.WeeklyIncomeBasis);
        }

        /// <summary>Sum of all allowance percentages in the clan.</summary>
        public int ClanTotalPercent()
        {
            return _behavior.ClanTotalPercent();
        }

        /// <summary>The player releases the hero's reservation (balance to 0, no gold moves); returns the amount released.</summary>
        public int ReleaseReservation(Hero hero)
        {
            return _behavior.ReleaseReservation(hero, ReleaseTrigger.Manual);
        }

        /// <summary>Writes a changed account back to the save store.</summary>
        public void Save(Hero hero, AllowanceAccount account)
        {
            _behavior.SetAccount(hero, account);
        }
    }
}
