using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Maps <see cref="ClassShares"/> to and from the stored text <c>Infantry=50;Ranged=30;Cavalry=20</c>:
    /// fixed class order, class names exactly as <see cref="TroopClass"/>, zero weights omitted. Never throws.
    /// </summary>
    public static class ClassSharesCodec
    {
        public static string Encode(ClassShares shares)
        {
            if (shares == null) return string.Empty;
            var sb = new StringBuilder();
            foreach (TroopClass troopClass in ClassShares.ClassOrder)
            {
                int w = shares.Weight(troopClass);
                if (w <= 0) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(troopClass.ToString()).Append('=').Append(w.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>
        /// The shares for the stored text. Unknown keys (also the reserved <c>size</c> and <c>maxtier</c>) are
        /// ignored; a malformed entry (no '=', empty entry, non-integer, negative or above 100 weight, duplicate
        /// class key) makes the whole text decode as <see cref="ClassShares.Empty"/>.
        /// </summary>
        public static ClassShares Decode(string text)
        {
            text = (text ?? string.Empty).Trim();
            if (text.Length == 0) return ClassShares.Empty;

            var weights = new List<KeyValuePair<TroopClass, int>>();
            var seen = new HashSet<TroopClass>();
            foreach (string entry in text.Split(';'))
            {
                int eq = entry.IndexOf('=');
                if (eq <= 0) return ClassShares.Empty;

                string key = entry.Substring(0, eq).Trim();
                TroopClass troopClass;
                if (!TryParseClass(key, out troopClass)) continue;

                int weight;
                if (!int.TryParse(entry.Substring(eq + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out weight)
                    || weight > ClassShares.MaxWeight)
                {
                    return ClassShares.Empty;
                }

                if (!seen.Add(troopClass)) return ClassShares.Empty;
                weights.Add(new KeyValuePair<TroopClass, int>(troopClass, weight));
            }
            return new ClassShares(weights);
        }

        private static bool TryParseClass(string key, out TroopClass troopClass)
        {
            foreach (TroopClass candidate in ClassShares.ClassOrder)
            {
                if (string.Equals(candidate.ToString(), key, StringComparison.Ordinal))
                {
                    troopClass = candidate;
                    return true;
                }
            }
            troopClass = TroopClass.Infantry;
            return false;
        }
    }
}
