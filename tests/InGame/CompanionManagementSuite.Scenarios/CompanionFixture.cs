using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using CompanionSuite.Allowance;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;
using DailyEquipSummary = CompanionSuite.Equip.DailyEquipSummary;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// Shared setup for the companion scenarios: hires companions the way the vanilla hire dialog
    /// does and holds the setup checks every scenario starts with. The scenarios share one campaign,
    /// so each of them normalizes whatever it measures instead of relying on another one.
    /// </summary>
    internal static class CompanionFixture
    {
        /// <summary>
        /// The test campaign's clan has no income, so the mod's income basis is 0 and every percentage of it pays nothing.
        /// Sets the basis to one known weekly sample for a check that needs a positive one (the game's own finance state
        /// stays untouched). Returns the action that puts the previous samples back, or null when the mod's basis fields
        /// were not found.
        /// </summary>
        internal static Action SeedIncomeBasis(AllowanceService service, int weekly)
        {
            AllowanceBehavior behavior = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            object basis = typeof(AllowanceBehavior).GetField("_basis", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(behavior);
            var samples = typeof(IncomeBasis).GetField("_samples", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(basis) as Queue<int>;
            if (samples == null)
            {
                return null;
            }

            // Reading the basis first makes the mod seed it now, so it cannot seed over the value set here later.
            int unused = service.WeeklyIncomeBasis;
            int[] found = samples.ToArray();
            var income = (IncomeBasis)basis;
            income.Seed(weekly);
            return () =>
            {
                for (int i = 0; i < found.Length; i++)
                {
                    if (i == 0)
                    {
                        income.Seed(found[i]);
                    }
                    else
                    {
                        income.Add(found[i]);
                    }
                }
            };
        }

        /// <summary>
        /// Pops the roster window (a RosterState since T-0670) and a Muster window left on the state stack by a
        /// failed path, newest first; bounded so a broken stack never loops. Never throws: returns the error text of a
        /// failing PopState (null when all went well) so the callers' cleanup always continues.
        /// </summary>
        internal static string CloseRosterWindows()
        {
            try
            {
                for (int guard = 0; guard < 4 && Game.Current != null; guard++)
                {
                    GameState active = Game.Current.GameStateManager.ActiveState;
                    if (!(active is CompanionSuite.UI.Gauntlet.RosterState) && !(active is CompanionSuite.UI.Gauntlet.MusterState))
                    {
                        break;
                    }

                    Game.Current.GameStateManager.PopState(0);
                }

                return null;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        private const string TemplateId = "spc_wanderer_empire_0";
        private const string BirthCultureId = "empire";
        private const int AgeAboveComesOfAge = 10;

        /// <summary>
        /// Checks that the mod, the campaign and the fixture's assumptions are in place and that
        /// nothing can write a save. Returns false when a scenario cannot go on.
        /// </summary>
        public static bool CommonSetup(IScenarioContext ctx)
        {
            bool services = SuiteServices.EquipService != null
                && SuiteServices.RoleService != null
                && SuiteServices.DevelopmentService != null;
            ctx.Check("setup.services", services,
                "SuiteServices.EquipService, RoleService and DevelopmentService set", services ? "ok" : "at least one is null");

            bool behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>() != null;
            ctx.Check("setup.behavior", behavior, typeof(CompanionSuiteBehavior).FullName + " registered", behavior ? "ok" : "null");

            CharacterObject template = FindTemplate();
            Settlement town = FindBirthTown();
            bool hirable = template != null && town != null;
            ctx.Check("setup.template", hirable,
                TemplateId + " and a " + BirthCultureId + " town exist",
                (template == null ? "template missing" : "template ok") + ", " + (town == null ? "town missing" : "town ok"));

            int interval = Campaign.Current.SaveHandler.AutoSaveInterval;
            ctx.Check("setup.autosave-off", interval == -1, "AutoSaveInterval == -1", interval.ToString());

            return services && behavior && hirable && interval == -1;
        }

        /// <summary>
        /// Creates a companion from the fixed template in the first empire town (by StringId) and
        /// hires it into the main party, mirroring the vanilla wanderer spawn and hire dialog.
        /// </summary>
        public static Hero Hire(IScenarioContext ctx, string tag)
        {
            int age = Campaign.Current.Models.AgeModel.HeroComesOfAge + AgeAboveComesOfAge;
            Hero hero = HeroCreator.CreateSpecialHero(FindTemplate(), FindBirthTown(), null, null, age);
            hero.ChangeState(Hero.CharacterStates.Active);
            AddCompanionAction.Apply(Clan.PlayerClan, hero);
            AddHeroToPartyAction.Apply(hero, MobileParty.MainParty, false);
            ctx.Log("hired companion " + tag + " (" + hero.StringId + ")");
            return hero;
        }

        /// <summary>The hero travels with the main party and the suite manages it.</summary>
        public static bool CheckJoined(IScenarioContext ctx, Hero hero, string tag)
        {
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            bool inParty = hero.PartyBelongedTo == MobileParty.MainParty;
            bool managed = behavior.ManagedHeroes().Contains(hero);
            ctx.Check("setup.joined." + tag, inParty && managed,
                "PartyBelongedTo == MainParty and in ManagedHeroes", "inParty " + inParty + ", managed " + managed);
            return inParty && managed;
        }

        /// <summary>
        /// The StringIds of skills whose StringId differs from the localized name and that appear as a whole word in
        /// <paramref name="text"/> (a raw "OneHanded 96" instead of "One Handed 96"). Empty when the text is clean.
        /// </summary>
        public static string RawSkillIdsIn(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var found = new StringBuilder();
            foreach (SkillObject skill in Skills.All)
            {
                string id = skill.StringId;
                if (string.IsNullOrEmpty(id) || id == skill.Name.ToString())
                {
                    continue;
                }

                if (Regex.IsMatch(text, "(?<![A-Za-z0-9_])" + Regex.Escape(id) + "(?![A-Za-z0-9_])"))
                {
                    found.Append(found.Length > 0 ? ", " : string.Empty).Append(id);
                }
            }

            return found.ToString();
        }

        public static void SetSkill(Hero hero, SkillObject skill, int value)
        {
            hero.HeroDeveloper.SetInitialSkillLevel(skill, value);
        }

        public static void GivePoints(Hero hero, int focus, int attributes)
        {
            hero.HeroDeveloper.UnspentFocusPoints = focus;
            hero.HeroDeveloper.UnspentAttributePoints = attributes;
        }

        /// <summary>Empties every slot of the battle equipment (CreateSpecialHero picks gear at random).</summary>
        public static void ClearBattleEquipment(Hero hero)
        {
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent((EquipmentIndex)slot, new EquipmentElement());
            }
        }

        /// <summary>
        /// Marks an existing item as player-forged (vanilla <c>InitAsPlayerCraftedItem</c>) or resets the flag through the property's
        /// private setter. Callers set it and reset it in the same tick, with no yield in between, and register the reset as an undo step.
        /// </summary>
        public static void SetCrafted(ItemObject item, bool crafted)
        {
            if (crafted)
            {
                ItemObject target = item;
                ItemObject.InitAsPlayerCraftedItem(ref target);
                return;
            }

            typeof(ItemObject).GetProperty("IsCraftedByPlayer", BindingFlags.Instance | BindingFlags.Public)
                .GetSetMethod(true).Invoke(item, new object[] { false });
        }

        /// <summary>Number of mod log lines in <paramref name="log"/> that say the player-forged <paramref name="item"/> was kept for the player.</summary>
        public static int KeptCraftedLines(string log, ItemObject item)
        {
            string marker = "kept crafted item " + item.Name + ": player-forged";
            return log == null ? 0 : log.Split('\n').Count(l => l.Contains(marker));
        }

        /// <summary>Length of the mod log now, or 0 when it is not open.</summary>
        public static long LogLength()
        {
            string path = SuiteLog.LogPath;
            return path != null && File.Exists(path) ? new FileInfo(path).Length : 0;
        }

        /// <summary>
        /// Mod log text appended after <paramref name="offset"/>, or null when there is no log file or
        /// the offset lies beyond its end (the log was replaced, so nothing can be said about it).
        /// </summary>
        public static string ReadLogSince(long offset)
        {
            string path = SuiteLog.LogPath;
            if (path == null || !File.Exists(path))
            {
                return null;
            }

            // The game keeps the file open for writing, hence ReadWrite sharing.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (offset < 0 || offset > stream.Length)
                {
                    return null;
                }

                stream.Seek(offset, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        /// <summary>
        /// Puts <paramref name="replacement"/> in place of the behavior's daily equip summary and returns the one it
        /// replaced (null when the field is not found). The summary allows one chat line per game day, and all
        /// scenarios of a run share one game day, so a scenario that checks that line gets a fresh summary and puts
        /// the old one back in finally.
        /// </summary>
        public static DailyEquipSummary SwapDailySummary(CompanionSuiteBehavior behavior, DailyEquipSummary replacement)
        {
            FieldInfo field = typeof(CompanionSuiteBehavior).GetField("_dailySummary", BindingFlags.Instance | BindingFlags.NonPublic);
            if (behavior == null || field == null || replacement == null)
            {
                return null;
            }

            var previous = (DailyEquipSummary)field.GetValue(behavior);
            field.SetValue(behavior, replacement);
            return previous;
        }

        /// <summary>Number of rows in the roster that are gear (armor, weapon, mount, ...), i.e. not trade goods.</summary>
        public static int CountGearRows(ItemRoster roster)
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

        /// <summary>Removes every gear row from the roster and returns what was removed (put back with <see cref="UnparkGear"/>).</summary>
        public static List<KeyValuePair<EquipmentElement, int>> ParkGear(ItemRoster roster)
        {
            var parked = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && ItemViewMapper.ToView(row.EquipmentElement.Item).Category != ItemCategory.Other)
                {
                    parked.Add(new KeyValuePair<EquipmentElement, int>(row.EquipmentElement, row.Amount));
                }
            }

            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                roster.AddToCounts(entry.Key, -entry.Value);
            }

            return parked;
        }

        public static void UnparkGear(ItemRoster roster, List<KeyValuePair<EquipmentElement, int>> parked)
        {
            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                roster.AddToCounts(entry.Key, entry.Value);
            }
        }

        /// <summary>True when the roster holds exactly the parked gear rows again, each with its amount.</summary>
        public static bool ParkedRestored(ItemRoster roster, List<KeyValuePair<EquipmentElement, int>> parked)
        {
            if (CountGearRows(roster) != parked.Count)
            {
                return false;
            }

            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                int index = roster.FindIndexOfElement(entry.Key);
                if (index < 0 || roster.GetElementNumber(index) != entry.Value)
                {
                    return false;
                }
            }

            return true;
        }

        public static string DescribeParked(List<KeyValuePair<EquipmentElement, int>> parked)
        {
            return parked.Count == 0
                ? "none"
                : parked.Count + " row(s): " + string.Join(", ", parked.Select(p => p.Key.Item.StringId + " x" + p.Value));
        }

        private static CharacterObject FindTemplate()
        {
            return MBObjectManager.Instance.GetObject<CharacterObject>(TemplateId);
        }

        private static Settlement FindBirthTown()
        {
            return Settlement.All
                .Where(s => s.IsTown && s.Culture != null && s.Culture.StringId == BirthCultureId)
                .OrderBy(s => s.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
        }
    }
}
