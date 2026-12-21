using System;
using System.Collections.Generic;

namespace CompanionSuite.UI
{
    /// <summary>One skill as the game reports it: the id, the hero's value and focus points.</summary>
    public readonly struct SkillSheetSkillInput
    {
        public SkillSheetSkillInput(string id, int value, int focus, bool isExtra = false)
        {
            Id = id;
            Value = value;
            Focus = focus;
            IsExtra = isExtra;
        }

        /// <summary>
        /// A skill the base game does not have (added by a DLC such as War Sails). The game may list it under an attribute, but the
        /// sheet shows it in its own trailing row so every attribute row keeps exactly its base skills.
        /// </summary>
        public bool IsExtra { get; }

        public string Id { get; }

        public int Value { get; }

        public int Focus { get; }
    }

    /// <summary>One attribute with its value and its skills, in the game's order. A null id is the group of skills without an attribute.</summary>
    public sealed class SkillSheetAttributeInput
    {
        public SkillSheetAttributeInput(string id, int value, IReadOnlyList<SkillSheetSkillInput> skills)
        {
            Id = id;
            Value = value;
            Skills = skills ?? new SkillSheetSkillInput[0];
        }

        public string Id { get; }

        public int Value { get; }

        public IReadOnlyList<SkillSheetSkillInput> Skills { get; }
    }

    /// <summary>One skill row of the sheet; <see cref="Highlight"/> marks the skills behind the role suggestion.</summary>
    public sealed class SkillSheetSkill
    {
        public SkillSheetSkill(string id, int value, int focus, bool highlight)
        {
            Id = id;
            Value = value;
            Focus = focus;
            Highlight = highlight;
        }

        public string Id { get; }

        public int Value { get; }

        public int Focus { get; }

        public bool Highlight { get; }
    }

    /// <summary>One attribute row of the sheet with its skills.</summary>
    public sealed class SkillSheetGroup
    {
        public SkillSheetGroup(string attributeId, int attributeValue, IReadOnlyList<SkillSheetSkill> skills)
        {
            AttributeId = attributeId;
            AttributeValue = attributeValue;
            Skills = skills;
        }

        /// <summary>Null for the group of skills that belong to no attribute (the game's extra skills, e.g. the naval ones).</summary>
        public string AttributeId { get; }

        public int AttributeValue { get; }

        public IReadOnlyList<SkillSheetSkill> Skills { get; }
    }

    /// <summary>
    /// Engine-free grouping for the skills overview: keeps the game's attribute and skill order, never drops a skill
    /// (so skills added by a DLC appear on their own) and flags the skills that drive the role suggestion.
    /// </summary>
    public static class SkillSheetBuilder
    {
        /// <summary>Most tiles of the attribute-less extra rows (56 + 3 * 128 px fits the 450 px column).</summary>
        public const int MaxExtraPerRow = 3;

        /// <param name="attributes">Attribute groups in the game's order, incl. the attribute-less group last when it has skills.</param>
        /// <param name="driverSkillId">The suggestion's deciding skill, or null.</param>
        /// <param name="developmentSkillIds">The development skills of the current and the suggested role.</param>
        public static IReadOnlyList<SkillSheetGroup> Build(
            IEnumerable<SkillSheetAttributeInput> attributes,
            string driverSkillId,
            IEnumerable<string> developmentSkillIds)
        {
            var highlighted = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(driverSkillId))
            {
                highlighted.Add(driverSkillId);
            }

            if (developmentSkillIds != null)
            {
                foreach (string id in developmentSkillIds)
                {
                    if (!string.IsNullOrEmpty(id))
                    {
                        highlighted.Add(id);
                    }
                }
            }

            var groups = new List<SkillSheetGroup>();
            var extras = new List<SkillSheetSkill>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (attributes == null)
            {
                return groups;
            }

            foreach (SkillSheetAttributeInput attribute in attributes)
            {
                var skills = new List<SkillSheetSkill>();
                foreach (SkillSheetSkillInput skill in attribute.Skills)
                {
                    // A skill listed under two attributes is shown once, under the first.
                    if (skill.Id == null || !seen.Add(skill.Id))
                    {
                        continue;
                    }

                    var entry = new SkillSheetSkill(skill.Id, skill.Value, skill.Focus, highlighted.Contains(skill.Id));
                    if (skill.IsExtra || attribute.Id == null)
                    {
                        extras.Add(entry);
                    }
                    else
                    {
                        skills.Add(entry);
                    }
                }

                if (skills.Count > 0)
                {
                    groups.Add(new SkillSheetGroup(attribute.Id, attribute.Value, skills));
                }
            }

            // Trailing rows without an attribute for everything extra (absent when no DLC adds skills), at most MaxExtraPerRow
            // tiles each so a mod with many skills wraps instead of overflowing the column; every row carries the same extra tag.
            for (int start = 0; start < extras.Count; start += MaxExtraPerRow)
            {
                groups.Add(new SkillSheetGroup(null, 0, extras.GetRange(start, Math.Min(MaxExtraPerRow, extras.Count - start))));
            }

            return groups;
        }
    }
}
