using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI
{
    /// <summary>Per-hero editor: combat role, equip-now, and development actions for one companion.</summary>
    public static class HeroScreen
    {
        // Identifier used for the "reset to automatic" option in the per-hero editor.
        private const string ResetToAutoId = "__reset_to_auto__";
        private const string EquipNowId = "__equip_now__";
        private const string ToggleAutoEquipId = "__toggle_auto_equip__";
        private const string DevelopNowId = "__develop_now__";
        private const string CycleDevelopmentId = "__cycle_development__";

        internal static void OpenRoleEditor(Hero hero)
        {
            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            if (behavior == null)
            {
                return;
            }

            CompanionProfile current = behavior.GetProfile(hero);
            bool autoEquip = current.EquipAutomation == AutomationLevel.Auto;

            var elements = new List<InquiryElement>
            {
                new InquiryElement(EquipNowId, "> Equip now from party inventory", null,
                    AutoEquipService.CanEquip(hero),
                    AutoEquipService.CanEquip(hero)
                        ? "Immediately fills this hero's battle equipment with the best usable gear in the party inventory."
                        : "This hero is not travelling with your party, so the party inventory cannot reach them."),
                new InquiryElement(ToggleAutoEquipId,
                    autoEquip ? "> Auto-equip: ON (turn off)" : "> Auto-equip: OFF (turn on)", null, true,
                    "When on, this hero is re-equipped automatically whenever you open the inventory screen."),
                new InquiryElement(DevelopNowId, "> Development: apply now", null,
                    Integration.DevelopmentService.CanDevelop(hero),
                    Integration.DevelopmentService.CanDevelop(hero)
                        ? DevelopmentHint(hero)
                        : "Your own hero is never developed by the suite - building your character is your call."),
                new InquiryElement(CycleDevelopmentId,
                    "> Auto-development: " + current.DevelopmentAutomation + " (change)", null,
                    Integration.DevelopmentService.CanDevelop(hero),
                    "Off - never touched. Suggest - proposals are written to the log only. Auto - points are "
                    + "spent automatically, which cannot be undone in a save."),
                new InquiryElement(ResetToAutoId, "Role: Automatic (use suggestion)", null, true,
                    SuggestionDisplay.Text(behavior.SuggestArchetype(hero))),
            };
            foreach (CombatArchetype archetype in AssignableArchetypes())
            {
                elements.Add(new InquiryElement(archetype, "Role: " + ArchetypeDisplay.Label(archetype), null, true, null));
            }

            var data = new MultiSelectionInquiryData(
                "Role: " + hero.Name,
                "Pick a combat role for this companion, or choose Automatic to follow the suggestion.",
                elements,
                true,
                1,
                1,
                "Set",
                "Back",
                selected => OnRoleChosen(hero, selected),
                _ =>
                {
                    SuiteLog.UiClick("role editor " + hero.Name, "Back");
                    RosterScreen.Open();
                });

            MBInformationManager.ShowMultiSelectionInquiry(data);
            SuiteLog.UiWindow("role editor " + hero.Name, true);
            SuiteLog.Trace("role editor " + hero.Name + ": role " + current.Archetype + "/" + current.ArchetypeSource
                + ", auto-equip " + current.EquipAutomation + ", development " + current.DevelopmentAutomation);
        }

        private static void OnRoleChosen(Hero hero, List<InquiryElement> selected)
        {
            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            if (behavior == null || selected == null || selected.Count == 0)
            {
                return;
            }

            CompanionProfile profile = behavior.GetProfile(hero);
            object identifier = selected[0].Identifier;
            SuiteLog.UiClick("role editor " + hero.Name, "-> " + identifier);
            if (identifier is CombatArchetype archetype)
            {
                CombatArchetype roleBefore = profile.Archetype;
                ValueSource sourceBefore = profile.ArchetypeSource;
                if (SetRoleThroughFunnel(hero, archetype, RoleMountTrigger.PlayerLegacy))
                {
                    SuiteLog.Line("player set " + hero.Name + " archetype to " + archetype
                        + " (was " + roleBefore + "/" + sourceBefore + ") - pinned as manual override");
                }

                RosterScreen.Open();
                return;
            }
            else if (Equals(identifier, EquipNowId))
            {
                EquipNow(hero);
                return;
            }
            else if (Equals(identifier, ToggleAutoEquipId))
            {
                profile.EquipAutomation = profile.EquipAutomation == AutomationLevel.Auto
                    ? AutomationLevel.Off
                    : AutomationLevel.Auto;
                SuiteLog.Line("player set auto-equip for " + hero.Name + " to " + profile.EquipAutomation);
            }
            else if (Equals(identifier, DevelopNowId))
            {
                DevelopNow(hero);
                return;
            }
            else if (Equals(identifier, CycleDevelopmentId))
            {
                profile.DevelopmentAutomation = NextLevel(profile.DevelopmentAutomation);
                SuiteLog.Line("player set auto-development for " + hero.Name
                    + " to " + profile.DevelopmentAutomation);
            }
            else
            {
                // Reset to automatic: drop the pin and re-apply the current suggestion immediately.
                CombatArchetype before = profile.Archetype;
                SetRoleThroughFunnel(hero, null, RoleMountTrigger.PlayerAutomatic);
                SuiteLog.UiResult("role editor " + hero.Name, "reset role to automatic", before + " -> " + behavior.GetProfile(hero).Archetype);
                RosterScreen.Open();
                return;
            }

            behavior.SetProfile(hero, profile);
            RosterScreen.Open();
        }

        /// <summary>Writes the role through the setup service, so the horse follows the role (T-0705). Null = Automatic.</summary>
        private static bool SetRoleThroughFunnel(Hero hero, CombatArchetype? archetype, RoleMountTrigger trigger)
        {
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            if (setup == null || !setup.SetArchetype(hero, archetype, trigger))
            {
                SuiteLog.UiResult("role editor " + hero.Name, "role", "not changed");
                return false;
            }

            return true;
        }

        /// <summary>Equip one hero on demand and report what changed, then return to the roster.</summary>
        private static void EquipNow(Hero hero)
        {
            int changed = SuiteServices.EquipService != null ? SuiteServices.EquipService.EquipNow(hero) : 0;
            string message = changed > 0
                ? hero.Name + ": updated " + changed + " equipment slots."
                : hero.Name + ": nothing better found in the party inventory.";
            SuiteLog.UiResult("hero " + hero.Name, "equip now", changed + " slot(s) changed");
            InformationManager.DisplayMessage(new InformationMessage(message, Colors.Green));
            RosterScreen.Open();
        }

        private static string DevelopmentHint(Hero hero)
        {
            if (SuiteServices.DevelopmentService == null)
            {
                return "Spends unspent focus and attribute points, and grants perks that are due.";
            }

            IReadOnlyList<string> preview = SuiteServices.DevelopmentService.Preview(hero);
            if (preview.Count == 0)
            {
                return "Nothing to do: no unspent points and no perks are due.";
            }

            return "Would apply: " + string.Join(" | ", new List<string>(preview).ToArray());
        }

        /// <summary>
        /// Applies development after an explicit confirmation. Spent points and granted perks cannot
        /// be reverted in a save, so the player sees exactly what will happen before it happens.
        /// </summary>
        private static void DevelopNow(Hero hero)
        {
            if (SuiteServices.DevelopmentService == null)
            {
                return;
            }

            IReadOnlyList<string> preview = SuiteServices.DevelopmentService.Preview(hero);
            if (preview.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "Companion Suite: nothing to develop for " + hero.Name + ".", Colors.Gray));
                OpenRoleEditor(hero);
                return;
            }

            var lines = new List<string> { "This cannot be undone in a save:", string.Empty };
            foreach (string line in preview)
            {
                lines.Add("  - " + line);
            }

            InformationManager.ShowInquiry(new InquiryData(
                "Develop " + hero.Name + "?",
                string.Join("\n", lines.ToArray()),
                true,
                true,
                "Apply",
                "Cancel",
                () =>
                {
                    SuiteLog.UiClick("develop " + hero.Name, "Apply");
                    int changed = SuiteServices.DevelopmentService.DevelopNow(hero);
                    SuiteLog.UiResult("develop " + hero.Name, "develop now", changed + " change(s)");
                    InformationManager.DisplayMessage(new InformationMessage(
                        "Companion Suite: " + changed + " development change(s) for " + hero.Name + ".",
                        Colors.Green));
                    OpenRoleEditor(hero);
                },
                () =>
                {
                    SuiteLog.UiClick("develop " + hero.Name, "Cancel");
                    OpenRoleEditor(hero);
                }));
        }

        /// <summary>Off -> Suggest -> Auto -> Off. Suggest is the safe middle for irreversible changes.</summary>
        private static AutomationLevel NextLevel(AutomationLevel level)
        {
            switch (level)
            {
                case AutomationLevel.Off: return AutomationLevel.Suggest;
                case AutomationLevel.Suggest: return AutomationLevel.Auto;
                default: return AutomationLevel.Off;
            }
        }

        private static IEnumerable<CombatArchetype> AssignableArchetypes()
        {
            yield return CombatArchetype.Infantry;
            yield return CombatArchetype.Bow;
            yield return CombatArchetype.Crossbow;
            yield return CombatArchetype.Cavalry;
            yield return CombatArchetype.HorseArcher;
            yield return CombatArchetype.Skirmisher;
            yield return CombatArchetype.MountedSkirmisher;
        }
    }
}
