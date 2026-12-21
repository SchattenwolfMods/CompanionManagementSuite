using System;
using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Config;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Suitability;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.Persistence
{
    /// <summary>
    /// Owns the per-hero companion profiles: persists them across save/load and keeps their
    /// suggested combat archetype up to date. Slice 0 only reads/suggests; equip, development,
    /// party-role and task automation attach to this same store in later slices.
    /// </summary>
    public sealed class CompanionSuiteBehavior : CampaignBehaviorBase
    {
        private Dictionary<Hero, CompanionProfileData> _profiles = new Dictionary<Hero, CompanionProfileData>();
        private readonly CombatArchetypeAdvisor _advisor = new CombatArchetypeAdvisor();
        private readonly DailyEquipSummary _dailySummary = new DailyEquipSummary();
        private bool _sessionStartDone;

        // Plain string key in the behavior's own save data (no saveable type, no field id): see SyncData.
        private const string PlayerArmorKey = "CompanionManagementSuite_PlayerArmorLocks";
        private const string PartyRoleLedgerKey = "CompanionManagementSuite_PartyRoleLedger";

        /// <summary>
        /// The party-role ledger as stored (see <c>PartyRoleLedger.Serialize</c>); null or empty = a save that never
        /// had one (the next automatic pass seeds it from the live holders). Written by <c>PartyRoleService</c>.
        /// </summary>
        public string PartyRoleLedgerText { get; set; }

        /// <summary>
        /// Per-slot hand locks of the player's automatic armor (T-0630). Release API for the Alt+A window:
        /// <see cref="ReleasePlayerArmorLock"/> / <see cref="ReleaseAllPlayerArmorLocks"/>.
        /// </summary>
        public PlayerArmorLocks PlayerArmor { get; private set; } = new PlayerArmorLocks();

        /// <summary>Player action: let the mod equip the slot again. True if the slot had a lock or a memory.</summary>
        public bool ReleasePlayerArmorLock(EquipSlot slot)
        {
            bool released = PlayerArmor.Release(slot);
            SuiteLog.Decision("equip", "player armor", "release " + slot, released ? "released" : "nothing to release", null, null);
            return released;
        }

        /// <summary>Player action: release every armor slot. Returns how many slots held a lock or a memory.</summary>
        public int ReleaseAllPlayerArmorLocks()
        {
            int released = PlayerArmor.ReleaseAll();
            SuiteLog.Decision("equip", "player armor", "release all", released + " slot(s) released", null, null);
            return released;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.NewCompanionAdded.AddNonSerializedListener(this, OnNewCompanionAdded);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        }

        public override void SyncData(IDataStore dataStore)
        {
            bool saving = dataStore.IsSaving;
            int before = _profiles != null ? _profiles.Count : 0;

            dataStore.SyncData("CompanionManagementSuite_Profiles", ref _profiles);
            if (_profiles == null)
            {
                _profiles = new Dictionary<Hero, CompanionProfileData>();
            }

            // Additive: a save without this key (old save, or the switch was never on) loads as "no locks,
            // nothing remembered"; the value is one string of item/modifier ids, never an object reference.
            string armorLocks = saving ? PlayerArmor.Serialize() : null;
            dataStore.SyncData(PlayerArmorKey, ref armorLocks);
            if (!saving)
            {
                PlayerArmor = PlayerArmorLocks.Parse(armorLocks);
            }

            // Additive and string-only, like the armor locks above: an old save has no key and reads as null.
            string roleLedger = saving ? (PartyRoleLedgerText ?? string.Empty) : null;
            dataStore.SyncData(PartyRoleLedgerKey, ref roleLedger);
            if (!saving)
            {
                PartyRoleLedgerText = roleLedger;
            }

            SuiteLog.Line(saving
                ? "save: wrote " + before + " companion profile(s)"
                : "load: read " + _profiles.Count + " companion profile(s)");
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            SuiteLog.Section("Campaign session launched");
            try
            {
                // Nothing of a governor visit may leak from another save into this session.
                MarketGateway.ClearTransit();
                RoleMountService.ResetWarnings();
                SuiteLog.Kv("stored profiles", _profiles.Count);
                PruneStaleProfiles();

                // The player hero and clan are still placeholders in a new campaign (character creation comes
                // after this event), so the roster dump and the suggestions wait for the session-start round.
                SuiteLog.EndSection();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("session launch", ex);
                SuiteLog.Count("profiles", ProofOutcome.Failed);
                SuiteLog.EndSection("aborted after error");
            }
        }

        /// <summary>
        /// True once the session-start round has run (or was attempted). Plain field on purpose: the behavior
        /// is created anew for every loaded session, so this is a per-session flag and is never saved.
        /// </summary>
        public bool SessionStartDone => _sessionStartDone;

        /// <summary>
        /// Session-start round: the same automation round as the daily tick, run once at the first moment the
        /// campaign is on the map (so character creation is finished), plus the roster dump and the one
        /// chat line telling the player the suite is active. The caller checks the map state; later calls
        /// do nothing.
        /// </summary>
        public void RunSessionStart()
        {
            if (_sessionStartDone)
            {
                return;
            }

            _sessionStartDone = true;
            SuiteLog.Section("Session start");
            SuiteLog.Kv("player clan", Clan.PlayerClan != null ? Clan.PlayerClan.Name.ToString() : "(none)");

            try
            {
                FocusRepairGateway.Run();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("focus repair", ex);
            }

            try
            {
                LogSkillReadCensus();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("skill read check", ex);
            }

            // Separate try blocks: a fault in one step must not skip the roster dump or the chat line.
            // Governor shopping is excluded here (money safety, see the spec); the daily tick does it.
            try
            {
                RoundResult round = RunAutomationRound(false);
                SuiteLog.Decision("session-start", "round", "first map tick of the session",
                    "automation round " + (round.Ran ? "ran" : "skipped (no equip service)"),
                    null, round.ChangedHeroes + " hero(es) re-equipped, " + round.ChangedSlots + " slot(s)");
            }
            catch (Exception ex)
            {
                SuiteLog.Error("session start round", ex);
            }

            try
            {
                LogRoster();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("session start roster", ex);
            }

            try
            {
                ShowSessionStartLine();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("session start chat line", ex);
            }

            SuiteLog.EndSection();
        }

        private void ShowSessionStartLine()
        {
            var profiles = new List<CompanionProfile>();
            foreach (Hero hero in ManagedHeroes())
            {
                if (hero != Hero.MainHero)
                {
                    profiles.Add(GetProfile(hero));
                }
            }

            SessionStartCounts counts = SessionStartCounts.From(profiles);
            if (!counts.ShowLine)
            {
                SuiteLog.Decision("session-chat", "clan", "no managed companion", "no chat line", null, null);
                return;
            }

            string text = new TextObject("{=CMS_Auto_SessionStart}Companion Suite: auto-equip on for {EQUIP} of {TOTAL} heroes, party roles on for {ROLES}. Alt+A opens the companion window.")
                .SetTextVariable("EQUIP", counts.EquipOn)
                .SetTextVariable("TOTAL", counts.Total)
                .SetTextVariable("ROLES", counts.RolesOn).ToString();
            SuiteLog.Decision("session-chat", "clan", "equip " + counts.EquipOn + "/" + counts.Total + ", roles " + counts.RolesOn,
                "one chat line", null, null);
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Green));
        }

        /// <summary>A companion joined the clan: give a never-configured hero the auto defaults right away.</summary>
        private void OnNewCompanionAdded(Hero companion)
        {
            try
            {
                SettingsBridge.Apply();
                EnsureDefaults(companion, AutoDefaultsTrigger.NewCompanion);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("new companion defaults", ex);
            }
        }

        /// <summary>
        /// Daily tick: catch up the auto defaults for heroes the join hook never saw (old saves, family),
        /// run one automatic equip pass for the Auto heroes of the main party, one for those away from it
        /// (clan party members, leaders, governors) and show at most one
        /// summary line for the day. Nothing here opens a window or asks a question.
        /// </summary>
        private void OnDailyTick()
        {
            try
            {
                RunAutomationRound(true);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("daily tick", ex);
            }
        }

        private struct RoundResult
        {
            public bool Ran;
            public int ChangedHeroes;
            public int ChangedSlots;
        }

        /// <summary>
        /// The automation round shared by the daily tick and the session start: catch up the auto defaults,
        /// refresh the suggestions, run the equip pass for the main party and for the heroes away from it,
        /// and record the changes in the daily summary - which shows the day's one line only once, so a
        /// session-start round and the same day's daily tick never produce two equip lines.
        /// </summary>
        private RoundResult RunAutomationRound(bool allowShopping)
        {
            var result = new RoundResult();
            SettingsBridge.Apply();

            foreach (Hero hero in new List<Hero>(ManagedHeroes()))
            {
                EnsureDefaults(hero, AutoDefaultsTrigger.CatchUp);
                OpenMainPartyAccount(hero);
            }

            // Persist the (hysteresis-damped) suggestions first, so the UI and the gear worn after the
            // pass below name the same role.
            RefreshSuggestions();

            AutoEquipService equip = SuiteServices.EquipService;
            if (equip == null)
            {
                return result;
            }

            result.Ran = true;
            var changes = new List<EquipChange>();
            equip.RunDailyPass(changes, allowShopping ? "daily" : "session-start");

            // Once per day: an Auto hero whose suggested role is a foot role but who still wears a horse (T-0705).
            if (allowShopping)
            {
                int warnDay = (int)CampaignTime.Now.ToDays;
                foreach (Hero hero in new List<Hero>(ManagedHeroes()))
                {
                    RoleMountService.WarnFootWithHorse(hero, GetProfile(hero), warnDay);
                }
            }

            // Auto heroes outside the main party (clan party members and leaders, governors) feed the same
            // list, so the day still gets exactly one summary line.
            int day = (int)CampaignTime.Now.ToDays;
            SuiteServices.AwayEquipService?.RunDaily(day, changes, allowShopping);

            foreach (EquipChange change in changes)
            {
                _dailySummary.Record(day, change.HeroName, change.Slots);
                result.ChangedHeroes++;
                result.ChangedSlots += change.Slots;
            }

            ShowDailySummary(_dailySummary.TakeReport(day), day);
            return result;
        }

        /// <summary>
        /// D19: a companion in the main party whose Equip is Auto and who has no allowance account gets the default one
        /// (once: the account is the marker). One hero's failure is logged and never stops the round.
        /// </summary>
        private void OpenMainPartyAccount(Hero hero)
        {
            try
            {
                SuiteServices.AllowanceService?.OpenMainPartyDefault(hero, GetProfile(hero).EquipAutomation == AutomationLevel.Auto);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("main party default account of " + hero?.Name, ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        private static void ShowDailySummary(IReadOnlyList<EquipChange> report, int day)
        {
            if (report.Count == 0)
            {
                return;
            }

            var entries = new List<string>();
            foreach (EquipChange change in report)
            {
                TextObject entry = change.Slots == 1
                    ? new TextObject("{=CMS_Auto_DailyEntryOne}{NAME} (1 slot)")
                    : new TextObject("{=CMS_Auto_DailyEntryMany}{NAME} ({COUNT} slots)")
                        .SetTextVariable("COUNT", change.Slots);
                entries.Add(entry.SetTextVariable("NAME", change.HeroName).ToString());
            }

            var plain = new List<string>();
            foreach (EquipChange change in report)
            {
                plain.Add(change.HeroName + " (" + change.Slots + ")");
            }

            SuiteLog.Decision("equip-chat", "day " + day, null, "one chat line: " + string.Join(", ", plain), null, null);

            string text = new TextObject("{=CMS_Auto_DailySummary}Companion Suite: Companions re-equipped: {LIST}")
                .SetTextVariable("LIST", string.Join(", ", entries)).ToString();
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Green));
        }

        /// <summary>
        /// Considers the auto defaults for one hero (once, see <see cref="AutoDefaults"/>) and stores the
        /// result. The player hero is never touched. True when defaults were actually applied.
        /// </summary>
        public bool EnsureDefaults(Hero hero, AutoDefaultsTrigger trigger)
        {
            if (hero == null || hero == Hero.MainHero)
            {
                return false;
            }

            CompanionProfile profile = GetProfile(hero);
            AutoDefaultsOutcome outcome = AutoDefaults.Apply(profile, trigger, DevelopmentService.AllowIrreversibleAutomation);
            if (outcome == AutoDefaultsOutcome.AlreadyDone)
            {
                return false;
            }

            SetProfile(hero, profile);
            if (outcome == AutoDefaultsOutcome.Applied)
            {
                SuiteLog.Decision("auto-defaults", hero.Name.ToString(), trigger.ToString(),
                    "equip=Auto, roles=Auto, development=" + profile.DevelopmentAutomation, null, null);
                SuiteLog.Count("auto-defaults", ProofOutcome.Changed);
            }
            else
            {
                SuiteLog.Skip("auto-defaults", hero.Name.ToString(), "already configured by the player - kept as is");
            }

            return outcome == AutoDefaultsOutcome.Applied;
        }

        /// <summary>
        /// One line per loaded session proving the skill reads see the current save's skills: a hero whose
        /// every skill reads 0 means stale skill objects (T-0692).
        /// </summary>
        private void LogSkillReadCensus()
        {
            var census = new SkillReadCensus();
            foreach (Hero hero in ManagedHeroes())
            {
                census.Add(hero.Name.ToString(), new HeroStatsAdapter(hero), HeroStatsAdapter.KnownSkillIds());
            }

            if (census.AllZero == 0)
            {
                SuiteLog.Notice(census.Describe());
            }
            else
            {
                SuiteLog.Warn(census.Describe());
            }
        }

        /// <summary>Dump the managed roster and each hero's facet settings - the baseline for review.</summary>
        private void LogRoster()
        {
            foreach (Hero hero in ManagedHeroes())
            {
                CompanionProfile profile = GetProfile(hero);
                ArchetypeSuggestion suggestion = SuggestArchetype(hero);
                SuiteLog.Detail(hero.Name + " [" + hero.StringId + "]"
                    + " archetype=" + profile.Archetype + " (" + profile.ArchetypeSource + ")"
                    + ", suggestion=" + suggestion.Archetype + " (" + suggestion.Reason + ")"
                    + ", equip=" + profile.EquipAutomation
                    + ", roles=" + profile.PartyRoleAutomation
                    + ", development=" + profile.DevelopmentAutomation);
            }
        }

        /// <summary>Clan companions and family members the suite manages (alive heroes only).</summary>
        public IEnumerable<Hero> ManagedHeroes()
        {
            Clan clan = Clan.PlayerClan;
            if (clan == null)
            {
                yield break;
            }

            var seen = new HashSet<Hero>();
            foreach (Hero hero in clan.Heroes)
            {
                if (HeroEligibility.IsManageable(hero) && seen.Add(hero))
                {
                    yield return hero;
                }
            }

            foreach (Hero hero in clan.Companions)
            {
                if (HeroEligibility.IsManageable(hero) && seen.Add(hero))
                {
                    yield return hero;
                }
            }
        }

        /// <summary>Current stored profile for a hero, or a fresh default if none is stored yet.</summary>
        public CompanionProfile GetProfile(Hero hero)
        {
            if (hero != null && _profiles.TryGetValue(hero, out CompanionProfileData data))
            {
                return data.ToDomain();
            }

            return new CompanionProfile();
        }

        /// <summary>
        /// The archetype the suite currently suggests for a hero, with its justification. An unpinned
        /// hero keeps its last applied suggestion unless the new one wins clearly (hysteresis), so gear
        /// does not flip between roles from one day to the next.
        /// </summary>
        public ArchetypeSuggestion SuggestArchetype(Hero hero)
        {
            CompanionProfile profile = GetProfile(hero);
            CombatArchetype current = profile.ArchetypeSource == ValueSource.ManualOverride
                ? CombatArchetype.Undefined
                : profile.Archetype;
            return _advisor.Suggest(new HeroStatsAdapter(hero), current);
        }

        /// <summary>
        /// Suggests an archetype (with hysteresis) and stores it as the hero's applied suggestion, unless
        /// the player pinned one. Returns the suggestion.
        /// </summary>
        public ArchetypeSuggestion ApplySuggestion(Hero hero)
        {
            ArchetypeSuggestion suggestion = SuggestArchetype(hero);
            CompanionProfile profile = GetProfile(hero);
            profile.ApplySuggestedArchetype(suggestion.Archetype);
            SetProfile(hero, profile);
            return suggestion;
        }

        /// <summary>Whether a profile is stored for the hero (GetProfile also answers for heroes without one).</summary>
        public bool HasProfile(Hero hero)
        {
            return hero != null && _profiles.ContainsKey(hero);
        }

        /// <summary>Drops a hero's stored profile (used by the in-game test rig to clean up a hired hero).</summary>
        public bool RemoveProfile(Hero hero)
        {
            return hero != null && _profiles.Remove(hero);
        }

        public void SetProfile(Hero hero, CompanionProfile profile)
        {
            if (hero == null || profile == null)
            {
                return;
            }

            _profiles[hero] = CompanionProfileData.FromDomain(profile);
        }

        /// <summary>
        /// Drop profiles of heroes who died or left the clan. The store is keyed by Hero and only ever
        /// written, so without this it grows in the save forever.
        /// </summary>
        private void PruneStaleProfiles()
        {
            var stale = new List<Hero>();
            foreach (KeyValuePair<Hero, CompanionProfileData> entry in _profiles)
            {
                if (entry.Key == null || !entry.Key.IsAlive)
                {
                    stale.Add(entry.Key);
                }
            }

            foreach (Hero hero in stale)
            {
                _profiles.Remove(hero);
            }

            if (stale.Count > 0)
            {
                SuiteLog.Decision("profiles", "clan", "departed heroes", "prune profiles", stale.Count + " profile(s)", "removed");
                SuiteLog.Count("profiles", ProofOutcome.Changed);
            }
        }

        /// <summary>Refresh the suggested archetype for every managed hero, respecting manual overrides.</summary>
        public void RefreshSuggestions()
        {
            foreach (Hero hero in ManagedHeroes())
            {
                ApplySuggestion(hero);
            }
        }
    }
}
