using System.Collections.Generic;
using System.Globalization;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Proof-log lines for a share resolution (engine-free, so the text is unit tested). The connector writes them
    /// whenever <see cref="ShareResolutionCache"/> reports a change, never on a cache hit.
    /// </summary>
    public static class ShareLogLine
    {
        /// <summary>
        /// All lines for one computed resolution: the "resolved" summary, then dropped classes and classes below
        /// their line count, then "nothing to plan" for an empty result.
        /// </summary>
        public static IReadOnlyList<string> ForResolution(string leader, string sharesText, int partySizeLimit, int heroCount,
            ShareResolveChange change, ShareResolution resolution)
        {
            var lines = new List<string>();
            if (resolution == null) return lines;

            var classes = new List<string>();
            foreach (TroopClass troopClass in ClassShares.ClassOrder)
            {
                classes.Add(troopClass + ":" + Number(resolution.ClassTotals[ShareResolution.IndexOf(troopClass)]));
            }

            lines.Add("muster shares resolved: " + leader
                + " culture=" + resolution.Plan.CultureId
                + " shares=" + (string.IsNullOrEmpty(sharesText) ? "none" : sharesText)
                + " size=" + Number(resolution.PlanSize)
                + " (limit " + Number(partySizeLimit) + " - heroes " + Number(heroCount) + ")"
                + " reason=" + change.ToString().ToLowerInvariant()
                + " classes=" + string.Join(",", classes)
                + " targets=" + (resolution.IsEmpty ? "none" : MusterPlanCodec.EncodeTargets(resolution.Plan)));

            lines.AddRange(resolution.Explanations);

            if (resolution.EmptyReason != ShareEmptyReason.None)
            {
                lines.Add("muster shares: nothing to plan for " + leader + " (" + resolution.EmptyReasonText
                    + "), party stays vanilla");
            }
            return lines;
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
