using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Development;
using CompanionSuite.Diagnostics;
using CompanionSuite.Suitability;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>One skill tile of the skills overview (the vanilla character screen's skill card, scaled down): name, icon, value, focus pips, perk badge, tooltip.</summary>
    public sealed class SkillTileVM : ViewModel
    {
        public SkillTileVM(string skillId, string name, int level, int focus, bool highlight, int openPerks, TextObject tooltip)
        {
            SkillId = skillId;
            NameText = name;
            Level = level;
            CurrentFocusLevel = focus;
            IsHighlighted = highlight;
            OpenPerks = openPerks;
            Hint = new HintViewModel(tooltip);
        }

        /// <summary>The vanilla SkillIconVisualWidget resolves the icon from this id (the game's skill StringId, as in the character screen).</summary>
        [DataSourceProperty] public string SkillId { get; }

        [DataSourceProperty] public string NameText { get; }

        [DataSourceProperty] public int Level { get; }

        /// <summary>Focus points 0..5; SkillPointsContainerListPanel lights that many pips.</summary>
        [DataSourceProperty] public int CurrentFocusLevel { get; }

        /// <summary>The skill carries the role suggestion (deciding skill or development skill of the role).</summary>
        [DataSourceProperty] public bool IsHighlighted { get; }

        /// <summary>Perks the hero could pick now (vanilla's badge on the skill card).</summary>
        [DataSourceProperty] public int OpenPerks { get; }

        [DataSourceProperty] public bool HasOpenPerks { get { return OpenPerks > 0; } }

        [DataSourceProperty] public HintViewModel Hint { get; }
    }

    /// <summary>One attribute row: the attribute card at the left (short name and value) and its skill tiles.</summary>
    public sealed class SkillRowVM : ViewModel
    {
        public SkillRowVM(string attributeName, int attributeValue, bool hasValue, MBBindingList<SkillTileVM> skills)
        {
            AttributeName = attributeName;
            AttributeValue = attributeValue;
            HasValue = hasValue;
            Skills = skills;
        }

        [DataSourceProperty] public string AttributeName { get; }

        [DataSourceProperty] public int AttributeValue { get; }

        /// <summary>False for the extra row (skills without an attribute): the card shows only its tag, no value.</summary>
        [DataSourceProperty] public bool HasValue { get; }

        [DataSourceProperty] public MBBindingList<SkillTileVM> Skills { get; }

        public override void OnFinalize()
        {
            base.OnFinalize();
            foreach (SkillTileVM tile in Skills)
            {
                tile.OnFinalize();
            }
        }
    }

    /// <summary>Reads a hero's attributes and skills from the game into the rows of the skills overview.</summary>
    public static class SkillSheetReader
    {
        // Skill ids whose failure was already logged (strings only), so a broken skill does not flood the log on every Rebuild.
        private static readonly HashSet<string> LoggedSkillFailures = new HashSet<string>(StringComparer.Ordinal);

        private static void LogOnce(string skillId, string context, Exception ex)
        {
            if (LoggedSkillFailures.Add(context + ":" + skillId))
            {
                SuiteLog.Error(context + " " + skillId, ex);
            }
        }

        public static List<SkillRowVM> Read(Hero hero, ArchetypeSuggestion suggestion, CombatArchetype current)
        {
            var rows = new List<SkillRowVM>();
            if (hero == null)
            {
                return rows;
            }

            try
            {
                // Both lists come from the game's object manager, so skills and attributes added by a DLC appear without a change here.
                MBReadOnlyList<SkillObject> allSkills = MBObjectManager.Instance.GetObjectTypeList<SkillObject>();
                var objects = new Dictionary<string, SkillObject>(StringComparer.Ordinal);
                var inputs = new List<SkillSheetAttributeInput>();
                var names = new Dictionary<SkillSheetAttributeInput, CharacterAttribute>();
                var attributed = new HashSet<SkillObject>();
                // The base game's skills; everything else (War Sails) is shown in its own row, even if the game lists it under an attribute.
                HashSet<SkillObject> baseSkills = BaseSkills();

                foreach (CharacterAttribute attribute in MBObjectManager.Instance.GetObjectTypeList<CharacterAttribute>())
                {
                    var skills = new List<SkillSheetSkillInput>();
                    foreach (SkillObject skill in allSkills)
                    {
                        if (skill.Attributes == null || Array.IndexOf(skill.Attributes, attribute) < 0)
                        {
                            continue;
                        }

                        attributed.Add(skill);
                        objects[skill.StringId] = skill;
                        skills.Add(Input(hero, skill, !baseSkills.Contains(skill)));
                    }

                    var input = new SkillSheetAttributeInput(attribute.StringId, hero.GetAttributeValue(attribute), skills);
                    inputs.Add(input);
                    names[input] = attribute;
                }

                // Skills that belong to no attribute (the naval skills of War Sails): one extra row, built from the game's own list.
                var extra = new List<SkillSheetSkillInput>();
                foreach (SkillObject skill in allSkills)
                {
                    if (!attributed.Contains(skill))
                    {
                        objects[skill.StringId] = skill;
                        extra.Add(Input(hero, skill, true));
                    }
                }

                var extraInput = new SkillSheetAttributeInput(null, 0, extra);
                inputs.Add(extraInput);

                var development = new List<string>();
                development.AddRange(ArchetypeSkills.For(current));
                development.AddRange(ArchetypeSkills.For(suggestion.Archetype));

                foreach (SkillSheetGroup group in SkillSheetBuilder.Build(inputs, suggestion.SkillId, development))
                {
                    var tiles = new MBBindingList<SkillTileVM>();
                    foreach (SkillSheetSkill entry in group.Skills)
                    {
                        tiles.Add(Tile(hero, objects[entry.Id], entry));
                    }

                    CharacterAttribute attribute = null;
                    if (group.AttributeId != null)
                    {
                        attribute = inputs.Where(i => i.Id == group.AttributeId).Select(i => names[i]).FirstOrDefault();
                    }

                    // The extra row (War Sails) has no attribute: vanilla shows no card there, so the card carries our own short tag instead.
                    rows.Add(new SkillRowVM(attribute != null ? attribute.Abbreviation.ToString() : new TextObject("{=CMS_Skill_ExtraTag}SEA").ToString(),
                        group.AttributeValue, attribute != null, tiles));
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("hero detail skill sheet", ex);
            }

            return rows;
        }

        /// <summary>The skills of vanilla's DefaultSkills (read from its static properties, so no skill id is hard-coded here).</summary>
        private static HashSet<SkillObject> BaseSkills()
        {
            var result = new HashSet<SkillObject>();
            foreach (System.Reflection.PropertyInfo property in typeof(DefaultSkills).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (property.PropertyType == typeof(SkillObject) && property.GetValue(null, null) is SkillObject skill)
                {
                    result.Add(skill);
                }
            }

            return result;
        }

        private static SkillSheetSkillInput Input(Hero hero, SkillObject skill, bool isExtra)
        {
            HeroDeveloper developer = hero.HeroDeveloper;
            return new SkillSheetSkillInput(skill.StringId, hero.GetSkillValue(skill), developer != null ? developer.GetFocus(skill) : 0, isExtra);
        }

        private static SkillTileVM Tile(Hero hero, SkillObject skill, SkillSheetSkill entry)
        {
            return new SkillTileVM(skill.StringId, skill.Name?.ToString() ?? skill.StringId, entry.Value, entry.Focus,
                entry.Highlight, OpenPerks(hero, skill), Tooltip(hero, skill, entry));
        }

        /// <summary>Perks of this skill whose level is reached and that are not picked yet; of an alternative pair only while neither is picked.</summary>
        private static int OpenPerks(Hero hero, SkillObject skill)
        {
            int value = hero.GetSkillValue(skill);
            int count = 0;
            foreach (PerkObject perk in PerkObject.All)
            {
                if (perk.Skill != skill || value < perk.RequiredSkillValue || hero.GetPerkValue(perk))
                {
                    continue;
                }

                if (perk.AlternativePerk != null && hero.GetPerkValue(perk.AlternativePerk))
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        /// <summary>Description, learning rate, xp to the next level and the effect lines, from the same game calls as the vanilla character screen.</summary>
        private static TextObject Tooltip(Hero hero, SkillObject skill, SkillSheetSkill entry)
        {
            var lines = new List<string>();
            string description = skill.Description?.ToString();
            if (!string.IsNullOrEmpty(description))
            {
                lines.Add(description);
            }

            var model = Campaign.Current?.Models?.CharacterDevelopmentModel;
            if (model != null)
            {
                float rate = model.CalculateLearningRate(hero.CharacterAttributes, entry.Focus, entry.Value, skill).ResultNumber;
                lines.Add(new TextObject("{=CMS_Skill_LearningRate}Learning rate: x{RATE}")
                    .SetTextVariable("RATE", rate.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture)).ToString());

                int have = hero.HeroDeveloper != null ? hero.HeroDeveloper.GetSkillXpProgress(skill) : 0;
                int need = model.GetXpRequiredForSkillLevel(entry.Value + 1) - model.GetXpRequiredForSkillLevel(entry.Value);
                lines.Add(new TextObject("{=CMS_Skill_Xp}{HAVE} / {NEED} xp to the next level")
                    .SetTextVariable("HAVE", have).SetTextVariable("NEED", need).ToString());
            }

            foreach (SkillEffect effect in SkillEffect.All)
            {
                if (effect.EffectedSkill == skill)
                {
                    try
                    {
                        lines.Add("- " + CampaignUIHelper.GetSkillEffectText(effect, entry.Value));
                    }
                    catch (Exception ex)
                    {
                        // One throwing (mod) effect must not empty the sheet: the tile shows without that effect line.
                        LogOnce(skill.StringId, "skill effect text", ex);
                    }
                }
            }

            if (entry.Highlight)
            {
                lines.Add(new TextObject("{=CMS_Skill_RoleSkill}Counts for the combat role suggestion.").ToString());
            }

            return new TextObject("{=!}" + string.Join("\n", lines.ToArray()));
        }
    }
}
