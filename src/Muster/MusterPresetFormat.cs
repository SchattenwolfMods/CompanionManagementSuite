using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Text format for presets stored in the Bannerlord Configs folder (D13). Version 1: the file starts
    /// with the comment line <c># CompanionSuite muster presets v1</c>, then one preset per line:
    /// <c>name|cultureId|troopId=count;troopId=count</c>. Blank lines and lines starting with '#' are ignored.
    /// Troops are written in ordinal id order, presets in the given order. When serializing, name and culture
    /// are trimmed, '|' and line breaks become a space and leading '#' characters of the name become '_'
    /// (otherwise the line would read as a comment). Troop entries whose id is empty, has leading or trailing
    /// whitespace or contains ';', '=', '|' or a line break are skipped (precondition: such ids do not
    /// exist in the game; they cannot be represented). The troop part may be empty (empty plan).
    /// A composition-shares preset is a 4-field line with an empty third field:
    /// <c>name|cultureId||shares:Infantry=50;Ranged=30</c> (size independent weights, see
    /// <see cref="ClassSharesCodec"/>). Any other 4-field combination, or an undecodable or empty weight
    /// text, is rejected as a whole. A reader without shares support rejects the 4-field line (counted) and
    /// keeps it untouched when it rewrites other presets. The header stays v1.
    /// Parsing: lines split on CR and LF, a leading BOM is stripped, name/culture/ids/counts are trimmed.
    /// A line with wrong field count, empty name or culture, any entry that is not <c>id=positive-int</c>,
    /// or for which the known-troop predicate throws is rejected as a whole (counted, no exception).
    /// Entries whose id fails the predicate are dropped but the line is kept. A later preset with the same
    /// name (ordinal, case-sensitive) replaces the earlier one at the earlier position.
    /// </summary>
    public static class MusterPresetFormat
    {
        /// <summary>First line written by <see cref="Serialize"/>; a comment, so the v1 parser ignores it.</summary>
        public const string HeaderLine = "# CompanionSuite muster presets v1";

        /// <summary>Start of the fourth field of a shares preset line.</summary>
        public const string SharesPrefix = "shares:";

        public static string Serialize(IEnumerable<MusterPreset> presets)
        {
            if (presets == null) return string.Empty;
            var sb = new StringBuilder();
            sb.Append(HeaderLine).Append('\n');
            foreach (var preset in presets)
            {
                if (preset == null) continue;
                AppendLine(sb, preset);
            }
            return sb.ToString();
        }

        /// <summary>The single file line of a preset, without the header and without a line break.</summary>
        public static string SerializeLine(MusterPreset preset)
        {
            var sb = new StringBuilder();
            AppendLine(sb, preset);
            return sb.ToString().TrimEnd('\n');
        }

        /// <param name="text">File content; null/empty gives an empty result.</param>
        /// <param name="isKnownTroop">Optional filter; null accepts every id.</param>
        public static MusterPresetParseResult Parse(string text, Func<string, bool> isKnownTroop)
        {
            var presets = new List<MusterPreset>();
            if (string.IsNullOrEmpty(text)) return new MusterPresetParseResult(presets, 0);

            var indexByName = new Dictionary<string, int>(StringComparer.Ordinal);
            int rejected = 0;
            if (text[0] == '\uFEFF') text = text.Substring(1);
            foreach (var line in text.Split(new[] { '\r', '\n' }))
            {
                if (IsIgnorable(line)) continue;

                MusterPreset preset = ParseLine(line, isKnownTroop);
                if (preset == null)
                {
                    rejected++;
                    continue;
                }
                int index;
                if (indexByName.TryGetValue(preset.Name, out index))
                {
                    presets[index] = preset;
                }
                else
                {
                    indexByName[preset.Name] = presets.Count;
                    presets.Add(preset);
                }
            }
            return new MusterPresetParseResult(presets, rejected);
        }

        private static void AppendLine(StringBuilder sb, MusterPreset preset)
        {
            var name = Sanitize(preset.Name);
            if (name.Length == 0) name = MusterPreset.DefaultName;
            sb.Append(EscapeLeadingHash(name)).Append('|').Append(Sanitize(preset.Plan.CultureId)).Append('|');
            if (preset.Shares != null)
            {
                sb.Append('|').Append(SharesPrefix).Append(ClassSharesCodec.Encode(preset.Shares));
            }
            else
            {
                sb.Append(SerializeTargets(preset.Plan.Targets));
            }
            sb.Append('\n');
        }

        /// <summary>The <c>troopId=count;...</c> part in ordinal id order; empty for no targets.</summary>
        public static string SerializeTargets(IReadOnlyDictionary<string, int> targets)
        {
            if (targets == null) return string.Empty;
            var sb = new StringBuilder();
            var ids = new List<string>(targets.Keys);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                if (!IsRepresentableId(ids[i])) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(ids[i]).Append('=').Append(targets[ids[i]].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static string Sanitize(string value)
        {
            return (value ?? string.Empty).Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private static string EscapeLeadingHash(string name)
        {
            int n = 0;
            while (n < name.Length && name[n] == '#') n++;
            return new string('_', n) + name.Substring(n);
        }

        private static bool IsRepresentableId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.Trim().Length == id.Length
                && id.IndexOfAny(new[] { ';', '=', '|', '\r', '\n' }) < 0;
        }

        private static bool IsIgnorable(string line)
        {
            var trimmed = line.Trim();
            return trimmed.Length == 0 || trimmed[0] == '#';
        }

        /// <summary>The preset, or null when the line is malformed.</summary>
        private static MusterPreset ParseLine(string line, Func<string, bool> isKnownTroop)
        {
            var fields = line.Split('|');
            if (fields.Length != 3 && fields.Length != 4) return null;
            if (string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1])) return null;
            if (fields.Length == 4) return ParseSharesLine(fields);

            List<KeyValuePair<string, int>> targets;
            try
            {
                targets = ParseTargets(fields[2], isKnownTroop);
            }
            catch (Exception)
            {
                return null; // a throwing predicate rejects the line instead of failing the whole load
            }
            if (targets == null) return null;
            return new MusterPreset(fields[0].Trim(), new MusterPlan(fields[1].Trim(), targets));
        }

        /// <summary>A 4-field shares line: empty third field, fourth field <c>shares:</c> plus a decodable, non-empty weight text.</summary>
        private static MusterPreset ParseSharesLine(string[] fields)
        {
            if (fields[2].Trim().Length != 0) return null;
            string value = fields[3].Trim();
            if (!value.StartsWith(SharesPrefix, StringComparison.Ordinal)) return null;
            ClassShares shares = ClassSharesCodec.Decode(value.Substring(SharesPrefix.Length));
            if (shares.IsEmpty) return null;
            return new MusterPreset(fields[0].Trim(), fields[1].Trim(), shares);
        }

        /// <summary>The kept entries, or null when any entry is malformed. Empty text gives an empty list.</summary>
        public static List<KeyValuePair<string, int>> ParseTargets(string part, Func<string, bool> isKnownTroop)
        {
            var result = new List<KeyValuePair<string, int>>();
            part = (part ?? string.Empty).Trim();
            if (part.Length == 0) return result;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in part.Split(';'))
            {
                var kv = ParseEntry(entry);
                if (kv.Key == null) return null;
                if (!seen.Add(kv.Key)) return null;
                if (isKnownTroop == null || isKnownTroop(kv.Key)) result.Add(kv);
            }
            return result;
        }

        /// <summary>Key is null when the entry is not <c>id=positive-int</c>.</summary>
        private static KeyValuePair<string, int> ParseEntry(string entry)
        {
            var bad = default(KeyValuePair<string, int>);
            var halves = entry.Split('=');
            var id = halves.Length == 2 ? halves[0].Trim() : string.Empty;
            if (id.Length == 0) return bad;
            int count;
            if (!int.TryParse(halves[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out count) || count <= 0) return bad;
            return new KeyValuePair<string, int>(id, count);
        }
    }
}
