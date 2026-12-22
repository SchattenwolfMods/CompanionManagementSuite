using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// CS-1: EquipNow swaps a worn body armor for a better one from the party inventory. Exactly one
    /// slot changes, the better piece leaves the inventory, the displaced piece enters it and no other
    /// inventory row moves.
    /// </summary>
    public sealed class EquipNowScenario : IScenario
    {
        private const string WornItemId = "padded_leather_shirt";
        private const string BetterItemId = "lamellar_with_scale_skirt";

        public string Id => "companion.equip-now";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            ItemObject worn = MBObjectManager.Instance.GetObject<ItemObject>(WornItemId);
            ItemObject better = MBObjectManager.Instance.GetObject<ItemObject>(BetterItemId);
            bool itemsExist = worn != null && better != null;
            ctx.Check("setup.items", itemsExist, WornItemId + " and " + BetterItemId + " exist",
                itemsExist ? "ok" : "item not found");
            if (!itemsExist)
            {
                yield break;
            }

            // The mod ranks armor by Effectiveness (fact 9 of the S7 plan was an assumption).
            bool betterRanksHigher = better.Effectiveness > worn.Effectiveness;
            ctx.Check("setup.effectiveness", betterRanksHigher,
                BetterItemId + " Effectiveness > " + WornItemId,
                better.Effectiveness + " vs " + worn.Effectiveness);
            if (!betterRanksHigher)
            {
                yield break;
            }

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            int gearRows = CountGearRows(roster);
            int wornInStock = CountOf(roster, worn);
            bool cleanInventory = gearRows == 0 && wornInStock == 0;
            ctx.Check("setup.clean-inventory", cleanInventory,
                "no armor, weapon or mount rows and 0 x " + WornItemId,
                gearRows + " gear row(s), " + wornInStock + " x " + WornItemId);
            if (!cleanInventory)
            {
                yield break;
            }

            Hero hero = CompanionFixture.Hire(ctx, "E");
            if (!CompanionFixture.CheckJoined(ctx, hero, "E"))
            {
                yield break;
            }

            CompanionFixture.ClearBattleEquipment(hero);
            hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(worn));
            roster.AddToCounts(better, 1);

            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            CompanionProfile profile = behavior.GetProfile(hero);
            profile.SetManualArchetype(CombatArchetype.Infantry);
            behavior.SetProfile(hero, profile);

            yield return ScenarioStep.Ticks(1);

            Dictionary<string, int> before = Snapshot(roster);

            int changed = SuiteServices.EquipService.EquipNow(hero);

            Dictionary<string, int> after = Snapshot(roster);
            string wornKey = Key(new EquipmentElement(worn));
            string betterKey = Key(new EquipmentElement(better));

            ctx.Check("equip.changed", changed == 1, "1", changed.ToString());

            ItemObject bodyItem = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;
            string bodyId = bodyItem != null ? bodyItem.StringId : "(empty)";
            ctx.Check("equip.body", bodyId == BetterItemId, BetterItemId, bodyId);

            ctx.Check("inventory.better", Get(before, betterKey) == 1 && Get(after, betterKey) == 0,
                BetterItemId + " 1 -> 0", Get(before, betterKey) + " -> " + Get(after, betterKey));
            ctx.Check("inventory.worn", Get(before, wornKey) == 0 && Get(after, wornKey) == 1,
                WornItemId + " 0 -> 1", Get(before, wornKey) + " -> " + Get(after, wornKey));

            List<string> otherChanges = before.Keys.Union(after.Keys)
                .Where(key => key != wornKey && key != betterKey && Get(before, key) != Get(after, key))
                .ToList();
            ctx.Check("inventory.others-unchanged", otherChanges.Count == 0,
                "no other row changes",
                otherChanges.Count == 0 ? "none" : string.Join(", ", otherChanges));

            CheckLoadout(ctx, behavior, hero, roster);
        }

        /// <summary>
        /// G3: with "Two-handed" and "Light" armor, Equip now wears the two-hander and the light body piece, hands the shield
        /// back, keeps every item (including a modified one) and changes nothing when repeated. The preference is reset.
        /// </summary>
        private static void CheckLoadout(IScenarioContext ctx, CompanionSuiteBehavior behavior, Hero hero, ItemRoster roster)
        {
            ItemObject sword = MBObjectManager.Instance.GetObject<ItemObject>("empire_sword_1_t2");
            ItemObject shield = MBObjectManager.Instance.GetObject<ItemObject>("leather_round_shield");
            ItemObject axe = MBObjectManager.Instance.GetObject<ItemObject>("battania_2haxe_1_t2");
            ItemModifier modifier = sword?.ItemComponent?.ItemModifierGroup?.ItemModifiers.FirstOrDefault();
            bool ready = sword != null && shield != null && axe != null && modifier != null;
            ctx.Check("loadout.items", ready, "sword, shield, two-handed axe and a sword modifier exist", ready ? "ok" : "missing");
            if (!ready)
            {
                return;
            }

            CompanionFixture.SetSkill(hero, DefaultSkills.OneHanded, 150);
            CompanionFixture.SetSkill(hero, DefaultSkills.TwoHanded, 150);
            hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon0, new EquipmentElement(sword, modifier));
            hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon1, new EquipmentElement(shield));
            roster.AddToCounts(axe, 1);
            CompanionProfile profile = behavior.GetProfile(hero);
            profile.Loadout = new LoadoutPreference(MeleeStyle.TwoHanded, PolearmPreference.Auto, ArmorWeight.Light);
            behavior.SetProfile(hero, profile);
            try
            {
                Dictionary<string, int> total = Owned(hero, roster);
                long logStart = CompanionFixture.LogLength();
                int changed = SuiteServices.EquipService.EquipNow(hero);
                List<string> worn = WornIds(hero);
                ctx.Check("loadout.two-hander", changed > 0 && worn.Contains(axe.StringId), axe.StringId + " worn", string.Join(", ", worn));
                ctx.Check("loadout.no-shield", !worn.Contains(shield.StringId) && Get(Snapshot(roster), Key(new EquipmentElement(shield))) == 1,
                    "the shield is back in the inventory", string.Join(", ", worn));
                ctx.Check("loadout.light-body", worn.Contains(WornItemId), "the light " + WornItemId + " replaces the heavy body piece",
                    string.Join(", ", worn));
                Dictionary<string, int> after = Owned(hero, roster);
                bool conserved = total.Count == after.Count && total.All(row => Get(after, row.Key) == row.Value);
                ctx.Check("loadout.conserved", conserved, "worn plus inventory counts unchanged, modifier included",
                    string.Join(", ", after.Select(row => row.Key + "x" + row.Value)));
                int again = SuiteServices.EquipService.EquipNow(hero);
                ctx.Check("loadout.stable", again == 0, "a second Equip now changes nothing", again.ToString());
                string log = CompanionFixture.ReadLogSince(logStart) ?? string.Empty;
                ctx.Check("loadout.logged", log.Contains("loadout " + hero.Name + ": melee=TwoHanded"), "the proof log names the preference",
                    log.Length == 0 ? "log empty or unreadable" : "line missing");
            }
            finally
            {
                CompanionProfile reset = behavior.GetProfile(hero);
                reset.Loadout = LoadoutPreference.Default;
                behavior.SetProfile(hero, reset);
            }
        }

        private static List<string> WornIds(Hero hero)
        {
            var ids = new List<string>();
            for (EquipmentIndex slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot(slot).Item;
                if (item != null)
                {
                    ids.Add(item.StringId);
                }
            }

            return ids;
        }

        /// <summary>Inventory rows plus worn pieces, by item and modifier.</summary>
        private static Dictionary<string, int> Owned(Hero hero, ItemRoster roster)
        {
            Dictionary<string, int> rows = Snapshot(roster);
            for (EquipmentIndex slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                EquipmentElement element = hero.BattleEquipment.GetEquipmentFromSlot(slot);
                if (element.Item != null)
                {
                    rows[Key(element)] = Get(rows, Key(element)) + 1;
                }
            }

            return rows;
        }

        private static string Key(EquipmentElement element)
        {
            return element.Item.StringId + "|" + (element.ItemModifier != null ? element.ItemModifier.StringId : string.Empty);
        }

        private static Dictionary<string, int> Snapshot(ItemRoster roster)
        {
            var rows = new Dictionary<string, int>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0)
                {
                    rows[Key(row.EquipmentElement)] = row.Amount;
                }
            }

            return rows;
        }

        private static int Get(Dictionary<string, int> rows, string key)
        {
            return rows.TryGetValue(key, out int amount) ? amount : 0;
        }

        private static int CountGearRows(ItemRoster roster)
        {
            int rows = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemObject item = roster.GetElementCopyAtIndex(i).EquipmentElement.Item;
                if (item != null && ItemViewMapper.ToView(item).Category != ItemCategory.Other)
                {
                    rows++;
                }
            }

            return rows;
        }

        private static int CountOf(ItemRoster roster, ItemObject item)
        {
            return Get(Snapshot(roster), Key(new EquipmentElement(item)));
        }
    }
}
