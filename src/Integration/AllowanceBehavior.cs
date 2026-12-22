using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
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

        // Not saved: the weekly net income the percentages apply to (rolling average, seeded from the projection after a load).
        private readonly IncomeBasis _basis = new IncomeBasis();
        private bool _basisSeeded;

        // Saved under its own SyncData key: the equipment pool in percent of the weekly net income basis (0 = off, 0..EquipPool.MaxPercent).
        private int _equipPoolPercent;

        // Not saved: whether the loaded entries were checked for the gold -> percent migration (once per load).
        private bool _migrated;

        // Not saved: account holders who led an own party at the last check; a reservation is released when that ends.
        private readonly HashSet<Hero> _leaders = new HashSet<Hero>();

        /// <summary>Set during module init; runs market shopping when a leader's party enters a town.</summary>
        public LeaderShoppingService Shopping { get; set; }

        /// <summary>Set during module init; runs the shopping of the main-party companions when the main party enters a town (D19).</summary>
        public MainPartyShoppingService MainPartyShopping { get; set; }

        /// <summary>Set during module init; gives the pool the heroes the suite manages and their Equip level.</summary>
        public CompanionSuiteBehavior Profiles { get; set; }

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

            // Reservation release (T-0682 design B): when a leader's party ends. The events react at once; the hourly tick
            // catches an end the events do not report (e.g. a party destroyed while its leader was still set).
            CampaignEvents.HeroPrisonerTaken.AddNonSerializedListener(this, (capturer, prisoner) => CheckPartyEnds());
            CampaignEvents.OnGovernorChangedEvent.AddNonSerializedListener(this, (town, oldGovernor, newGovernor) => CheckPartyEnds());
            CampaignEvents.OnPartyDisbandedEvent.AddNonSerializedListener(this, (party, settlement) => CheckPartyEnds());
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, (party, destroyer) => CheckPartyEnds());
            CampaignEvents.OnHeroJoinedPartyEvent.AddNonSerializedListener(this, (hero, party) => CheckPartyEnds());
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, CheckPartyEnds);
        }

        /// <summary>Equipment pool setting in percent of the weekly net income basis; 0 = off. Takes effect at the next payday.</summary>
        public int EquipPoolPercent
        {
            get { return _equipPoolPercent; }
            set { _equipPoolPercent = EquipPool.ClampPercent(value); }
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("CompanionManagementSuite_Allowances", ref _accounts);
            if (_accounts == null)
            {
                _accounts = new Dictionary<Hero, AllowanceData>();
            }

            if (dataStore.IsLoading)
            {
                // Freshly loaded entries may still hold gold amounts, and the in-memory basis belongs to the old session.
                _migrated = false;
                _basisSeeded = false;
                _leaders.Clear();
            }

            // A save without the key leaves the value untouched (IDataStore returns false), so reset it first: no key = pool off.
            if (dataStore.IsLoading)
            {
                _equipPoolPercent = 0;
            }

            dataStore.SyncData("CompanionManagementSuite_EquipPoolPercent", ref _equipPoolPercent);
            if (dataStore.IsLoading)
            {
                _equipPoolPercent = EquipPool.ClampPercent(_equipPoolPercent);
            }

            dataStore.SyncData("CompanionManagementSuite_MusterPlans", ref _musterPlans);
            if (_musterPlans == null)
            {
                _musterPlans = new Dictionary<Hero, MusterPlanData>();
            }
        }

        public bool TryGetAccount(Hero hero, out AllowanceAccount account)
        {
            EnsureReady();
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
            account = new AllowanceAccount(AllowanceSettings.Current.DefaultPercent, false, 0, true);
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

            EnsureReady();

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
                SampleIncome();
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
                EnsureReady();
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

                AllowanceData victimData;
                if (victim != null && _accounts.TryGetValue(victim, out victimData) && victimData != null && victimData.Balance > 0)
                {
                    LogRelease(victim, victimData.Balance, ReleaseTrigger.Killed);
                }

                _leaders.Remove(victim);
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
        /// One payday: credits the percent allowance of every own-party leader of the player clan, then runs the equipment
        /// pool for everybody else (<see cref="RunEquipPool"/>, own section). The weekly tick calls it; public so the
        /// in-game test rig can trigger it. A leader gets an account here only with a default amount above 0.
        /// </summary>
        public void RunPayday()
        {
            AllowanceSettings settings = AllowanceSettings.Current;
            if (!settings.Enabled || Clan.PlayerClan == null)
            {
                return;
            }

            EnsureReady();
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
                        if (settings.DefaultPercent <= 0)
                        {
                            continue;
                        }

                        account = GetOrCreateAccount(leader);
                    }

                    heroes.Add(leader);
                    accounts.Add(account);
                }

                int basis = _basis.Weekly;
                int total = 0;
                int recipients = 0;
                for (int i = 0; i < heroes.Count; i++)
                {
                    int before = accounts[i].Balance;
                    int credited = accounts[i].CreditWeekly(basis, settings.AllowanceCap);
                    SetAccount(heroes[i], accounts[i]);
                    if (credited > 0)
                    {
                        total += credited;
                        recipients++;
                    }

                    SuiteLog.Decision("allowance", heroes[i].Name.ToString(),
                        "pct " + (accounts[i].Unlimited ? "unlimited" : accounts[i].Percent + " %") + ", basis " + basis + "/week (" + _basis.Describe() + ")",
                        "payday", "reserved " + before, "amount " + credited + ", reserved " + accounts[i].Balance);
                }

                var result = new PaydayResult(total, recipients);
                if (result.Recipients > 0)
                {
                    SuiteLog.Decision("allowance", "clan", heroes.Count + " hero(es) with an account, basis " + basis + "/week, cap " + settings.AllowanceCap,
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

            RunEquipPool(settings);
        }

        /// <summary>
        /// Weekly equipment pool for the heroes that are no party leader (T-0707): sweeps entries of heroes who left the
        /// clan, collects the facts of the managed heroes and credits each recipient his share. Own section and own
        /// try/catch, so a fault here never stops the leader payday above. Public so the in-game test rig can trigger it.
        /// </summary>
        public void RunEquipPool(AllowanceSettings settings)
        {
            if (Clan.PlayerClan == null)
            {
                return;
            }

            EnsureReady();
            SuiteLog.Section("Equipment pool");
            try
            {
                SweepLeftClan();
                var heroes = new List<Hero>();
                var entries = new List<PoolEntry>();
                if (Profiles != null)
                {
                    foreach (Hero hero in Profiles.ManagedHeroes())
                    {
                        AllowanceAccount account;
                        TryGetAccount(hero, out account);
                        heroes.Add(hero);
                        entries.Add(new PoolEntry { Facts = PoolFactsOf(hero), Account = account });
                    }
                }

                PoolRoundResult result = EquipPoolRound.Run(_equipPoolPercent, _basis.Weekly, settings.AllowanceCap, entries);
                for (int i = 0; i < entries.Count; i++)
                {
                    PoolEntry entry = entries[i];
                    if (!entry.NeedsSave)
                    {
                        continue;
                    }

                    SetAccount(heroes[i], entry.Account);
                    SuiteLog.Decision("pool", heroes[i].Name.ToString(),
                        "share " + result.Share + ", ceiling " + result.Ceiling + (entry.Created ? ", new pool entry" : string.Empty)
                            + (entry.UnlimitedCleared ? ", non-leader unlimited cleared" : string.Empty),
                        "payday", "balance " + (entry.Account.Balance - entry.Credited), "credited " + entry.Credited + ", balance " + entry.Account.Balance);
                }

                SuiteLog.Line(result.Summary());
                SuiteLog.Count("pool", result.Credited > 0 ? ProofOutcome.Changed : ProofOutcome.Skipped);
                SuiteLog.EndSection();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("equipment pool", ex);
                SuiteLog.Count("pool", ProofOutcome.Failed);
                SuiteLog.EndSection("aborted after error");
            }
        }

        /// <summary>
        /// The pool numbers right now for the live line and the hero detail: the setting, the current income basis and the head
        /// count of the recipients, counted with the same facts and rule as the payday. <paramref name="hero"/> (may be null)
        /// is reported back as recipient or not.
        /// </summary>
        public EquipPoolPreview PreviewEquipPool(Hero hero, out bool heroIsRecipient)
        {
            heroIsRecipient = false;
            EnsureReady();
            int recipients = 0;
            if (Profiles != null && Clan.PlayerClan != null)
            {
                foreach (Hero managed in Profiles.ManagedHeroes())
                {
                    if (EquipPool.IsRecipient(PoolFactsOf(managed)))
                    {
                        recipients++;
                        heroIsRecipient |= managed == hero;
                    }
                }
            }

            return new EquipPoolPreview(_equipPoolPercent, _basis.Weekly, recipients);
        }

        /// <summary>The pool-relevant facts of one hero, read once from the game state (see <see cref="EquipPool.IsRecipient"/>).</summary>
        private PoolHeroFacts PoolFactsOf(Hero hero)
        {
            Town governed = hero.GovernorOf;
            Settlement here = hero.CurrentSettlement;
            AllowanceData data;
            bool hasEntry = _accounts.TryGetValue(hero, out data) && data != null;
            return new PoolHeroFacts
            {
                Alive = hero.IsAlive,
                Active = hero.IsActive,
                Adult = !hero.IsChild,
                Prisoner = hero.IsPrisoner,
                InPlayerClan = hero.Clan == Clan.PlayerClan,
                IsPlayerHero = hero == Hero.MainHero,
                IsOwnPartyLeader = HeroEligibility.IsOwnPartyLeader(hero),
                EquipAuto = Profiles != null && Profiles.GetProfile(hero).EquipAutomation == AutomationLevel.Auto,
                HasEntry = hasEntry,
                EntryShopsOnOwn = hasEntry && data.ShopsOnOwn != 0,
                InMainParty = HeroEligibility.IsMainPartyCompanion(hero),
                HasOtherParty = hero.PartyBelongedTo != null && hero.PartyBelongedTo != MobileParty.MainParty,
                GovernorOfTown = governed != null && governed.Settlement != null && governed.Settlement.IsTown,
                GovernorOfCastle = governed != null && governed.Settlement != null && governed.Settlement.IsCastle,
                GovernorInPlace = HeroEligibility.IsGovernorInPlace(hero),
                InPlayerTown = here != null && here.IsTown && here.OwnerClan == Clan.PlayerClan,
            };
        }

        /// <summary>
        /// Sweep rule a (T-0707 section 4): an entry of a hero who left the player clan (a dismissed companion has no clan) is
        /// removed when it is default-shaped, otherwise its balance is cleared. Dead heroes are pruned elsewhere; absence
        /// (prisoner, travelling, other party, castle) never costs a balance.
        /// </summary>
        private void SweepLeftClan()
        {
            var gone = new List<KeyValuePair<Hero, PoolSweepAction>>();
            foreach (KeyValuePair<Hero, AllowanceData> entry in _accounts)
            {
                Hero hero = entry.Key;
                if (hero == null || entry.Value == null || !hero.IsAlive)
                {
                    continue;
                }

                bool trip = entry.Value.ToTripState().Phase != TripPhase.Idle;
                PoolSweepAction action = EquipPool.Sweep(true, hero.Clan == Clan.PlayerClan,
                    EquipPool.IsDefaultShaped(entry.Value.ToDomain(), trip));
                if (action == PoolSweepAction.Remove || (action == PoolSweepAction.Clear && entry.Value.Balance > 0))
                {
                    gone.Add(new KeyValuePair<Hero, PoolSweepAction>(hero, action));
                }
            }

            foreach (KeyValuePair<Hero, PoolSweepAction> item in gone)
            {
                int balance = _accounts[item.Key].Balance;
                if (item.Value == PoolSweepAction.Remove)
                {
                    RemoveAccount(item.Key);
                }
                else
                {
                    _accounts[item.Key].Balance = 0;
                }

                SuiteLog.Decision("pool", item.Key.Name.ToString(), "left the player clan", "sweep entry",
                    "balance " + balance, item.Value == PoolSweepAction.Remove ? "entry removed" : "balance cleared, entry kept");
                SuiteLog.Count("pool", ProofOutcome.Changed);
            }
        }

        #region Income basis, migration and reservation release (T-0682)

        /// <summary>The weekly net income the percentages apply to right now (rolling average; may be 0 or negative).</summary>
        public int WeeklyIncomeBasis
        {
            get
            {
                EnsureReady();
                return _basis.Weekly;
            }
        }

        /// <summary>Sum of the income percentages of the stored allowances of living own-party leaders (unlimited ones count 0); the pool pays everybody else.</summary>
        public int ClanTotalPercent()
        {
            int total = 0;
            foreach (KeyValuePair<Hero, AllowanceData> entry in _accounts)
            {
                if (entry.Key != null && entry.Key.IsAlive && entry.Value != null && entry.Value.Unlimited == 0
                    && HeroEligibility.IsOwnPartyLeader(entry.Key))
                {
                    total += AllowanceIncome.NeedsMigration(entry.Value.Version) ? 0 : entry.Value.Percent;
                }
            }

            return total;
        }

        /// <summary>
        /// Releases the hero's reservation (balance to 0, rule D1: no gold moves) and writes one proof line. Returns the
        /// amount released; 0 when there was nothing reserved, so a second release does nothing.
        /// </summary>
        public int ReleaseReservation(Hero hero, ReleaseTrigger trigger)
        {
            AllowanceAccount account;
            if (hero == null || !TryGetAccount(hero, out account))
            {
                return 0;
            }

            int released = AllowanceRelease.Release(account, trigger);
            if (released > 0)
            {
                SetAccount(hero, account);
                LogRelease(hero, released, trigger);
            }

            return released;
        }

        private static void LogRelease(Hero hero, int amount, ReleaseTrigger trigger)
        {
            SuiteLog.Decision("allowance", hero.Name.ToString(), AllowanceRelease.Describe(trigger),
                "release reservation", "reserved " + amount, "reserved 0 (no gold moved, it stayed in the purse)");
            SuiteLog.Count("allowance", ProofOutcome.Changed);
        }

        /// <summary>
        /// A hero who has just become a party leader and holds an account opened for the pool (percent 0) gets the leader
        /// default percent, so he is not paid 0 % as a leader (T-0707 W3). The balance stays (OPEN-1).
        /// </summary>
        private void LiftPoolAccountToLeaderPercent(Hero hero)
        {
            AllowanceData data;
            if (!_accounts.TryGetValue(hero, out data) || data == null)
            {
                return;
            }

            int lifted = EquipPoolRound.PercentOnBecomingLeader(data.Percent, data.Unlimited != 0, AllowanceSettings.Current.AutonomousDefaultPercent);
            if (lifted == data.Percent)
            {
                return;
            }

            int old = data.Percent;
            data.Percent = lifted;
            SuiteLog.Decision("allowance", hero.Name.ToString(), "became a party leader with a pool account (0 %)",
                "leader default percent", old + " %, balance " + data.Balance, lifted + " %, balance kept");
            SuiteLog.Count("allowance", ProofOutcome.Changed);
        }

        /// <summary>Releases the reservation of every account holder whose own party ended since the last check.</summary>
        private void CheckPartyEnds()
        {
            try
            {
                if (Clan.PlayerClan == null || _accounts.Count == 0)
                {
                    _leaders.Clear();
                    return;
                }

                EnsureReady();
                var heroes = new List<Hero>(_accounts.Keys);
                foreach (Hero hero in heroes)
                {
                    if (hero == null)
                    {
                        continue;
                    }

                    bool isLeader = HeroEligibility.IsOwnPartyLeader(hero);
                    ReleaseTrigger trigger = AllowanceRelease.TriggerFor(_leaders.Contains(hero), isLeader, !hero.IsAlive,
                        hero.IsPrisoner, hero.GovernorOf != null, hero.PartyBelongedTo == MobileParty.MainParty);
                    if (trigger != ReleaseTrigger.None)
                    {
                        ReleaseReservation(hero, trigger);
                    }

                    if (isLeader && hero.IsAlive && !hero.IsPrisoner)
                    {
                        if (!_leaders.Contains(hero))
                        {
                            LiftPoolAccountToLeaderPercent(hero);
                        }

                        _leaders.Add(hero);
                    }
                    else
                    {
                        _leaders.Remove(hero);
                    }
                }
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("allowance release check", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        /// <summary>
        /// Once per load (as soon as the campaign models exist): seeds the income basis from the current projection,
        /// migrates entries that still hold gold into a percentage, and notes who leads an own party.
        /// </summary>
        private void EnsureReady()
        {
            if (_basisSeeded && _migrated)
            {
                return;
            }

            if (!TrySeedBasis())
            {
                return;
            }

            _migrated = true;
            int basis = _basis.Weekly;
            foreach (KeyValuePair<Hero, AllowanceData> entry in _accounts)
            {
                int oldGold;
                if (entry.Value != null && entry.Value.MigrateToPercent(basis, out oldGold))
                {
                    SuiteLog.Decision("allowance", entry.Key != null ? entry.Key.Name.ToString() : "(unknown hero)",
                        "save from before the income percentage", "migrate allowance", "weekly " + oldGold + " gold",
                        "migrated " + oldGold + " gold -> " + entry.Value.Percent + " % (basis " + basis + "/week)");
                    SuiteLog.Count("allowance", ProofOutcome.Changed);
                }

                if (entry.Key != null && HeroEligibility.IsOwnPartyLeader(entry.Key))
                {
                    _leaders.Add(entry.Key);
                }
            }
        }

        /// <summary>Seeds the basis once from the projection; false while the campaign models are not available yet.</summary>
        private bool TrySeedBasis()
        {
            if (_basisSeeded)
            {
                return true;
            }

            int? projection = ProjectedWeeklyNet();
            if (!projection.HasValue)
            {
                return false;
            }

            _basis.Seed(projection.Value);
            _basisSeeded = true;
            SuiteLog.Line("allowance basis: " + _basis.Describe() + ", " + _basis.Weekly + "/week");
            return true;
        }

        private void SampleIncome()
        {
            int? projection = ProjectedWeeklyNet();
            if (!projection.HasValue)
            {
                return;
            }

            if (!_basisSeeded)
            {
                TrySeedBasis();
                return;
            }

            _basis.Add(projection.Value);
            SuiteLog.Trace("allowance basis: " + _basis.Describe() + ", " + _basis.Weekly + "/week");
        }

        /// <summary>The clan's projected daily net gold change (the vanilla daily change, no side effects) x 7; null without a campaign.</summary>
        private static int? ProjectedWeeklyNet()
        {
            Campaign campaign = Campaign.Current;
            if (campaign == null || campaign.Models == null || campaign.Models.ClanFinanceModel == null || Clan.PlayerClan == null)
            {
                return null;
            }

            try
            {
                float daily = campaign.Models.ClanFinanceModel.CalculateClanGoldChange(Clan.PlayerClan, false, false, false).ResultNumber;
                return IncomeBasis.WeeklyFromDaily(daily);
            }
            catch (System.Exception ex)
            {
                // During campaign creation the finance model can run into parts that do not exist yet: try again later.
                SuiteLog.Error("allowance income projection", ex);
                return null;
            }
        }

        #endregion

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
