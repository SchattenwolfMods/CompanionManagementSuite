using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.MountAndBlade.GauntletUI.Widgets;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// T-0672: the Skirmisher (on foot) and the MountedSkirmisher loadouts. Equip now runs for a hired companion with a
    /// known inventory that holds decoy bows and crossbows. Foot: infantry weapon, shield, 1-2 thrown stacks, no horse,
    /// never a bow or crossbow, formation Infantry. Mounted: horse, 1-2 thrown, one-handed weapon, never a bow or
    /// crossbow, formation Cavalry (vanilla derives the formation from the equipment). Then the roster window's role
    /// grid: 8 buttons, the MountedSkirmisher button takes a real click and fits the window. The companion and the
    /// added items are removed at the end.
    /// </summary>
    public sealed class SkirmisherEquipScenario : IScenario
    {
        // All ids verified in SandBoxCore/ModuleData (weapons.xml, shields.xml, horses_and_others.xml) and re-checked at runtime.
        // One-handed swords only, so the foot phase always takes a shield next to the main weapon (a two-handed sword would not).
        private static readonly string[] MeleeIds = { "empire_sword_2_t3", "empire_sword_1_t2" };
        private const string ShieldId = "leather_round_shield";
        private static readonly string[] ThrownIds = { "western_javelin_1_t2", "western_throwing_axe_1_t1" };
        private const string HorseId = "empire_horse";
        private const string HarnessId = "stripped_leather_harness";
        private static readonly string[] DecoyIds = { "hunting_bow", "default_arrows", "crossbow_a", "bolt_a" };

        public string Id => "companion.skirmisher-equip";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            var given = new List<ItemObject>();
            var all = MeleeIds.Concat(new[] { ShieldId, HorseId, HarnessId }).Concat(ThrownIds).Concat(DecoyIds).ToList();
            string missing = string.Join(", ", all.Where(id => MBObjectManager.Instance.GetObject<ItemObject>(id) == null));
            ctx.Check("setup.items", missing.Length == 0, "all " + all.Count + " item ids exist", missing.Length == 0 ? "ok" : "missing: " + missing);
            if (missing.Length > 0)
            {
                yield break;
            }

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            List<KeyValuePair<EquipmentElement, int>> parkedGear = null;
            Hero hero = null;
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            try
            {
                // Leftover gear from earlier scenarios is parked and put back in finally.
                parkedGear = CompanionFixture.ParkGear(roster);
                ctx.Log("setup: parked gear " + CompanionFixture.DescribeParked(parkedGear));
                hero = CompanionFixture.Hire(ctx, "SK");
                if (!CompanionFixture.CheckJoined(ctx, hero, "SK"))
                {
                    yield break;
                }

                CompanionFixture.ClearBattleEquipment(hero);
                foreach (string id in all)
                {
                    ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(id);
                    roster.AddToCounts(item, 1);
                    given.Add(item);
                }

                bool typesOk = Items(MeleeIds).All(i => IsMelee(i)) && Items(ThrownIds).All(i => i.Type == ItemObject.ItemTypeEnum.Thrown)
                    && Item(ShieldId).Type == ItemObject.ItemTypeEnum.Shield && Item(HorseId).Type == ItemObject.ItemTypeEnum.Horse
                    && Item(HarnessId).Type == ItemObject.ItemTypeEnum.HorseHarness;
                ctx.Check("setup.item-types", typesOk, "melee/thrown/shield/horse/harness ids have the expected ItemTypeEnum",
                    string.Join(", ", all.Select(id => id + "=" + Item(id).Type)));
                if (!typesOk)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(1);

                foreach (ScenarioStep step in FootPhase(ctx, behavior, hero, roster))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in MountedPhase(ctx, behavior, hero, roster))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in RoleHorsePhase(ctx, behavior, hero, roster))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in OwnPartyAndPlayerPhase(ctx, behavior, roster))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in UiPhase(ctx, behavior, hero))
                {
                    yield return step;
                }
            }
            finally
            {
                string closeError = CompanionFixture.CloseRosterWindows();
                if (closeError != null)
                {
                    ctx.Log("CloseRosterWindows failed: " + closeError);
                }

                if (hero != null && hero.Clan == Clan.PlayerClan)
                {
                    RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, hero);
                }

                // Whatever of the added items still lies in the inventory goes; what the hero wore left with it.
                foreach (ItemObject item in given)
                {
                    int left = CountOf(roster, item);
                    if (left > 0)
                    {
                        roster.AddToCounts(item, -left);
                    }
                }

                if (parkedGear != null)
                {
                    CompanionFixture.UnparkGear(roster, parkedGear);
                }
            }

            bool restored = parkedGear != null && CompanionFixture.ParkedRestored(roster, parkedGear);
            ctx.Check("cleanup.inventory", restored, "parked rows restored and own items removed (no other gear rows left)",
                parkedGear == null ? "nothing parked" : restored ? "ok" : "counts differ (" + CompanionFixture.CountGearRows(roster) + " gear rows, " + parkedGear.Count + " parked)");
            bool noWindow = !(ScreenManager.TopScreen is RosterGauntletScreen);
            ctx.Check("cleanup.no-window", noWindow, "no roster window left on top", noWindow ? "ok" : "still " + ScreenManager.TopScreen);
            if (hero != null)
            {
                bool gone = hero.Clan != Clan.PlayerClan && !behavior.ManagedHeroes().Contains(hero);
                ctx.Check("cleanup.companion-removed", gone, "the hired companion is no longer in the clan or managed", gone ? "ok" : "still there");
            }
        }

        private static IEnumerable<ScenarioStep> FootPhase(IScenarioContext ctx, CompanionSuiteBehavior behavior, Hero hero, ItemRoster roster)
        {
            ReturnGear(hero, roster);
            Pin(behavior, hero, CombatArchetype.Skirmisher);
            yield return ScenarioStep.Ticks(1);
            int changed = SuiteServices.EquipService.EquipNow(hero);
            ctx.Log("foot: EquipNow changed " + changed + ", gear " + Describe(hero));

            List<ItemObject> weapons = WeaponSlotItems(hero);
            ItemObject main = weapons.FirstOrDefault(IsMelee);
            ctx.Log("foot: main weapon " + (main == null ? "(none)" : main.StringId));
            ctx.Check("foot.main-weapon", main != null, "a non-thrown melee weapon in a weapon slot", Describe(hero));
            ctx.Check("foot.shield", weapons.Any(i => i.Type == ItemObject.ItemTypeEnum.Shield), "a shield in a weapon slot", Describe(hero));
            int thrown = weapons.Count(i => i.Type == ItemObject.ItemTypeEnum.Thrown);
            ctx.Check("foot.thrown-count", thrown == 1 || thrown == 2, "1 or 2 thrown stacks", thrown + " (" + Describe(hero) + ")");
            ItemObject horse = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
            ctx.Check("foot.no-horse", horse == null, "horse slot empty", horse == null ? "empty" : horse.StringId);
            CheckNoRanged(ctx, "foot.no-bow-crossbow", hero);
            FormationClass formation = hero.CharacterObject.GetFormationClass();
            ctx.Check("foot.formation", formation == FormationClass.Infantry, "Infantry", formation.ToString());
        }

        private static IEnumerable<ScenarioStep> MountedPhase(IScenarioContext ctx, CompanionSuiteBehavior behavior, Hero hero, ItemRoster roster)
        {
            ReturnGear(hero, roster);
            Pin(behavior, hero, CombatArchetype.MountedSkirmisher);
            yield return ScenarioStep.Ticks(1);
            int changed = SuiteServices.EquipService.EquipNow(hero);
            ctx.Log("mounted: EquipNow changed " + changed + ", gear " + Describe(hero));

            List<ItemObject> weapons = WeaponSlotItems(hero);
            ItemObject horse = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
            ctx.Check("mounted.horse", horse != null && horse.Type == ItemObject.ItemTypeEnum.Horse, "a horse in the horse slot",
                horse == null ? "empty" : horse.StringId);
            int thrown = weapons.Count(i => i.Type == ItemObject.ItemTypeEnum.Thrown);
            ctx.Check("mounted.thrown-count", thrown == 1 || thrown == 2, "1 or 2 thrown stacks", thrown + " (" + Describe(hero) + ")");
            ctx.Check("mounted.one-handed", weapons.Any(i => i.Type == ItemObject.ItemTypeEnum.OneHandedWeapon), "a one-handed weapon in a weapon slot", Describe(hero));
            CheckNoRanged(ctx, "mounted.no-bow-crossbow", hero);
            FormationClass formation = hero.CharacterObject.GetFormationClass();
            ctx.Check("mounted.formation", formation == FormationClass.Cavalry, "Cavalry", formation.ToString());
            bool shield = weapons.Any(i => i.Type == ItemObject.ItemTypeEnum.Shield);
            int used = weapons.Count;
            ctx.Check("mounted.shield-if-room", shield || used >= 4, "a shield, or all 4 weapon slots used",
                "shield " + shield + ", weapon slots used " + used);
        }

        /// <summary>
        /// T-0705: a foot role moves the worn horse and harness into the main inventory, a mounted role takes them back,
        /// neither Equip now nor the daily pass undoes it, an empty horse stock skips with a log line, and an Auto hero
        /// whose suggestion is a foot role while a horse is worn gets the daily WARN line (and nothing moves).
        /// </summary>
        private static IEnumerable<ScenarioStep> RoleHorsePhase(IScenarioContext ctx, CompanionSuiteBehavior behavior, Hero hero, ItemRoster roster)
        {
            MethodInfo daily = typeof(CompanionSuiteBehavior).GetMethod("OnDailyTick", BindingFlags.Instance | BindingFlags.NonPublic);
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            ctx.Check("rolehorse.setup", daily != null && setup != null && hero.PartyBelongedTo == MobileParty.MainParty,
                "OnDailyTick and LeaderSetupService found, the hero is in MobileParty.MainParty",
                "daily " + (daily != null) + ", setup " + (setup != null) + ", party " + hero.PartyBelongedTo);
            if (daily == null || setup == null || hero.PartyBelongedTo != MobileParty.MainParty)
            {
                yield break;
            }

            ItemObject horse = Item(HorseId);
            ItemObject harness = Item(HarnessId);
            ItemObject packAnimal = MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse");
            ItemObject weakHorse = WeakestRidingHorse(horse);
            int weakBefore = weakHorse == null ? 0 : CountOf(roster, weakHorse);
            int packBefore = packAnimal == null ? 0 : CountOf(roster, packAnimal);
            List<ItemRosterElement> removedHorses = new List<ItemRosterElement>();
            var otherProfiles = new Dictionary<Hero, CompanionProfile>();
            try
            {
                // Other managed heroes must not take part in the daily pass (their profiles are put back in finally).
                foreach (Hero other in behavior.ManagedHeroes().Where(h => h != hero).ToList())
                {
                    otherProfiles[other] = behavior.HasProfile(other) ? behavior.GetProfile(other) : null;
                    CompanionProfile parked = behavior.GetProfile(other);
                    parked.DefaultsApplied = true;
                    parked.EquipAutomation = AutomationLevel.Off;
                    behavior.SetProfile(other, parked);
                }

                // Start state: no weapons, the horse and the harness worn, none of them left in the inventory.
                ReturnGear(hero, roster);
                WearHorse(hero, roster, horse, harness);
                int horse0 = CountOf(roster, horse);
                int harness0 = CountOf(roster, harness);
                ctx.Log("rolehorse: start gear " + Describe(hero) + ", inventory horse " + horse0 + ", harness " + harness0);
                yield return ScenarioStep.Ticks(1);

                // The bug repro: with the horse worn the hero is in the Cavalry formation, before any role change.
                CheckFormation(ctx, "rolehorse.start.formation", hero, FormationClass.Cavalry);

                // 1. Infantry by the player: horse and harness go to the main inventory.
                bool ok = setup.SetArchetype(hero, CombatArchetype.Infantry, RoleMountTrigger.PlayerDetail);
                ctx.Check("rolehorse.foot.call", ok, "SetArchetype(Infantry, PlayerDetail) is accepted", ok.ToString());
                CheckMountSlots(ctx, "rolehorse.foot", hero, false);
                ctx.Check("rolehorse.foot.inventory", CountOf(roster, horse) == horse0 + 1 && CountOf(roster, harness) == harness0 + 1,
                    "main inventory holds one more horse and one more harness (" + (horse0 + 1) + "/" + (harness0 + 1) + ")",
                    "horse " + CountOf(roster, horse) + ", harness " + CountOf(roster, harness));
                CheckFormation(ctx, "rolehorse.foot.formation", hero, FormationClass.Infantry);

                // 2. Equip now and the daily pass must not bring the horse back for a pinned foot role.
                SuiteServices.EquipService.EquipNow(hero);
                CheckMountSlots(ctx, "rolehorse.foot.after-equip-now", hero, false);
                daily.Invoke(behavior, null);
                CheckMountSlots(ctx, "rolehorse.foot.after-daily", hero, false);
                ctx.Check("rolehorse.foot.inventory-after-passes", CountOf(roster, horse) == horse0 + 1 && CountOf(roster, harness) == harness0 + 1,
                    "horse and harness still in the inventory after Equip now and the daily pass",
                    "horse " + CountOf(roster, horse) + ", harness " + CountOf(roster, harness));
                yield return ScenarioStep.Ticks(1);

                // 3. Cavalry by the player: the best usable horse and its harness come back. A weaker riding horse is seeded
                // explicitly, so the check does not rest on the test horse being the only one.
                bool seeded = weakHorse != null && weakHorse.Effectiveness < horse.Effectiveness;
                if (seeded)
                {
                    roster.AddToCounts(weakHorse, 1);
                }

                ctx.Check("rolehorse.mounted.seed", seeded, "a weaker riding horse is in the inventory next to " + HorseId,
                    weakHorse == null ? "none found" : weakHorse.StringId + " " + weakHorse.Effectiveness + " vs " + horse.Effectiveness);
                ok = setup.SetArchetype(hero, CombatArchetype.Cavalry, RoleMountTrigger.PlayerDetail);
                ctx.Check("rolehorse.mounted.call", ok, "SetArchetype(Cavalry, PlayerDetail) is accepted", ok.ToString());
                CheckMountSlots(ctx, "rolehorse.mounted", hero, true);
                ItemObject wornHorse = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
                ctx.Check("rolehorse.mounted.best-horse", wornHorse == horse && (!seeded || CountOf(roster, weakHorse) == weakBefore + 1),
                    HorseId + " (the better one) is worn and the weaker " + (weakHorse == null ? "?" : weakHorse.StringId) + " stays in the inventory",
                    "worn " + (wornHorse == null ? "empty" : wornHorse.StringId) + ", weaker in inventory " + (weakHorse == null ? 0 : CountOf(roster, weakHorse)));
                ctx.Check("rolehorse.mounted.inventory", CountOf(roster, horse) == horse0 && CountOf(roster, harness) == harness0,
                    "main inventory is back to " + horse0 + " horse(s) and " + harness0 + " harness(es)",
                    "horse " + CountOf(roster, horse) + ", harness " + CountOf(roster, harness));
                CheckFormation(ctx, "rolehorse.mounted.formation", hero, FormationClass.Cavalry);
                yield return ScenarioStep.Ticks(1);

                // 4. Infantry again, the horses leave the inventory, then Cavalry: nothing to take, a skip line says so.
                setup.SetArchetype(hero, CombatArchetype.Infantry, RoleMountTrigger.PlayerDetail);
                removedHorses = RemoveHorsesFromRoster(roster);
                if (packAnimal != null)
                {
                    roster.AddToCounts(packAnimal, 1);
                }

                // Only a pack animal is left: it is no riding horse, so the mounted role must skip.
                long skipOffset = CompanionFixture.LogLength();
                setup.SetArchetype(hero, CombatArchetype.Cavalry, RoleMountTrigger.PlayerDetail);
                CheckMountSlots(ctx, "rolehorse.no-horse", hero, false);
                string skipLog = CompanionFixture.ReadLogSince(skipOffset);
                string heroName = hero.Name.ToString();
                bool skipLine = skipLog != null && skipLog.Split('\n').Any(l => l.Contains("no usable horse in roster") && l.Contains(heroName));
                ctx.Check("rolehorse.no-horse.log-skip", skipLine, "the mod log has a skip line 'no usable horse in roster' for " + heroName,
                    skipLog == null ? "no mod log file" : skipLine ? "ok" : "not found in " + skipLog.Length + " appended chars");
                yield return ScenarioStep.Ticks(1);

                if (packAnimal != null)
                {
                    roster.AddToCounts(packAnimal, -1);
                }

                // 4b. A pinned foot role with a horse worn gets no WARN (only Auto heroes are warned).
                RoleMountService.ResetWarnings();
                ReturnGear(hero, roster);
                WearHorse(hero, roster, horse, harness);
                Pin(behavior, hero, CombatArchetype.Infantry);
                long pinnedOffset = CompanionFixture.LogLength();
                daily.Invoke(behavior, null);
                string pinnedLog = CompanionFixture.ReadLogSince(pinnedOffset);
                bool pinnedWarned = pinnedLog != null && pinnedLog.Split('\n').Any(l => l.Contains("WARN") && l.Contains("role-mount " + heroName));
                ctx.Check("rolehorse.warn.pinned-silent", pinnedLog != null && !pinnedWarned, "no WARN 'role-mount " + heroName + "' for a pinned foot role with a horse",
                    pinnedLog == null ? "no mod log file" : pinnedWarned ? "a WARN line was logged" : "ok");
                yield return ScenarioStep.Ticks(1);

                // 5. Auto role with a foot suggestion while a horse is worn: the daily pass warns and moves nothing.
                // The suggestion follows the skills (melee on top, Riding below Athletics gives Infantry); the check
                // is only meaningful when the live suggestion really is a foot role, so that is asserted first.
                ReturnGear(hero, roster);
                WearHorse(hero, roster, horse, harness);
                CompanionFixture.SetSkill(hero, DefaultSkills.OneHanded, 200);
                CompanionFixture.SetSkill(hero, DefaultSkills.Athletics, 100);
                CompanionFixture.SetSkill(hero, DefaultSkills.Riding, 0);
                CompanionProfile auto = behavior.GetProfile(hero);
                auto.ResetArchetypeToAuto();
                behavior.SetProfile(hero, auto);
                CombatArchetype suggested = behavior.SuggestArchetype(hero).Archetype;
                bool footSuggestion = CombatRoles.IsFootRole(suggested);
                ctx.Check("rolehorse.warn.setup", footSuggestion && !hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty,
                    "role Auto, the live suggestion is a foot role and a horse is worn",
                    "suggestion " + suggested + ", worn " + Describe(hero));
                if (footSuggestion)
                {
                    RoleMountService.ResetWarnings();
                    long warnOffset = CompanionFixture.LogLength();
                    daily.Invoke(behavior, null);
                    string warnLog = CompanionFixture.ReadLogSince(warnOffset);
                    bool warned = warnLog != null && warnLog.Split('\n').Any(l => l.Contains("WARN") && l.Contains("role-mount " + heroName));
                    ctx.Check("rolehorse.warn.line", warned, "the daily pass logs a WARN 'role-mount " + heroName + ": role Auto resolves to ...'",
                        warnLog == null ? "no mod log file" : warned ? "ok" : "not found in " + warnLog.Length + " appended chars");
                    ItemObject worn = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
                    ctx.Check("rolehorse.warn.nothing-moved", worn == horse, "the WARN changes nothing: " + HorseId + " still worn",
                        worn == null ? "empty" : worn.StringId);
                }
            }
            finally
            {
                foreach (KeyValuePair<Hero, CompanionProfile> pair in otherProfiles)
                {
                    if (pair.Value != null)
                    {
                        behavior.SetProfile(pair.Key, pair.Value);
                    }
                    else
                    {
                        behavior.RemoveProfile(pair.Key);
                    }
                }

                // The hero is removed by the caller; the gear he wears goes back to the inventory for the final cleanup.
                ReturnGear(hero, roster);
                RoleMountService.ResetWarnings();

                // Horses of the save that step 4 took out of the main inventory go back; the seeded ones leave again.
                foreach (ItemRosterElement row in removedHorses)
                {
                    roster.AddToCounts(row.EquipmentElement, row.Amount);
                }

                if (weakHorse != null && CountOf(roster, weakHorse) > weakBefore)
                {
                    roster.AddToCounts(weakHorse, weakBefore - CountOf(roster, weakHorse));
                }

                if (packAnimal != null && CountOf(roster, packAnimal) > packBefore)
                {
                    roster.AddToCounts(packAnimal, packBefore - CountOf(roster, packAnimal));
                }
            }
        }

        /// <summary>The riding horse (no pack animal) with the lowest Effectiveness, other than <paramref name="not"/>; null when none.</summary>
        private static ItemObject WeakestRidingHorse(ItemObject not)
        {
            ItemObject weakest = null;
            foreach (ItemObject item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (item == not || item.Type != ItemObject.ItemTypeEnum.Horse || item.HorseComponent == null || !item.HorseComponent.IsMount)
                {
                    continue;
                }

                if (weakest == null || item.Effectiveness < weakest.Effectiveness)
                {
                    weakest = item;
                }
            }

            return weakest;
        }

        /// <summary>
        /// T-0705 negatives: a hero leading an own clan party keeps the worn horse for a foot role (vanilla sells stored horses),
        /// and the player's character is untouched while the player-gear switch is off.
        /// </summary>
        private static IEnumerable<ScenarioStep> OwnPartyAndPlayerPhase(IScenarioContext ctx, CompanionSuiteBehavior behavior, ItemRoster roster)
        {
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            ItemObject horse = Item(HorseId);
            ItemObject harness = Item(HarnessId);
            Hero leader = null;
            MobileParty party = null;
            bool playerGear = PlayerArmorSettings.Enabled;
            Hero player = Hero.MainHero;
            EquipmentElement playerHorse = player.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse);
            bool seededPlayerGear = false;
            try
            {
                if (setup == null || parties == null)
                {
                    ctx.Check("rolehorse.ownparty.setup", false, "LeaderSetupService and ClanPartyService are set", "null");
                    yield break;
                }

                // Own party leader.
                leader = CompanionFixture.Hire(ctx, "SKP");
                CompanionFixture.ClearBattleEquipment(leader);
                bool created = CompanionFixture.CheckJoined(ctx, leader, "SKP") && parties.CreatePartyFor(leader);
                yield return ScenarioStep.Ticks(1);
                party = leader.PartyBelongedTo;
                bool leads = created && party != null && party != MobileParty.MainParty && HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("rolehorse.ownparty.setup", leads, "the hero leads an own clan party other than the main party", leads ? "ok" : "no");
                if (leads)
                {
                    WearHorse(leader, roster, horse, harness);
                    CheckFormation(ctx, "rolehorse.ownparty.start.formation", leader, FormationClass.Cavalry);
                    bool ok = setup.SetArchetype(leader, CombatArchetype.Infantry, RoleMountTrigger.PlayerDetail);
                    ctx.Check("rolehorse.ownparty.call", ok, "SetArchetype(Infantry, PlayerDetail) is accepted", ok.ToString());
                    ItemObject worn = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
                    ItemObject wornHarness = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.HorseHarness).Item;
                    ctx.Check("rolehorse.ownparty.keeps-horse", worn == horse && wornHarness == harness,
                        "the own-party leader keeps horse and harness worn for a foot role",
                        "horse " + (worn == null ? "empty" : worn.StringId) + ", harness " + (wornHarness == null ? "empty" : wornHarness.StringId));
                    ctx.Check("rolehorse.ownparty.roster-untouched", CountOf(party.ItemRoster, horse) == 0 && CountOf(party.ItemRoster, harness) == 0,
                        "nothing was stored in the party's roster",
                        "horse " + CountOf(party.ItemRoster, horse) + ", harness " + CountOf(party.ItemRoster, harness));

                    // K1: the Muster stepper moves nothing, Cancel restores the opening role, Done moves exactly once.
                    ReturnGear(leader, roster);
                    setup.SetArchetype(leader, CombatArchetype.Crossbow, RoleMountTrigger.PlayerMusterStep);
                    party.ItemRoster.AddToCounts(horse, 1);
                    string leaderName = leader.Name.ToString();
                    bool pinned;
                    var first = new MusterWindowScenario.Opened();
                    foreach (ScenarioStep step in MusterWindowScenario.OpenWindow(leader, first))
                    {
                        yield return step;
                    }

                    bool stepNoMove = false;
                    if (first.Vm != null)
                    {
                        first.Vm.ExecuteNextArchetype();
                        CombatArchetype stepped = setup.GetArchetype(leader, out pinned);
                        stepNoMove = stepped == CombatArchetype.Cavalry && leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty;
                        first.Vm.ExecuteCancel();
                    }

                    yield return ScenarioStep.Ticks(3);
                    CombatArchetype afterCancel = setup.GetArchetype(leader, out pinned);
                    bool cancelOk = first.Vm != null && stepNoMove && afterCancel == CombatArchetype.Crossbow && pinned
                        && leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty;
                    ctx.Check("rolehorse.muster.cancel", cancelOk,
                        "stepper to Cavalry moves no horse; Cancel restores Crossbow (pinned) and the Horse slot stays empty",
                        "window " + (first.Vm != null) + ", step no move " + stepNoMove + ", after cancel " + afterCancel + " pinned " + pinned);

                    var second = new MusterWindowScenario.Opened();
                    foreach (ScenarioStep step in MusterWindowScenario.OpenWindow(leader, second))
                    {
                        yield return step;
                    }

                    long doneOffset = CompanionFixture.LogLength();
                    bool slotEmptyBeforeDone = false;
                    if (second.Vm != null)
                    {
                        second.Vm.ExecuteNextArchetype();
                        second.Vm.ExecuteNextArchetype();
                        second.Vm.ExecutePreviousArchetype();
                        slotEmptyBeforeDone = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty;
                        second.Vm.ExecuteDone();
                    }

                    yield return ScenarioStep.Ticks(3);
                    string doneLog = CompanionFixture.ReadLogSince(doneOffset);
                    int moves = doneLog == null ? -1 : doneLog.Split('\n').Count(l => l.Contains("equip Horse") && l.Contains(leaderName));
                    ItemObject doneHorse = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
                    ctx.Check("rolehorse.muster.done", second.Vm != null && slotEmptyBeforeDone && doneHorse == horse && moves == 1 && CountOf(party.ItemRoster, horse) == 0,
                        "three stepper clicks move nothing; Done puts " + HorseId + " on exactly once (one 'equip Horse' log line)",
                        "window " + (second.Vm != null) + ", empty before Done " + slotEmptyBeforeDone + ", worn " + (doneHorse == null ? "empty" : doneHorse.StringId)
                        + ", log lines " + moves + ", party roster " + CountOf(party.ItemRoster, horse));
                }

                // The player's own character with the player-gear switch off.
                PlayerArmorSettings.Enabled = false;
                if (playerHorse.IsEmpty)
                {
                    WearHorse(player, roster, horse, harness);
                    seededPlayerGear = true;
                }

                ItemObject before = player.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
                int rosterHorse = CountOf(roster, horse);
                RoleMountMove move = RoleMountService.ApplyRoleChange(player, CombatArchetype.Infantry, CombatArchetype.Cavalry, RoleMountTrigger.PlayerDetail);
                ItemObject after = player.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
                ctx.Check("rolehorse.player.untouched", move == RoleMountMove.None && before != null && after == before && CountOf(roster, horse) == rosterHorse,
                    "player gear off: a foot role moves nothing of the player's horse",
                    "move " + move + ", horse before " + (before == null ? "empty" : before.StringId) + ", after " + (after == null ? "empty" : after.StringId));
            }
            finally
            {
                PlayerArmorSettings.Enabled = playerGear;
                if (seededPlayerGear)
                {
                    // Only the seeded mount slots go back; the player's own weapons are never touched.
                    foreach (EquipmentIndex slot in new[] { EquipmentIndex.Horse, EquipmentIndex.HorseHarness })
                    {
                        EquipmentElement element = player.BattleEquipment.GetEquipmentFromSlot(slot);
                        if (element.Item != null)
                        {
                            roster.AddToCounts(element.Item, 1);
                            player.BattleEquipment.AddEquipmentToSlotWithoutAgent(slot, new EquipmentElement());
                        }
                    }
                }

                if (leader != null)
                {
                    ReturnGear(leader, roster);
                }

                if (party != null && party != MobileParty.MainParty && party.IsActive)
                {
                    if (party.CurrentSettlement != null)
                    {
                        LeaveSettlementAction.ApplyForParty(party);
                    }

                    DestroyPartyAction.Apply(null, party);
                }

                if (leader != null)
                {
                    if (leader.Clan == Clan.PlayerClan)
                    {
                        RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, leader);
                    }

                    behavior.RemoveProfile(leader);
                }
            }

            yield return ScenarioStep.Ticks(1);
        }

        private static void CheckMountSlots(IScenarioContext ctx, string id, Hero hero, bool expectWorn)
        {
            ItemObject horse = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).Item;
            ItemObject harness = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.HorseHarness).Item;
            bool ok = expectWorn
                ? horse != null && horse.Type == ItemObject.ItemTypeEnum.Horse && harness != null && harness.Type == ItemObject.ItemTypeEnum.HorseHarness
                : horse == null && harness == null;
            ctx.Check(id + ".slots", ok, expectWorn ? "Horse and HorseHarness slots filled" : "Horse and HorseHarness slots empty",
                "horse " + (horse == null ? "empty" : horse.StringId) + ", harness " + (harness == null ? "empty" : harness.StringId));
        }

        private static void CheckFormation(IScenarioContext ctx, string id, Hero hero, FormationClass expected)
        {
            FormationClass formation = hero.CharacterObject.GetFormationClass();
            ctx.Check(id, formation == expected, expected.ToString(), formation.ToString());
        }

        /// <summary>Takes one horse and one harness out of the inventory (adding them first when missing) and puts them on the hero.</summary>
        private static void WearHorse(Hero hero, ItemRoster roster, ItemObject horse, ItemObject harness)
        {
            foreach (ItemObject item in new[] { horse, harness })
            {
                if (CountOf(roster, item) < 1)
                {
                    roster.AddToCounts(item, 1);
                }

                roster.AddToCounts(item, -1);
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(
                    item.Type == ItemObject.ItemTypeEnum.Horse ? EquipmentIndex.Horse : EquipmentIndex.HorseHarness, new EquipmentElement(item));
            }
        }

        /// <summary>Takes every horse row out of the inventory and returns the removed rows, so the caller can put them back.</summary>
        private static List<ItemRosterElement> RemoveHorsesFromRoster(ItemRoster roster)
        {
            var horses = new List<ItemRosterElement>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.EquipmentElement.Item.Type == ItemObject.ItemTypeEnum.Horse && row.Amount > 0)
                {
                    horses.Add(row);
                }
            }

            foreach (ItemRosterElement row in horses)
            {
                roster.AddToCounts(row.EquipmentElement, -row.Amount);
            }

            return horses;
        }

        private static IEnumerable<ScenarioStep> UiPhase(IScenarioContext ctx, CompanionSuiteBehavior behavior, Hero hero)
        {
            // Start from another pinned role, so that the click's effect can be told from the state left by the mounted phase.
            Pin(behavior, hero, CombatArchetype.Infantry);

            var o = new RosterWindowScenario.Opened();
            foreach (ScenarioStep step in RosterWindowScenario.OpenWindow(o))
            {
                yield return step;
            }

            if (o.Vm == null)
            {
                ctx.Check("ui.opened", false, "the roster window opens", "not opened: " + ScreenManager.TopScreen);
                yield break;
            }

            yield return ScenarioStep.Ticks(3);
            RosterItemVM item = o.Vm.Heroes.FirstOrDefault(t => t.Hero == hero);
            int index = item == null ? -1 : o.Vm.Heroes.IndexOf(item);
            Widget list = o.Root.FindChild("HeroList", true);
            ButtonWidget tile = list == null || index < 0 || index >= list.ChildCount ? null : list.GetChild(index) as ButtonWidget;
            ctx.Check("ui.tile", tile != null, "the companion has a tile button in HeroList", tile == null ? "missing (index " + index + ")" : "index " + index);
            if (tile == null)
            {
                yield break;
            }

            foreach (ScenarioStep step in RosterWindowScenario.ScrollIntoView(ctx, "ui", o, tile))
            {
                yield return step;
            }

            UiClickResult open = UiClick.Click(tile);
            ctx.Check("ui.tile-click", open.HitTarget && open.Clicked, "a real click on the tile hits it", open.Describe());
            yield return ScenarioStep.Ticks(8);
            bool shown = o.Vm.IsHeroDetailOpen && o.Vm.HeroDetail.Hero == hero && ScreenManager.TopScreen is RosterGauntletScreen;
            ctx.Check("ui.detail-shown", shown, "the detail view of the companion is open", "open " + o.Vm.IsHeroDetailOpen + ", top " + ScreenManager.TopScreen);
            if (!shown)
            {
                yield break;
            }

            HeroDetailVM vm = o.Vm.HeroDetail;
            Widget detail = o.Root.FindChild("HeroDetail", true);
            Widget grid = detail == null ? null : detail.FindChild("DetailRoleGrid", true);
            bool eight = grid != null && grid.ChildCount == 8 && vm.RoleOptions.Count == 8;
            ctx.Check("ui.role-grid-8", eight, "the role grid holds 8 buttons, one per role option (7 roles + Automatic)",
                grid == null ? "grid missing" : "buttons " + grid.ChildCount + ", options " + vm.RoleOptions.Count);
            if (!eight)
            {
                yield break;
            }

            // Geometry of every role button: inside the window, label on one line.
            Widget window = o.Root.FindChild("RosterContainer", true);
            var problems = new List<string>();
            for (int i = 0; i < grid.ChildCount; i++)
            {
                Widget b = grid.GetChild(i);
                if (window != null && (b.GlobalPosition.X < window.GlobalPosition.X - 0.5f || b.GlobalPosition.Y < window.GlobalPosition.Y - 0.5f
                    || b.GlobalPosition.X + b.Size.X > window.GlobalPosition.X + window.Size.X + 0.5f
                    || b.GlobalPosition.Y + b.Size.Y > window.GlobalPosition.Y + window.Size.Y + 0.5f))
                {
                    problems.Add("button " + i + " outside the window");
                }

                TextWidget label = b.GetAllChildrenOfTypeRecursive<TextWidget>().FirstOrDefault();
                string fit = label == null ? "label missing" : DetailDeScenario.TextFitProblem(label);
                if (fit != null)
                {
                    problems.Add("button " + i + " label: " + fit);
                }
            }

            ctx.Check("ui.role-buttons-geometry", window != null && problems.Count == 0,
                "all 8 role buttons lie fully inside the roster window and their labels are one line",
                window == null ? "RosterContainer missing" : problems.Count == 0 ? "ok" : string.Join("; ", problems));

            int at = -1;
            for (int i = 0; i < vm.RoleOptions.Count; i++)
            {
                if (vm.RoleOptions[i].Archetype == CombatArchetype.MountedSkirmisher)
                {
                    at = i;
                }
            }

            ctx.Check("ui.mounted-option", at >= 0, "RoleOptions has a MountedSkirmisher option", "index " + at);
            if (at < 0)
            {
                yield break;
            }

            foreach (ScenarioStep step in ctx.Screenshot("skirmisher-role-grid"))
            {
                yield return step;
            }

            ButtonWidget button = grid.GetChild(at) as ButtonWidget;
            bool usable = button != null && button.IsRecursivelyVisible() && button.IsEnabled && button.Size.X > 0f && button.Size.Y > 0f;
            ctx.Check("ui.mounted-button.usable", usable, "the button exists, is visible, enabled and sized",
                button == null ? "missing" : "visible " + button.IsRecursivelyVisible() + ", enabled " + button.IsEnabled + ", size " + button.Size.X + "x" + button.Size.Y);
            if (!usable)
            {
                yield break;
            }

            UiClickResult click = UiClick.Click(button);
            yield return ScenarioStep.Ticks(3);
            ctx.Check("ui.mounted-button.hit", click.PointInsideTarget && click.HitTarget && click.Clicked,
                "a real click hits the MountedSkirmisher button itself", click.Describe() + " (button " + UiClick.Describe(button) + ")");
            CompanionProfile profile = behavior.GetProfile(hero);
            ctx.Check("ui.mounted-button.profile", profile.Archetype == CombatArchetype.MountedSkirmisher && profile.ArchetypeSource == ValueSource.ManualOverride,
                "the profile is MountedSkirmisher / ManualOverride", profile.Archetype + "/" + profile.ArchetypeSource);
            ctx.Check("ui.mounted-button.selected", button.IsSelected && vm.RoleOptions[at].IsSelected,
                "the button and its option show IsSelected", "button " + button.IsSelected + ", option " + vm.RoleOptions[at].IsSelected);

            vm.ExecuteBack();
            yield return ScenarioStep.Ticks(3);
            o.Vm.ExecuteClose();
            bool closed = false;
            foreach (ScenarioStep step in RosterWindowScenario.WaitClosed(r => closed = r))
            {
                yield return step;
            }

            ctx.Check("ui.closed", closed, "Close pops the roster screen", closed ? "popped" : "still " + ScreenManager.TopScreen);
        }

        private static void Pin(CompanionSuiteBehavior behavior, Hero hero, CombatArchetype archetype)
        {
            CompanionProfile profile = behavior.GetProfile(hero);
            profile.SetManualArchetype(archetype);
            behavior.SetProfile(hero, profile);
        }

        private static void CheckNoRanged(IScenarioContext ctx, string id, Hero hero)
        {
            var hits = new List<string>();
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                if (item != null && (item.Type == ItemObject.ItemTypeEnum.Bow || item.Type == ItemObject.ItemTypeEnum.Crossbow
                    || item.Type == ItemObject.ItemTypeEnum.Arrows || item.Type == ItemObject.ItemTypeEnum.Bolts))
                {
                    hits.Add(item.StringId);
                }
            }

            ctx.Check(id, hits.Count == 0, "no bow, crossbow, arrows or bolts in any slot", hits.Count == 0 ? "none" : string.Join(", ", hits));
        }

        private static List<ItemObject> WeaponSlotItems(Hero hero)
        {
            var items = new List<ItemObject>();
            for (int slot = (int)EquipmentIndex.WeaponItemBeginSlot; slot <= (int)EquipmentIndex.ExtraWeaponSlot; slot++)
            {
                ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                if (item != null)
                {
                    items.Add(item);
                }
            }

            return items;
        }

        private static string Describe(Hero hero)
        {
            var parts = new List<string>();
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                if (item != null)
                {
                    parts.Add((EquipmentIndex)slot + "=" + item.StringId);
                }
            }

            return parts.Count == 0 ? "(empty)" : string.Join(", ", parts);
        }

        /// <summary>Puts the weapons, horse and harness the hero wears back into the inventory and empties those slots.</summary>
        private static void ReturnGear(Hero hero, ItemRoster roster)
        {
            EquipmentIndex[] slots = { EquipmentIndex.Weapon0, EquipmentIndex.Weapon1, EquipmentIndex.Weapon2, EquipmentIndex.Weapon3,
                EquipmentIndex.Horse, EquipmentIndex.HorseHarness };
            foreach (EquipmentIndex slot in slots)
            {
                EquipmentElement element = hero.BattleEquipment.GetEquipmentFromSlot(slot);
                if (element.Item != null)
                {
                    roster.AddToCounts(element.Item, 1);
                    hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(slot, new EquipmentElement());
                }
            }
        }

        private static bool IsMelee(ItemObject item)
        {
            return item.Type == ItemObject.ItemTypeEnum.OneHandedWeapon || item.Type == ItemObject.ItemTypeEnum.TwoHandedWeapon
                || item.Type == ItemObject.ItemTypeEnum.Polearm;
        }

        private static ItemObject Item(string id)
        {
            return MBObjectManager.Instance.GetObject<ItemObject>(id);
        }

        private static IEnumerable<ItemObject> Items(IEnumerable<string> ids)
        {
            return ids.Select(Item);
        }

        private static int CountOf(ItemRoster roster, ItemObject item)
        {
            int total = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item == item)
                {
                    total += row.Amount;
                }
            }

            return total;
        }
    }
}
