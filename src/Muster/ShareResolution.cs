using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>Why a share resolution produced no plan.</summary>
    public enum ShareEmptyReason
    {
        None = 0,
        AllWeightsZero = 1,
        NoUsableClass = 2,
        PlanSizeZero = 3
    }

    /// <summary>One fully trained troop of a class and its target.</summary>
    public sealed class ShareLine
    {
        public ShareLine(string troopId, int target)
        {
            TroopId = troopId;
            Target = target;
        }

        public string TroopId { get; }

        public int Target { get; }
    }

    /// <summary>
    /// Result of <see cref="ShareResolver.Resolve"/>. All per-class arrays follow <see cref="ClassShares.ClassOrder"/>
    /// (use <see cref="ShareResolution.IndexOf"/>). Immutable by convention; the same instance is handed out repeatedly.
    /// </summary>
    public sealed class ShareResolution
    {
        public ShareResolution(
            MusterPlan plan,
            int planSize,
            ShareEmptyReason emptyReason,
            int[] effectivePercent,
            int[] classTotals,
            IReadOnlyList<ShareLine>[] lines,
            IReadOnlyList<TroopClass> droppedClasses,
            IReadOnlyList<string> explanations)
        {
            Plan = plan;
            PlanSize = planSize;
            EmptyReason = emptyReason;
            EffectivePercent = effectivePercent;
            ClassTotals = classTotals;
            Lines = lines;
            DroppedClasses = droppedClasses;
            Explanations = explanations;
        }

        /// <summary>The per-troop plan; empty when <see cref="EmptyReason"/> is not None.</summary>
        public MusterPlan Plan { get; }

        public int PlanSize { get; }

        public ShareEmptyReason EmptyReason { get; }

        /// <summary>Effective percentage per class (sums to 100, 0 for dropped or unweighted classes); all 0 when no class is usable.</summary>
        public int[] EffectivePercent { get; }

        /// <summary>Troops per class (sums to <see cref="PlanSize"/>, or 0 for an empty resolution).</summary>
        public int[] ClassTotals { get; }

        /// <summary>Per class: every fully trained troop (leaf) of a usable class with its target, in leaf order (tier descending, then id), also those with target 0; empty for other classes.</summary>
        public IReadOnlyList<ShareLine>[] Lines { get; }

        /// <summary>Classes with a positive weight that the culture has no fully trained troop for.</summary>
        public IReadOnlyList<TroopClass> DroppedClasses { get; }

        /// <summary>Proof-log lines (dropped classes, class totals below the leaf count), without the leader prefix.</summary>
        public IReadOnlyList<string> Explanations { get; }

        public bool IsEmpty => Plan.IsEmpty;

        /// <summary>Short reason text for logs: "all weights 0", "no usable class", "plan size 0" or empty.</summary>
        public string EmptyReasonText
        {
            get
            {
                switch (EmptyReason)
                {
                    case ShareEmptyReason.AllWeightsZero: return "all weights 0";
                    case ShareEmptyReason.NoUsableClass: return "no usable class";
                    case ShareEmptyReason.PlanSizeZero: return "plan size 0";
                    default: return string.Empty;
                }
            }
        }

        /// <summary>Index of a class in the per-class arrays; -1 for an unknown value.</summary>
        public static int IndexOf(TroopClass troopClass)
        {
            return System.Array.IndexOf(ClassShares.ClassOrder, troopClass);
        }
    }
}
