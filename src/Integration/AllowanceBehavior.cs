using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using CompanionSuite.Config;
using CompanionSuite.Persistence;
using CompanionSuite.Trips;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Keeps the per-leader allowance ledgers: persists them, runs the weekly payday and lets leaders
    /// shop when they enter a town. The ledger is virtual - no gold moves, the player's purse is only
    /// touched when a leader buys something.
    /// </summary>
    public sealed class AllowanceBehavior : CampaignBehaviorBase
    {
        private Dictionary<Hero, AllowanceData> _accounts = new Dictionary<Hero, AllowanceData>();

        // Muster plans (slice M1); own dictionary and SyncData key, independent of the allowance ledgers.
        private Dictionary<Hero, MusterPlanData> _musterPlans = new Dictionary<Hero, MusterPlanData>();

        // Not saved: the town each party already shopped in during its current visit.
        private readonly Dictionary<MobileParty, Settlement> _shoppedThisVisit = new Dictionary<MobileParty, Settlement>();

        /// <summary>Set during module init; runs market shopping when a leader's party enters a town.</summary>
        public LeaderShoppingService Shopping { get; set; }

        /// <summary>Set during module init; runs the shopping of the main-party companions when the main party enters a town (D19).</summary>
        public MainPartyShoppingService MainPartyShopping { get; set; }

        /// <summary>Set during module init; runs the trip watchdog, automatic trips and arrival handling (slice A3).</summary>
        public TripService Trips { get; set; }

        /// <summary>Set during module init; buys the volunteers a plan-managed party's muster plan wants when it enters a settlement (D8).</summary>
        public MusterRecruiter Recruiter { get; set; }

        /// <summary>Set during module init; the optional weekly release of unwanted troops (D9, off by default).</summary>
        public MusterReleaser Releaser { get; set; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, OnWeeklyTick);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnHeroKilled);
            // Before, not after SettlementEntered: vanilla PartiesSellLootCampaignBehavior sells a party's loot on
            // SettlementEntered, so a later hook would find the loot already gone. CurrentSettlement is already set here.
            CampaignEvents.BeforeSettlementEnteredEvent.AddNonSerializedListener(this, OnBeforeSettlementEntered);
            CampaignEvents.OnSettlementLeftEvent.AddNonSerializedListener(this, OnSettlementLeft);
            // Muster recruiting runs on SettlementEntered, after vanilla's recruiting (BeforeSettlementEntered) has had its turn.
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);

            // Trips (slice A3): watchdog, automatic start, fast reaction to war/siege, and the AI score that steers the party.
            CampaignEvents.AiHourlyTickEvent.AddNonSerializedListener(this, OnAiHourlyTick);
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, OnHourlyTickParty);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            CampaignEvents.WarDeclared.AddNonSerializedListener(this, OnWarDeclared);
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(this, OnSiegeEventStarted);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("CompanionManagementSuite_Allowances", ref _accounts);
            if (_accounts == null)
            {
                _accounts = new Dictionary<Hero, AllowanceData>();
            }

            dataStore.SyncData("CompanionManagementSuite_MusterPlans", ref _musterPlans);
            if (_musterPlans == null)
            {
                _musterPlans = new Dictionary<Hero, MusterPlanData>();
            }
        }

        public bool TryGetAccount(Hero hero, out AllowanceAccount account)
        {
            account = null;
            if (hero != null && _accounts.TryGetValue(hero, out AllowanceData data) && data != null)
            {
                account = data.ToDomain();
                return true;
            }

            return false;
        }

        public AllowanceAccount GetOrCreateAccount(Hero hero)
        {
            if (TryGetAccount(hero, out AllowanceAccount account))
            {
                return account;
            }

            // D3: a new account starts at the configured default (shipped 0); no gold is committed.
            account = new AllowanceAccount(AllowanceSettings.Current.DefaultWeeklyAmount, false, 0, true);
            SetAccount(hero, account);
            return account;
        }

        /// <summary>Drops a hero's account (the test rig uses it to start from "no account"); false if there was none.</summary>
        public bool RemoveAccount(Hero hero)
        {
            if (hero == null)
            {
                return false;
            }

            // The trip state lives in the account entry; hand the party back to the AI before it disappears.
            Trips?.Drop(hero, TripCancelReason.Manual);
            return _accounts.Remove(hero);
        }

        public void SetAccount(Hero hero, AllowanceAccount account)
        {
            if (hero == null || account == null)
            {
                return;
            }

            // Update in place: the entry also carries the trip fields, which a fresh object would wipe.
            AllowanceData data;
            if (_accounts.TryGetValue(hero, out data) && data != null)
            {
                data.ApplyDomain(account);
            }
            else
            {
                _accounts[hero] = AllowanceData.FromDomain(account);
            }
        }

        #region Trips (slice A3)

        /// <summary>The leader's trip state; Idle when the leader has no entry.</summary>
        public TripState GetTripState(Hero hero)
        {
            AllowanceData data;
            if (hero != null && _accounts.TryGetValue(hero, out data) && data != null)
            {
                return data.ToTripState();
            }

            return new TripState();
        }

        /// <summary>Stores the trip state in the leader's entry; false if the leader has no entry (trips need an account).</summary>
        public bool SetTripState(Hero hero, TripState state)
        {
            AllowanceData data;
            if (hero == null || state == null || !_accounts.TryGetValue(hero, out data) || data == null)
            {
                return false;
            }

            data.SetTripState(state);
            return true;
        }

        /// <summary>Campaign day of the leader's last purchase; 0 = unknown.</summary>
        public double GetLastPurchaseDay(Hero hero)
        {
            AllowanceData data;
            return hero != null && _accounts.TryGetValue(hero, out data) && data != null ? data.LastPurchaseDay : 0;
        }

        public void SetLastPurchaseDay(Hero hero, double day)
        {
            AllowanceData data;
            if (hero != null && _accounts.TryGetValue(hero, out data) && data != null)
            {
                data.SetLastPurchaseDay(day);
            }
        }

        /// <summary>Campaign day the leader's recruitment clock started; 0 = not running.</summary>
        public double GetRecruitClockDay(Hero hero)
        {
            AllowanceData data;
            return hero != null && _accounts.TryGetValue(hero, out data) && data != null ? data.RecruitClockDay : 0;
        }

        public void SetRecruitClockDay(Hero hero, double day)
        {
            AllowanceData data;
            if (hero != null && _accounts.TryGetValue(hero, out data) && data != null)
            {
                data.SetRecruitClockDay(day);
            }
        }

        /// <summary>Snapshot of the leaders whose trip is Travelling or Arrived.</summary>
        public List<Hero> HeroesWithActiveTrip()
        {
            var result = new List<Hero>();
            foreach (KeyValuePair<Hero, AllowanceData> entry in _accounts)
            {
                if (entry.Key != null && entry.Value != null
                    && (entry.Value.TripPhase == (int)TripPhase.Travelling || entry.Value.TripPhase == (int)TripPhase.Arrived))
                {
                    result.Add(entry.Key);
                }
            }

            return result;
        }

        /// <summary>Snapshot of the account heroes whose recruitment clock is running (non-zero).</summary>
        public List<Hero> HeroesWithRecruitClock()
        {
            var result = new List<Hero>();
            foreach (KeyValuePair<Hero, AllowanceData> entry in _accounts)
            {
                if (entry.Key != null && entry.Value != null && entry.Value.RecruitClockDay != 0)
                {
                    result.Add(entry.Key);
                }
            }

            return result;
        }

        /// <summary>
        /// One shopping visit for a trip arrival. Marks the visit first, so the normal settlement-entry hook does
        /// not shop a second time, and ignores an earlier mark (the party may have shopped here on an earlier visit).
        /// </summary>
        public ShoppingResult ShopOnArrival(MobileParty party, Settlement settlement)
        {
            if (Shopping == null || party == null || party.LeaderHero == null || settlement == null)
            {
                return null;
            }

            _shoppedThisVisit[party] = settlement;
            return Shopping.ShopNow(party.LeaderHero, settlement);
        }

        private void OnHourlyTickParty(MobileParty party)
        {
            try
            {
                if (Trips != null)
                {
                    // Before the leader filter: a party that lost its leader is exactly the one that fails it.
                    Trips.CancelIfLeaderLost(party);
                }

                // Cheap filter first: this fires for every party every hour.
                if (Trips == null || party == null || party == MobileParty.MainParty || party.LeaderHero == null
                    || party.LeaderHero.Clan != Clan.PlayerClan)
                {
                    return;
                }

                Trips.CheckParty(party);
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("trip hourly tick", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
            }
        }

        private void OnAiHourlyTick(MobileParty party, PartyThinkParams think)
        {
            try
            {
                if (Trips == null || party == null || party == MobileParty.MainParty || party.LeaderHero == null
                    || party.LeaderHero.Clan != Clan.PlayerClan)
                {
                    return;
                }

                Trips.OnAiTick(party, think);
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("trip ai tick", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
            }
        }

        private void OnDailyTick()
        {
            try
            {
                // First, so the summary line covers the day that just ended, not the work of this tick.
                SuiteLog.FlushSummaries();
                Trips?.RunDaily();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("trip daily tick", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
            }

            try
            {
                Recruiter?.RunDaily();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("muster recruit daily", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }
        }

        private void OnWarDeclared(IFaction faction1, IFaction faction2, DeclareWarAction.DeclareWarDetail detail)
        {
            try
            {
                Trips?.CheckAllTrips();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("trip war declared", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
            }
        }

        private void OnSiegeEventStarted(SiegeEvent siegeEvent)
        {
            try
            {
                Trips?.CheckAllTrips();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("trip siege started", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
            }
        }

        #endregion

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            try
            {
                PruneDeadHeroes();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance session launched", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        private void OnHeroKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool showNotification)
        {
            try
            {
                // D14: the ledger never held real gold, so removing the entry is the whole clean-up.
                if (victim != null)
                {
                    Trips?.Drop(victim, TripCancelReason.LeaderLost);
                }

                if (victim != null && _accounts.Remove(victim))
                {
                    SuiteLog.Decision("allowance", victim.Name.ToString(), "hero died", "remove account", "account", "removed");
                    SuiteLog.Count("allowance", ProofOutcome.Changed);
                }

                if (victim != null && _musterPlans.Remove(victim))
                {
                    SuiteLog.Decision("muster", victim.Name.ToString(), "hero died", "remove plan", "plan", "removed");
                    SuiteLog.Count("muster", ProofOutcome.Changed);
                }
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance hero killed", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        private void OnBeforeSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            try
            {
                // The main party first: its companions shop (D19). Before the leader filters, which exclude it.
                if (party != null && party == MobileParty.MainParty)
                {
                    OnMainPartyEnteredSettlement(settlement);
                    return;
                }

                // Cheap filter first: this fires for every party entering any settlement.
                if (Shopping == null || party == null || settlement == null || !settlement.IsTown
                    || party == MobileParty.MainParty || party.LeaderHero == null
                    || party.LeaderHero.Clan != Clan.PlayerClan || !AllowanceSettings.Current.Enabled)
                {
                    return;
                }

                // A trip arrival shops (and finishes the trip) regardless of an earlier visit mark.
                if (Trips != null && Trips.TryHandleArrival(party, settlement))
                {
                    return;
                }

                Settlement shopped;
                if (_shoppedThisVisit.TryGetValue(party, out shopped) && shopped == settlement)
                {
                    return;
                }

                _shoppedThisVisit[party] = settlement;
                Shopping.ShopNow(party.LeaderHero, settlement);
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance before settlement entered", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        /// <summary>
        /// The main party entered a settlement: in a town the managed companions take better gear from the inventory and
        /// shop, once per visit (<c>_shoppedThisVisit</c>, cleared when the party leaves, so an alley entry inside the town
        /// does not repeat it). Runs before AutoTrader's after-entered hook, so companions see the loot before it is sold.
        /// </summary>
        private void OnMainPartyEnteredSettlement(Settlement settlement)
        {
            if (MainPartyShopping == null || settlement == null || !settlement.IsTown)
            {
                return;
            }

            // Spends gold and reads the MCM values: make sure they are current, like the daily and inventory rounds do.
            SettingsBridge.Apply();
            if (!AllowanceSettings.Current.Enabled)
            {
                return;
            }

            Settlement shopped;
            if (_shoppedThisVisit.TryGetValue(MobileParty.MainParty, out shopped) && shopped == settlement)
            {
                return;
            }

            _shoppedThisVisit[MobileParty.MainParty] = settlement;
            MainPartyShopping.RunTownVisit(settlement);
        }

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            try
            {
                // Cheap filter first: this fires for every party entering any settlement.
                if (Recruiter == null || party == null || party == MobileParty.MainParty
                    || party.LeaderHero == null || party.LeaderHero.Clan != Clan.PlayerClan)
                {
                    return;
                }

                Recruiter.RecruitNow(party, settlement);
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("muster recruit on settlement entered", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }
        }

        private void OnSettlementLeft(MobileParty party, Settlement settlement)
        {
            try
            {
                if (party != null)
                {
                    _shoppedThisVisit.Remove(party);
                }
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance settlement left", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        private void OnWeeklyTick()
        {
            PruneShoppedThisVisit();

            // RunPayday guards its own body with try/catch.
            RunPayday();

            try
            {
                Releaser?.RunWeekly();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("muster release weekly", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }
        }

        /// <summary>Drops visit marks of parties that were destroyed or are no longer in the marked settlement.</summary>
        private void PruneShoppedThisVisit()
        {
            try
            {
                var stale = new List<MobileParty>();
                foreach (KeyValuePair<MobileParty, Settlement> entry in _shoppedThisVisit)
                {
                    if (entry.Key == null || !entry.Key.IsActive || entry.Key.CurrentSettlement != entry.Value)
                    {
                        stale.Add(entry.Key);
                    }
                }

                foreach (MobileParty party in stale)
                {
                    _shoppedThisVisit.Remove(party);
                }
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance prune shopped-this-visit", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        /// <summary>
        /// One payday: credits every eligible hero of the player clan that holds an account - own-party leaders, governors in
        /// place and companions in the main party. The weekly tick calls it; public so the in-game test rig can trigger it.
        /// Only leaders and governors get an account here (with a default amount above 0); a main-party companion never does.
        /// </summary>
        public void RunPayday()
        {
            AllowanceSettings settings = AllowanceSettings.Current;
            if (!settings.Enabled || Clan.PlayerClan == null)
            {
                return;
            }

            SuiteLog.Section("Allowance payday");
            try
            {
                var accounts = new List<AllowanceAccount>();
                var heroes = new List<Hero>();
                foreach (WarPartyComponent component in Clan.PlayerClan.WarPartyComponents)
                {
                    Hero leader = component.MobileParty != null ? component.MobileParty.LeaderHero : null;
                    if (!HeroEligibility.IsOwnPartyLeader(leader) || heroes.Contains(leader))
                    {
                        continue;
                    }

                    // Heroes without an account stay untouched unless a default weekly amount is configured.
                    AllowanceAccount account;
                    if (!TryGetAccount(leader, out account))
                    {
                        if (settings.DefaultWeeklyAmount <= 0)
                        {
                            continue;
                        }

                        account = GetOrCreateAccount(leader);
                    }

                    heroes.Add(leader);
                    accounts.Add(account);
                }

                // Governors in place hold an account like a party leader (they shop at their town's market).
                // Same rule: an existing account is credited, a missing one only appears with a default amount.
                foreach (Settlement settlement in Clan.PlayerClan.Settlements)
                {
                    Hero governor = settlement?.Town?.Governor;
                    if (governor == null || heroes.Contains(governor) || governor == Hero.MainHero
                        || !HeroEligibility.IsGovernorInPlace(governor) || !HeroEligibility.IsManageable(governor))
                    {
                        continue;
                    }

                    AllowanceAccount account;
                    if (!TryGetAccount(governor, out account))
                    {
                        if (settings.DefaultWeeklyAmount <= 0)
                        {
                            continue;
                        }

                        account = GetOrCreateAccount(governor);
                    }

                    heroes.Add(governor);
                    accounts.Add(account);
                }

                // Companions in the main party are credited when they HAVE an account; the daily round opens it, never the payday.
                foreach (Hero companion in MainPartyCompanionsWithAccount(heroes))
                {
                    AllowanceAccount account;
                    if (TryGetAccount(companion, out account))
                    {
                        heroes.Add(companion);
                        accounts.Add(account);
                    }
                }

                PaydayResult result = AllowancePayday.CreditAll(accounts, settings.AllowanceCap);
                for (int i = 0; i < heroes.Count; i++)
                {
                    SetAccount(heroes[i], accounts[i]);
                }

                if (result.Recipients > 0)
                {
                    SuiteLog.Decision("allowance", "clan", heroes.Count + " hero(es) with an account, cap " + settings.AllowanceCap,
                        "payday", "balances unchanged", "credited " + result.TotalCredited + " to " + result.Recipients + " recipient(s)");
                    SuiteLog.Count("allowance", ProofOutcome.Changed);
                }
                else
                {
                    SuiteLog.Skip("allowance", "clan", "payday: no recipients (" + heroes.Count + " hero(es))");
                }

                PlayerMessages.AllowancePayday(result, settings.ShowMessages);
                SuiteLog.EndSection();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance payday", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
                SuiteLog.EndSection("aborted after error");
            }
        }

        /// <summary>Companions of the player clan in the main party that are not in <paramref name="already"/> yet.</summary>
        private static List<Hero> MainPartyCompanionsWithAccount(List<Hero> already)
        {
            var result = new List<Hero>();
            Clan clan = Clan.PlayerClan;
            if (clan == null)
            {
                return result;
            }

            foreach (Hero hero in clan.Heroes)
            {
                if (HeroEligibility.IsMainPartyCompanion(hero) && !already.Contains(hero) && !result.Contains(hero))
                {
                    result.Add(hero);
                }
            }

            foreach (Hero hero in clan.Companions)
            {
                if (HeroEligibility.IsMainPartyCompanion(hero) && !already.Contains(hero) && !result.Contains(hero))
                {
                    result.Add(hero);
                }
            }

            return result;
        }

        #region Muster plans (slice M1)

        /// <summary>The stored plan of a leader; false if none exists. Unknown troop ids are kept (the caller filters).</summary>
        public bool TryGetPlan(Hero hero, out MusterPlan plan)
        {
            plan = null;
            if (hero == null || !_musterPlans.TryGetValue(hero, out MusterPlanData data) || data == null)
            {
                return false;
            }

            plan = MusterPlanCodec.Decode(data.CultureId, data.Targets, null);
            return true;
        }

        /// <summary>Stores a per-troop plan (Mode 0); the shares text of an existing entry is kept.</summary>
        public void SetPlan(Hero hero, MusterPlan plan)
        {
            if (hero == null || plan == null)
            {
                return;
            }

            MusterPlanData data = GetOrCreatePlanData(hero);
            Apply(data, MusterPlanCodec.WithPlan(FieldsOf(data), plan, MusterPlanData.CurrentVersion));
        }

        /// <summary>Stores a shares plan (Mode 1); <paramref name="snapshot"/> goes into Targets and is never read in that mode.</summary>
        public void SetSharesPlan(Hero hero, string cultureId, ClassShares shares, MusterPlan snapshot)
        {
            if (hero == null || shares == null)
            {
                return;
            }

            MusterPlanData data = GetOrCreatePlanData(hero);
            Apply(data, MusterPlanCodec.WithShares(FieldsOf(data), cultureId, ClassSharesCodec.Encode(shares), snapshot,
                MusterPlanData.CurrentVersion));
        }

        /// <summary>The culture and shares text of a stored shares plan; false for a per-troop plan or none.</summary>
        public bool TryGetSharesFields(Hero hero, out string cultureId, out string shares)
        {
            cultureId = null;
            shares = null;
            if (hero == null || !_musterPlans.TryGetValue(hero, out MusterPlanData data) || data == null
                || data.Mode != MusterPlanCodec.ModeShares)
            {
                return false;
            }

            cultureId = data.CultureId;
            shares = data.Shares;
            return true;
        }

        private MusterPlanData GetOrCreatePlanData(Hero hero)
        {
            if (!_musterPlans.TryGetValue(hero, out MusterPlanData data) || data == null)
            {
                data = new MusterPlanData();
                _musterPlans[hero] = data;
            }

            return data;
        }

        private static StoredPlanFields FieldsOf(MusterPlanData data)
        {
            return new StoredPlanFields { Version = data.Version, CultureId = data.CultureId, Targets = data.Targets, Mode = data.Mode, Shares = data.Shares };
        }

        private static void Apply(MusterPlanData data, StoredPlanFields fields)
        {
            data.Version = fields.Version;
            data.CultureId = fields.CultureId;
            data.Targets = fields.Targets;
            data.Mode = fields.Mode;
            data.Shares = fields.Shares;
        }

        /// <summary>Test accessor: the raw saved fields of a leader's plan; false if none is stored.</summary>
        public bool TryGetPlanData(Hero hero, out int version, out string culture, out string targets, out int mode, out string shares)
        {
            version = 0;
            culture = null;
            targets = null;
            mode = 0;
            shares = null;
            if (hero == null || !_musterPlans.TryGetValue(hero, out MusterPlanData data) || data == null)
            {
                return false;
            }

            version = data.Version;
            culture = data.CultureId;
            targets = data.Targets;
            mode = data.Mode;
            shares = data.Shares;
            return true;
        }

        public bool RemovePlan(Hero hero)
        {
            return hero != null && _musterPlans.Remove(hero);
        }

        private void PruneDeadMusterPlans()
        {
            var stale = new List<Hero>();
            foreach (Hero hero in _musterPlans.Keys)
            {
                if (hero == null || !hero.IsAlive)
                {
                    stale.Add(hero);
                }
            }

            foreach (Hero hero in stale)
            {
                _musterPlans.Remove(hero);
            }

            if (stale.Count > 0)
            {
                SuiteLog.Decision("muster", "clan", "dead heroes", "prune plans", stale.Count + " plan(s)", "removed");
                SuiteLog.Count("muster", ProofOutcome.Changed);
            }
        }

        #endregion

        /// <summary>Drop accounts of heroes who died while the mod was not listening (e.g. before it was added).</summary>
        private void PruneDeadHeroes()
        {
            var stale = new List<Hero>();
            foreach (Hero hero in _accounts.Keys)
            {
                if (hero == null || !hero.IsAlive)
                {
                    stale.Add(hero);
                }
            }

            foreach (Hero hero in stale)
            {
                _accounts.Remove(hero);
            }

            PruneDeadMusterPlans();

            if (stale.Count > 0)
            {
                SuiteLog.Decision("allowance", "clan", "dead heroes", "prune accounts", stale.Count + " account(s)", "removed");
                SuiteLog.Count("allowance", ProofOutcome.Changed);
            }
        }
    }
}
