using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// T-0686: empty battle slots are filled from the party inventory. A hired companion (Equip Auto, role Infantry) wears
    /// a sword in Weapon0 and a body armor; Head, Gloves and Weapon1 (the shield slot) are empty, and the inventory holds a
    /// cap, gloves and a shield. Leg and Cape stay empty with nothing fitting in the inventory. Equip now runs once; the
    /// three emptied slots must be filled, no item may be lost or duplicated, no weapon id may sit in two weapon slots,
    /// the civilian set must not change, and the proof log must give a reason for the Leg slot. Phase 2: two better one-handers in the
    /// inventory replace the worn weaker one (the old one returns to the inventory) instead of it staying as the kit's backup.
    /// Phase 3: after a role change from Archer to Infantry the bow and arrows return to the inventory and the Infantry kit is worn;
    /// the bow is player-forged during that pass and must not be sold (T-0687 rule). The companion and the
    /// added items are removed at the end; the parked party gear is put back. No screenshot (the CS suite is at the cap).
    /// </summary>
    public sealed class EmptySlotsScenario : IScenario
    {
        // Ids verified in SandBoxCore/ModuleData/items (head_armors.xml, arm_armors.xml, shields.xml, weapons.xml, body_armors.xml)
        // and re-checked at runtime (existence and ItemTypeEnum).
        private const string SwordId = "empire_sword_1_t2";
        private const string BodyId = "padded_leather_shirt";
        private const string CapId = "arming_cap";
        private const string GlovesId = "leather_gloves";
        private const string ShieldId = "leather_round_shield";
        // Phase 2: a clearly better one-hander (Fine Steel Spatha, tier 4, crafted in weapons.xml) than SwordId (tier 2).
        private const string BetterSwordId = "empire_sword_4_t4";
        // Phase 2: a second better one-hander (Thamaskene Steel Spathion, tier 5, crafted in weapons.xml), so SwordId is not the backup.
        private const string BestSwordId = "empire_sword_6_t5";
        // Phase 3: the Archer kit worn before a role change to Infantry (ids as in SkirmisherEquipScenario, weapons.xml).
        private const string BowId = "hunting_bow";
        private const string ArrowsId = "default_arrows";

        public string Id => "companion.empty-slots";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            string[] ids = { SwordId, BodyId, CapId, GlovesId, ShieldId, BetterSwordId, BestSwordId, BowId, ArrowsId };
            string missing = string.Join(", ", ids.Where(id => Item(id) == null));
            ctx.Check("setup.items", missing.Length == 0, "all " + ids.Length + " item ids exist", missing.Length == 0 ? "ok" : "missing: " + missing);
            if (missing.Length > 0)
            {
                yield break;
            }

            bool typesOk = Item(SwordId).Type == ItemObject.ItemTypeEnum.OneHandedWeapon && Item(BodyId).Type == ItemObject.ItemTypeEnum.BodyArmor
                && Item(CapId).Type == ItemObject.ItemTypeEnum.HeadArmor && Item(GlovesId).Type == ItemObject.ItemTypeEnum.HandArmor
                && Item(ShieldId).Type == ItemObject.ItemTypeEnum.Shield && Item(BetterSwordId).Type == ItemObject.ItemTypeEnum.OneHandedWeapon
                && Item(BetterSwordId).Value > Item(SwordId).Value
                && Item(BestSwordId).Type == ItemObject.ItemTypeEnum.OneHandedWeapon && Item(BestSwordId).Value > Item(SwordId).Value
                && Item(BowId).Type == ItemObject.ItemTypeEnum.Bow && Item(ArrowsId).Type == ItemObject.ItemTypeEnum.Arrows;
            ctx.Check("setup.item-types", typesOk, "sword/body/cap/gloves/shield/better-sword ids have the expected ItemTypeEnum and the better sword is worth more",
                string.Join(", ", ids.Select(id => id + "=" + Item(id).Type + "/" + Item(id).Value)));
            if (!typesOk)
            {
                yield break;
            }

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            List<KeyValuePair<EquipmentElement, int>> parkedGear = null;
            Hero hero = null;
            var given = new List<ItemObject>();
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            try
            {
                parkedGear = CompanionFixture.ParkGear(roster);
                ctx.Log("setup: parked gear " + CompanionFixture.DescribeParked(parkedGear));
                hero = CompanionFixture.Hire(ctx, "ES");
                if (!CompanionFixture.CheckJoined(ctx, hero, "ES"))
                {
                    yield break;
                }

                CompanionProfile profile = behavior.GetProfile(hero);
                profile.EquipAutomation = AutomationLevel.Auto;
                profile.SetManualArchetype(CombatArchetype.Infantry);
                behavior.SetProfile(hero, profile);
                CompanionProfile pinned = behavior.GetProfile(hero);
                bool profileOk = pinned.EquipAutomation == AutomationLevel.Auto && pinned.Archetype == CombatArchetype.Infantry;
                ctx.Check("setup.profile", profileOk, "Equip Auto, role Infantry", pinned.EquipAutomation + "/" + pinned.Archetype);
                if (!profileOk)
                {
                    yield break;
                }

                // Worn: sword in Weapon0, body armor. Empty: Head, Gloves, Weapon1 (shield), Leg, Cape.
                CompanionFixture.ClearBattleEquipment(hero);
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon0, new EquipmentElement(Item(SwordId)));
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(Item(BodyId)));
                foreach (string id in new[] { CapId, GlovesId, ShieldId })
                {
                    roster.AddToCounts(Item(id), 1);
                    given.Add(Item(id));
                }

                yield return ScenarioStep.Ticks(1);

                string civilianBefore = Describe(hero.CivilianEquipment);
                Dictionary<string, int> totalBefore = Totals(roster, hero);
                int inventoryBefore = ItemCount(roster);
                ctx.Log("before: battle " + Describe(hero.BattleEquipment) + "; inventory items " + inventoryBefore);
                long logOffset = CompanionFixture.LogLength();

                int changed = SuiteServices.EquipService.EquipNow(hero);
                ctx.Log("EquipNow changed " + changed + ", battle " + Describe(hero.BattleEquipment));

                CheckFilled(ctx, "Head", hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Head).Item, CapId);
                CheckFilled(ctx, "Gloves", hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Gloves).Item, GlovesId);
                CheckFilled(ctx, "Weapon1", hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Weapon1).Item, ShieldId);

                int inventoryAfter = ItemCount(roster);
                Dictionary<string, int> totalAfter = Totals(roster, hero);
                bool conserved = totalBefore.Count == totalAfter.Count && totalBefore.All(p => totalAfter.TryGetValue(p.Key, out int n) && n == p.Value);
                ctx.Check("empty-slots.items-conserved", conserved && inventoryAfter == inventoryBefore - 3,
                    "inventory " + inventoryBefore + " -> " + (inventoryBefore - 3) + " (exactly the 3 equipped items) and inventory + worn totals per item unchanged",
                    "inventory " + inventoryBefore + " -> " + inventoryAfter + ", totals " + (conserved ? "unchanged" : "changed: " + string.Join(", ", Diff(totalBefore, totalAfter))));

                var weaponIds = new List<string>();
                for (int slot = (int)EquipmentIndex.WeaponItemBeginSlot; slot <= (int)EquipmentIndex.ExtraWeaponSlot; slot++)
                {
                    ItemObject w = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                    if (w != null)
                    {
                        weaponIds.Add(w.StringId);
                    }
                }

                ctx.Check("empty-slots.no-duplicate-weapon", weaponIds.Count == weaponIds.Distinct().Count(), "no weapon item id in two weapon slots",
                    weaponIds.Count == 0 ? "no weapons" : string.Join(", ", weaponIds));

                string civilianAfter = Describe(hero.CivilianEquipment);
                ctx.Check("empty-slots.civilian-untouched", civilianAfter == civilianBefore, "civilian set unchanged",
                    civilianAfter == civilianBefore ? "ok (" + civilianBefore + ")" : civilianBefore + " -> " + civilianAfter);

                // Leg and Cape stay empty with nothing fitting in the inventory: the proof log names the slot and the reason.
                string appended = CompanionFixture.ReadLogSince(logOffset);
                if (appended == null)
                {
                    ctx.Log("empty-slots.skip-reason NOT checked: no readable mod log file");
                }
                else
                {
                    bool leg = appended.Split('\n').Any(l => l.Contains("slot Leg stays empty: nothing in inventory fits Infantry"));
                    ctx.Check("empty-slots.skip-reason", leg, "log has 'slot Leg stays empty: nothing in inventory fits Infantry'",
                        leg ? "ok" : "not found in " + appended.Length + " appended chars");
                }

                // Phase 2: an upgrade replaces the worn weapon instead of sitting next to it. The Infantry kit keeps the
                // second-best one-hander as a backup (WeaponSelector.BuildMeleeLoadout), so two better one-handers are given:
                // the worn weak sword drops out of the kit and must be swapped out, not kept as the backup.
                CompanionFixture.ClearBattleEquipment(hero);
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon0, new EquipmentElement(Item(SwordId)));
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon1, new EquipmentElement(Item(ShieldId)));
                roster.AddToCounts(Item(BetterSwordId), 1);
                roster.AddToCounts(Item(BestSwordId), 1);
                given.Add(Item(BetterSwordId));
                given.Add(Item(BestSwordId));
                given.Add(Item(SwordId));
                yield return ScenarioStep.Ticks(1);

                Dictionary<string, int> upgradeBefore = Totals(roster, hero);
                ctx.Log("upgrade before: battle " + Describe(hero.BattleEquipment));
                int upgradeChanged = SuiteServices.EquipService.EquipNow(hero);
                ctx.Log("upgrade: EquipNow changed " + upgradeChanged + ", battle " + Describe(hero.BattleEquipment));

                List<string> upgraded = WeaponIds(hero);
                bool bWorn = upgraded.Contains(BetterSwordId) && upgraded.Contains(BestSwordId);
                bool aWorn = upgraded.Contains(SwordId);
                ctx.Check("empty-slots.upgrade-replaces", bWorn && !aWorn, BestSwordId + " and " + BetterSwordId + " worn and " + SwordId + " not worn anymore",
                    "weapon slots: " + (upgraded.Count == 0 ? "(none)" : string.Join(", ", upgraded)));
                Dictionary<string, int> upgradeAfter = Totals(roster, hero);
                bool upgradeConserved = upgradeBefore.Count == upgradeAfter.Count
                    && upgradeBefore.All(q => upgradeAfter.TryGetValue(q.Key, out int n) && n == q.Value);
                int aInInventory = CountOf(roster, Item(SwordId));
                ctx.Check("empty-slots.upgrade-returned", aInInventory == 1 && upgradeConserved,
                    SwordId + " back in the inventory (1) and item totals unchanged",
                    SwordId + " in inventory " + aInInventory + ", totals " + (upgradeConserved ? "unchanged" : "changed: " + string.Join(", ", Diff(upgradeBefore, upgradeAfter))));
                ctx.Check("empty-slots.upgrade-no-duplicate-weapon", upgraded.Count == upgraded.Distinct().Count(), "no weapon item id in two weapon slots",
                    upgraded.Count == 0 ? "no weapons" : string.Join(", ", upgraded));

                // Phase 3: role change Archer -> Infantry. The bow and arrows go back to the inventory, the Infantry kit is worn.
                CompanionFixture.ClearBattleEquipment(hero);
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon0, new EquipmentElement(Item(BowId)));
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon1, new EquipmentElement(Item(ArrowsId)));
                roster.AddToCounts(Item(SwordId), 1);
                roster.AddToCounts(Item(ShieldId), 1);
                given.Add(Item(SwordId));
                given.Add(Item(ShieldId));
                given.Add(Item(BowId));
                given.Add(Item(ArrowsId));
                CompanionProfile roleProfile = behavior.GetProfile(hero);
                roleProfile.SetManualArchetype(CombatArchetype.Infantry);
                behavior.SetProfile(hero, roleProfile);
                yield return ScenarioStep.Ticks(1);

                Dictionary<string, int> roleBefore = Totals(roster, hero);
                int bowBefore = CountOf(roster, Item(BowId));
                int arrowsBefore = CountOf(roster, Item(ArrowsId));
                int goldBefore = Hero.MainHero.Gold;
                ctx.Log("role change before: battle " + Describe(hero.BattleEquipment));

                // T-0687 rule on this path: the displaced bow is player-forged during the pass (flag set and reset in the same
                // tick, no yield), so it must land in the main party's inventory and never be sold.
                int roleChanged;
                CompanionFixture.SetCrafted(Item(BowId), true);
                try
                {
                    roleChanged = SuiteServices.EquipService.EquipNow(hero);
                }
                finally
                {
                    CompanionFixture.SetCrafted(Item(BowId), false);
                }

                int goldAfter = Hero.MainHero.Gold;
                ctx.Log("role change: EquipNow changed " + roleChanged + ", battle " + Describe(hero.BattleEquipment));

                List<string> roleWeapons = WeaponIds(hero);
                bool swordWorn = roleWeapons.Contains(SwordId);
                bool shieldWorn = roleWeapons.Contains(ShieldId);
                ctx.Check("empty-slots.role-change-kit", swordWorn && shieldWorn, SwordId + " and " + ShieldId + " worn",
                    "weapon slots: " + (roleWeapons.Count == 0 ? "(none)" : string.Join(", ", roleWeapons)));
                Dictionary<string, int> roleAfter = Totals(roster, hero);
                bool roleConserved = roleBefore.Count == roleAfter.Count
                    && roleBefore.All(q => roleAfter.TryGetValue(q.Key, out int n) && n == q.Value);
                int bowAfter = CountOf(roster, Item(BowId));
                int arrowsAfter = CountOf(roster, Item(ArrowsId));
                bool offHero = !roleWeapons.Contains(BowId) && !roleWeapons.Contains(ArrowsId);
                ctx.Check("empty-slots.role-change-returned", offHero && bowAfter == bowBefore + 1 && arrowsAfter == arrowsBefore + 1 && roleConserved,
                    "bow and arrows not worn, each +1 in the inventory, item totals (inventory + worn) unchanged",
                    "worn " + (offHero ? "no" : "yes") + ", bow " + bowBefore + "->" + bowAfter + ", arrows " + arrowsBefore + "->" + arrowsAfter
                    + ", totals " + (roleConserved ? "unchanged" : "changed: " + string.Join(", ", Diff(roleBefore, roleAfter))));
                ctx.Check("empty-slots.role-change-crafted-kept", !roleWeapons.Contains(BowId) && bowAfter == bowBefore + 1 && goldAfter == goldBefore,
                    "the player-forged bow is in the main party's inventory (+1) and not sold (player gold unchanged)",
                    "bow " + bowBefore + "->" + bowAfter + ", gold " + goldBefore + "->" + goldAfter);
                ctx.Check("empty-slots.role-change-no-duplicate", roleWeapons.Count == roleWeapons.Distinct().Count(), "no weapon item id in two weapon slots",
                    roleWeapons.Count == 0 ? "no weapons" : string.Join(", ", roleWeapons));
            }
            finally
            {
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
            if (hero != null)
            {
                bool gone = hero.Clan != Clan.PlayerClan && !behavior.ManagedHeroes().Contains(hero);
                ctx.Check("cleanup.companion-removed", gone, "the hired companion is no longer in the clan or managed", gone ? "ok" : "still there");
            }
        }

        private static void CheckFilled(IScenarioContext ctx, string slot, ItemObject worn, string expectedId)
        {
            ctx.Check("empty-slots.filled." + slot, worn != null && worn.StringId == expectedId, slot + " holds " + expectedId,
                worn == null ? "empty" : worn.StringId);
        }

        private static ItemObject Item(string id)
        {
            return MBObjectManager.Instance.GetObject<ItemObject>(id);
        }

        private static List<string> WeaponIds(Hero hero)
        {
            var list = new List<string>();
            for (int slot = (int)EquipmentIndex.WeaponItemBeginSlot; slot <= (int)EquipmentIndex.ExtraWeaponSlot; slot++)
            {
                ItemObject w = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                if (w != null)
                {
                    list.Add(w.StringId);
                }
            }

            return list;
        }

        private static string Describe(Equipment equipment)
        {
            var parts = new List<string>();
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                ItemObject item = equipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                if (item != null)
                {
                    parts.Add(slot + "=" + item.StringId);
                }
            }

            return parts.Count == 0 ? "(empty)" : string.Join(", ", parts);
        }

        /// <summary>Per item id: count in the party inventory plus count worn in the hero's battle equipment.</summary>
        private static Dictionary<string, int> Totals(ItemRoster roster, Hero hero)
        {
            var totals = new Dictionary<string, int>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0)
                {
                    string id = row.EquipmentElement.Item.StringId;
                    totals[id] = (totals.TryGetValue(id, out int n) ? n : 0) + row.Amount;
                }
            }

            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot).Item;
                if (item != null)
                {
                    totals[item.StringId] = (totals.TryGetValue(item.StringId, out int n) ? n : 0) + 1;
                }
            }

            return totals;
        }

        private static IEnumerable<string> Diff(Dictionary<string, int> before, Dictionary<string, int> after)
        {
            foreach (string id in before.Keys.Union(after.Keys))
            {
                int b = before.TryGetValue(id, out int x) ? x : 0;
                int a = after.TryGetValue(id, out int y) ? y : 0;
                if (a != b)
                {
                    yield return id + " " + b + "->" + a;
                }
            }
        }

        private static int ItemCount(ItemRoster roster)
        {
            int total = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null)
                {
                    total += row.Amount;
                }
            }

            return total;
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
