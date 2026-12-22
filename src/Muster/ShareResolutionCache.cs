using System;
using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>What made <see cref="ShareResolutionCache.Resolve"/> compute again (for the proof log).</summary>
    public enum ShareResolveChange
    {
        /// <summary>Cache hit: the same instance as the last call.</summary>
        None = 0,
        First = 1,
        Tree = 2,
        Culture = 3,
        Shares = 4,
        Size = 5
    }

    /// <summary>
    /// Holds the last <see cref="ShareResolution"/> per leader key, so the hot callers pay a key comparison.
    /// The key is (tree instance, culture, shares text, plan size). Not thread safe (campaign thread only).
    /// </summary>
    public sealed class ShareResolutionCache
    {
        private sealed class Entry
        {
            public ITroopTree Tree;
            public string CultureId;
            public string SharesText;
            public int PlanSize;
            public ShareResolution Resolution;
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <param name="change">None on a cache hit; otherwise the first differing key part (tree, culture, shares, size).</param>
        public ShareResolution Resolve(string leaderKey, ITroopTree tree, string cultureId, string sharesText, int planSize,
            out ShareResolveChange change)
        {
            leaderKey = leaderKey ?? string.Empty;
            cultureId = cultureId ?? string.Empty;
            sharesText = sharesText ?? string.Empty;
            planSize = Math.Max(0, planSize);

            Entry entry;
            if (!_entries.TryGetValue(leaderKey, out entry))
            {
                change = ShareResolveChange.First;
                entry = new Entry();
                _entries[leaderKey] = entry;
            }
            else if (!ReferenceEquals(entry.Tree, tree)) change = ShareResolveChange.Tree;
            else if (!string.Equals(entry.CultureId, cultureId, StringComparison.Ordinal)) change = ShareResolveChange.Culture;
            else if (!string.Equals(entry.SharesText, sharesText, StringComparison.Ordinal)) change = ShareResolveChange.Shares;
            else if (entry.PlanSize != planSize) change = ShareResolveChange.Size;
            else
            {
                change = ShareResolveChange.None;
                return entry.Resolution;
            }

            entry.Tree = tree;
            entry.CultureId = cultureId;
            entry.SharesText = sharesText;
            entry.PlanSize = planSize;
            entry.Resolution = ShareResolver.Resolve(tree, cultureId, ClassSharesCodec.Decode(sharesText), planSize);
            return entry.Resolution;
        }

        /// <summary>Drops the entry of a leader (e.g. the plan was removed).</summary>
        public void Forget(string leaderKey)
        {
            _entries.Remove(leaderKey ?? string.Empty);
        }
    }
}
