using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>A named plan that can be stored across saves.</summary>
    public sealed class MusterPreset
    {
        /// <summary>Name used when the given name is null or whitespace-only.</summary>
        public const string DefaultName = "Unnamed";

        /// <summary>
        /// The name is stored in the form the preset file keeps (same rule as <see cref="MusterPresetFormat"/>):
        /// '|' and line breaks become a space, the name is trimmed, leading '#' characters become '_'. An empty
        /// result becomes <see cref="DefaultName"/>. So a name compares equal before and after a file round trip.
        /// </summary>
        public MusterPreset(string name, MusterPlan plan)
        {
            Name = Normalize(name);
            Plan = plan ?? new MusterPlan(string.Empty, null);
        }

        /// <summary>
        /// A composition-shares preset: size independent weights plus a culture. <see cref="Plan"/> carries the
        /// culture id and no targets. Same name rule as the per-troop constructor.
        /// </summary>
        public MusterPreset(string name, string cultureId, ClassShares shares)
            : this(name, new MusterPlan(cultureId, null))
        {
            Shares = shares ?? ClassShares.Empty;
        }

        public string Name { get; }

        /// <summary>Culture id and, for a per-troop preset, the targets.</summary>
        public MusterPlan Plan { get; }

        /// <summary>The class weights of a shares preset; null for a per-troop preset.</summary>
        public ClassShares Shares { get; }

        private static string Normalize(string name)
        {
            string clean = (name ?? string.Empty).Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (clean.Length == 0)
            {
                return DefaultName;
            }

            int hashes = 0;
            while (hashes < clean.Length && clean[hashes] == '#')
            {
                hashes++;
            }

            return new string('_', hashes) + clean.Substring(hashes);
        }
    }

    /// <summary>Outcome of parsing a preset file. Never throws; bad lines are counted.</summary>
    public sealed class MusterPresetParseResult
    {
        public MusterPresetParseResult(IReadOnlyList<MusterPreset> presets, int rejectedLines)
        {
            Presets = presets ?? new List<MusterPreset>();
            RejectedLines = rejectedLines;
        }

        public IReadOnlyList<MusterPreset> Presets { get; }

        /// <summary>Number of non-blank, non-comment lines that were malformed and skipped.</summary>
        public int RejectedLines { get; }
    }
}
