using System;
using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Maps a <see cref="MusterPlan"/> to and from the strings stored in a save (<c>troopId=count;...</c>),
    /// using the same entry rules as <see cref="MusterPresetFormat"/>. Never throws.
    /// </summary>
    public static class MusterPlanCodec
    {
        /// <summary>Stored <see cref="StoredPlanFields.Mode"/>: per-troop targets.</summary>
        public const int ModeTroops = 0;

        /// <summary>Stored <see cref="StoredPlanFields.Mode"/>: composition shares.</summary>
        public const int ModeShares = 1;

        /// <summary>True only for Mode 1; any other stored value (including a future mode) reads as per-troop.</summary>
        public static bool IsSharesMode(StoredPlanFields fields)
        {
            return fields != null && fields.Mode == ModeShares;
        }

        public static string EncodeTargets(MusterPlan plan)
        {
            return plan == null ? string.Empty : MusterPresetFormat.SerializeTargets(plan.Targets);
        }

        /// <summary>
        /// The plan for the stored strings; a malformed targets string gives an empty plan for the culture.
        /// Entries whose id fails <paramref name="isKnownTroop"/> are dropped (null accepts every id).
        /// </summary>
        public static MusterPlan Decode(string cultureId, string targets, Func<string, bool> isKnownTroop)
        {
            var parsed = MusterPresetFormat.ParseTargets(targets ?? string.Empty, isKnownTroop);
            return new MusterPlan(cultureId, parsed);
        }

        /// <summary>
        /// <paramref name="edited"/> plus the targets of <paramref name="stored"/> whose id fails
        /// <paramref name="isKnownTroop"/> (e.g. troops of a mod that is not loaded right now), so saving an edited
        /// plan does not silently erase them. Only when both plans belong to the same culture id; the edited
        /// targets win on a clash. Anything else returns <paramref name="edited"/> unchanged.
        /// </summary>
        public static MusterPlan KeepUnknownTargets(MusterPlan edited, MusterPlan stored, Func<string, bool> isKnownTroop)
        {
            if (edited == null || stored == null || isKnownTroop == null
                || !string.Equals(edited.CultureId, stored.CultureId, StringComparison.Ordinal))
            {
                return edited;
            }

            var merged = new List<KeyValuePair<string, int>>(edited.Targets);
            bool added = false;
            foreach (KeyValuePair<string, int> target in stored.Targets)
            {
                if (!edited.Targets.ContainsKey(target.Key) && !isKnownTroop(target.Key))
                {
                    merged.Add(target);
                    added = true;
                }
            }

            return added ? new MusterPlan(edited.CultureId, merged) : edited;
        }

        /// <summary>
        /// The stored fields after storing <paramref name="plan"/>: version, culture and targets are replaced; the
        /// Mode is set to 0 (per-troop) and the
        /// <see cref="StoredPlanFields.Shares"/> text of an existing entry is kept, so the last shares survive a detour. <paramref name="existing"/> is not modified.
        /// </summary>
        public static StoredPlanFields WithPlan(StoredPlanFields existing, MusterPlan plan, int version)
        {
            return new StoredPlanFields
            {
                Version = version,
                CultureId = plan == null ? string.Empty : plan.CultureId,
                Targets = EncodeTargets(plan),
                Mode = ModeTroops,
                Shares = existing == null ? string.Empty : existing.Shares ?? string.Empty
            };
        }

        /// <summary>
        /// The stored fields after storing a shares plan: version, culture and shares text are replaced, Mode is 1,
        /// and Targets is the <paramref name="snapshot"/> (what the shares resolved to; never read in Mode 1, it only
        /// keeps a working per-troop plan for builds without shares). <paramref name="existing"/> is not modified.
        /// </summary>
        public static StoredPlanFields WithShares(StoredPlanFields existing, string cultureId, string sharesText,
            MusterPlan snapshot, int version)
        {
            return new StoredPlanFields
            {
                Version = version,
                CultureId = cultureId ?? string.Empty,
                Targets = EncodeTargets(snapshot),
                Mode = ModeShares,
                Shares = sharesText ?? string.Empty
            };
        }
    }
}

namespace CompanionSuite.Muster
{
    /// <summary>Engine-free copy of the fields saved per leader (mirrors the save-side plan data).</summary>
    public sealed class StoredPlanFields
    {
        public int Version { get; set; }

        public string CultureId { get; set; }

        public string Targets { get; set; }

        /// <summary>0 = per-troop targets, 1 = composition shares (reserved).</summary>
        public int Mode { get; set; }

        public string Shares { get; set; }
    }
}
