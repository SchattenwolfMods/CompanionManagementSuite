using System;
using System.Collections.Generic;
using System.Globalization;
using CompanionSuite.Core;

namespace CompanionSuite.Equip
{
    /// <summary>The 13 vanilla banner effects (ids = vanilla BannerEffect.StringId). Unknown = never equipped.</summary>
    public enum BannerEffectKind
    {
        Unknown = 0,
        IncreasedMeleeDamage,
        IncreasedMeleeDamageAgainstMountedTroops,
        IncreasedRangedDamage,
        DecreasedRangedAccuracyPenalty,
        IncreasedChargeDamage,
        DecreasedChargeDamage,
        DecreasedMoraleShock,
        IncreasedMoraleShockByMeleeTroops,
        DecreasedMeleeAttackDamage,
        DecreasedRangedAttackDamage,
        DecreasedShieldDamage,
        IncreasedTroopMovementSpeed,
        IncreasedMountMovementSpeed,
    }

    /// <summary>The kind of formation a hero would lead, derived from role AND the horse he really wears.</summary>
    public enum BannerBucket
    {
        None = 0,
        Infantry,
        Ranged,
        Cavalry,
        HorseArcher,
    }

    /// <summary>What the banner step does for one hero.</summary>
    public enum BannerAction
    {
        SwitchOff,
        Player,
        NotAuto,
        NoRole,
        UnknownCurrent,
        NoCandidate,
        NotBetter,
        Fill,
        Upgrade,
    }

    /// <summary>Game-free descriptor of a banner item (built from vanilla BannerComponent).</summary>
    public sealed class BannerView
    {
        public BannerView(string itemId, string effectId, int level, float bonus, float bonusAtMaxLevel, int tier)
        {
            ItemId = itemId;
            EffectId = effectId;
            Level = level;
            Bonus = bonus;
            BonusAtMaxLevel = bonusAtMaxLevel;
            Tier = tier;
        }

        public string ItemId { get; }

        /// <summary>Vanilla BannerEffect.StringId.</summary>
        public string EffectId { get; }

        /// <summary>Banner level 1-3.</summary>
        public int Level { get; }

        /// <summary>Signed effect bonus at this banner's level (0.1 = +10%, -0.1 = -10%).</summary>
        public float Bonus { get; }

        /// <summary>Signed bonus of the same effect at level 3 (the normalisation base).</summary>
        public float BonusAtMaxLevel { get; }

        /// <summary>Item tier, tie-break only.</summary>
        public int Tier { get; }
    }

    /// <summary>The outcome of <see cref="BannerRule.Decide"/>.</summary>
    public sealed class BannerPlan
    {
        public BannerPlan(BannerAction action, BannerBucket bucket, BannerView chosen, double chosenScore, double currentScore)
        {
            Action = action;
            Bucket = bucket;
            Chosen = chosen;
            ChosenScore = chosenScore;
            CurrentScore = currentScore;
        }

        public BannerAction Action { get; }

        public BannerBucket Bucket { get; }

        /// <summary>The banner to put on (only for Fill and Upgrade).</summary>
        public BannerView Chosen { get; }

        public double ChosenScore { get; }

        /// <summary>Score of the banner worn now (0 when the slot is empty or the rule cannot score it).</summary>
        public double CurrentScore { get; }

        /// <summary>One unit leaves the party roster.</summary>
        public bool TakesFromRoster => Action == BannerAction.Fill || Action == BannerAction.Upgrade;

        /// <summary>The banner worn so far goes back into the party roster (+1).</summary>
        public bool DisplacedToRoster => Action == BannerAction.Upgrade;
    }

    /// <summary>
    /// T-0706: which banner suits a companion. A banner buffs the whole formation its holder captains in battle
    /// (not an aura), so the pick depends on the formation the hero would lead: role plus the horse he really wears.
    /// Score = fit(effect, bucket)/100 x |bonus|/|bonus at level 3|. The normalisation by the effect's own level-3
    /// bonus drops absolute size across effects on purpose (+8% ranged vs +15% melee both reach 1.0): the fit
    /// weights absorb that, so do not "fix" it. The weights are starting values; tests pin only orderings.
    /// </summary>
    public static class BannerRule
    {
        /// <summary>A banner needs at least this fit (percent) for the bucket, else it is no candidate.</summary>
        public const int MinFit = 30;

        /// <summary>Scores must differ by more than this to count as "strictly better".</summary>
        private const double Epsilon = 1e-9;

        // Rows: BannerEffectKind (1..13). Columns: Infantry, Ranged, Cavalry, HorseArcher.
        private static readonly int[][] Fit =
        {
            new[] { 0, 0, 0, 0 },          // Unknown
            new[] { 100, 10, 80, 20 },     // IncreasedMeleeDamage
            new[] { 60, 10, 40, 10 },      // IncreasedMeleeDamageAgainstMountedTroops
            new[] { 20, 100, 10, 90 },     // IncreasedRangedDamage
            new[] { 10, 80, 10, 90 },      // DecreasedRangedAccuracyPenalty
            new[] { 0, 0, 100, 0 },        // IncreasedChargeDamage
            new[] { 60, 60, 30, 20 },      // DecreasedChargeDamage (charge damage taken)
            new[] { 50, 50, 50, 50 },      // DecreasedMoraleShock
            new[] { 60, 0, 0, 0 },         // IncreasedMoraleShockByMeleeTroops
            new[] { 90, 40, 60, 20 },      // DecreasedMeleeAttackDamage
            new[] { 80, 30, 60, 40 },      // DecreasedRangedAttackDamage
            new[] { 70, 10, 20, 0 },       // DecreasedShieldDamage
            new[] { 70, 50, 0, 0 },        // IncreasedTroopMovementSpeed
            new[] { 0, 0, 70, 70 },        // IncreasedMountMovementSpeed
        };

        public static BannerEffectKind KindOf(string effectId)
        {
            BannerEffectKind kind;
            return !string.IsNullOrEmpty(effectId) && char.IsLetter(effectId[0]) && Enum.TryParse<BannerEffectKind>(effectId, false, out kind)
                && kind != BannerEffectKind.Unknown && Enum.IsDefined(typeof(BannerEffectKind), kind)
                ? kind
                : BannerEffectKind.Unknown;
        }

        /// <summary>Localisation key of the own effect text (the texts themselves come with the hint slice); null for Unknown.</summary>
        public static string TextKeyOf(BannerEffectKind kind)
        {
            return kind == BannerEffectKind.Unknown ? null : "CMS_Banner_Effect_" + kind;
        }

        /// <summary>Map/story/quest banners are never worn, never replaced.</summary>
        public static bool IsDenied(string itemId)
        {
            return string.IsNullOrEmpty(itemId)
                || string.Equals(itemId, "campaign_banner_small", StringComparison.Ordinal)
                || itemId.StartsWith("dragon_banner", StringComparison.Ordinal);
        }

        /// <summary>
        /// The formation bucket. Vanilla picks the formation by the worn horse, so a mounted role without a horse
        /// counts as the matching foot bucket. Undefined has no bucket.
        /// </summary>
        public static BannerBucket BucketOf(CombatArchetype archetype, bool wearsHorse)
        {
            switch (archetype)
            {
                case CombatArchetype.Infantry: return BannerBucket.Infantry;
                case CombatArchetype.Bow:
                case CombatArchetype.Crossbow:
                case CombatArchetype.Skirmisher: return BannerBucket.Ranged;
                case CombatArchetype.Cavalry: return wearsHorse ? BannerBucket.Cavalry : BannerBucket.Infantry;
                case CombatArchetype.MountedSkirmisher: return wearsHorse ? BannerBucket.Cavalry : BannerBucket.Ranged;
                case CombatArchetype.HorseArcher: return wearsHorse ? BannerBucket.HorseArcher : BannerBucket.Ranged;
                default: return BannerBucket.None;
            }
        }

        /// <summary>Vanilla formation class the bucket stands for (proof text).</summary>
        public static string FormationOf(BannerBucket bucket)
        {
            switch (bucket)
            {
                case BannerBucket.Infantry: return "Infantry";
                case BannerBucket.Ranged: return "Ranged";
                case BannerBucket.Cavalry: return "Cavalry";
                case BannerBucket.HorseArcher: return "HorseArcher";
                default: return "none";
            }
        }

        public static int FitOf(BannerEffectKind kind, BannerBucket bucket)
        {
            if (kind == BannerEffectKind.Unknown || bucket == BannerBucket.None)
            {
                return 0;
            }

            return Fit[(int)kind][(int)bucket - 1];
        }

        /// <summary>0 = not usable (unknown effect, denied id, fit below <see cref="MinFit"/>); else fit/100 x level share.</summary>
        public static double Score(BannerView banner, BannerBucket bucket)
        {
            if (banner == null || IsDenied(banner.ItemId))
            {
                return 0;
            }

            BannerEffectKind kind = KindOf(banner.EffectId);
            int fit = FitOf(kind, bucket);
            if (fit < MinFit)
            {
                return 0;
            }

            double max = Math.Abs(banner.BonusAtMaxLevel);
            double share = max <= 0 ? 0 : Math.Min(1.0, Math.Abs(banner.Bonus) / max);
            return fit / 100.0 * share;
        }

        /// <summary>Best banner for the bucket: higher score, then higher tier, then lower item id (ordinal). Null when none qualifies.</summary>
        public static BannerView Pick(IEnumerable<BannerView> candidates, BannerBucket bucket)
        {
            BannerView best = null;
            double bestScore = 0;
            if (candidates == null)
            {
                return null;
            }

            foreach (BannerView candidate in candidates)
            {
                double score = Score(candidate, bucket);
                if (score <= 0)
                {
                    continue;
                }

                if (best == null || score > bestScore + Epsilon
                    || (Math.Abs(score - bestScore) <= Epsilon
                        && (candidate.Tier > best.Tier
                            || (candidate.Tier == best.Tier && string.CompareOrdinal(candidate.ItemId, best.ItemId) < 0))))
                {
                    best = candidate;
                    bestScore = score;
                }
            }

            return best;
        }

        /// <summary>
        /// The whole banner decision for one hero. <paramref name="slotOccupied"/> with a null <paramref name="current"/>
        /// means the slot holds something the rule cannot read; it is never replaced. A worn banner is replaced only by
        /// a candidate that scores strictly higher; equal or worse keeps it.
        /// </summary>
        public static BannerPlan Decide(
            bool switchOn,
            bool isPlayer,
            AutomationLevel equipAutomation,
            CombatArchetype archetype,
            bool wearsHorse,
            bool slotOccupied,
            BannerView current,
            IEnumerable<BannerView> candidates)
        {
            BannerBucket bucket = BucketOf(archetype, wearsHorse);
            if (!switchOn)
            {
                return Plan(BannerAction.SwitchOff, bucket);
            }

            if (isPlayer)
            {
                return Plan(BannerAction.Player, bucket);
            }

            if (equipAutomation != AutomationLevel.Auto)
            {
                return Plan(BannerAction.NotAuto, bucket);
            }

            if (bucket == BannerBucket.None)
            {
                return Plan(BannerAction.NoRole, bucket);
            }

            double currentScore = 0;
            if (slotOccupied)
            {
                if (current == null || IsDenied(current.ItemId) || KindOf(current.EffectId) == BannerEffectKind.Unknown)
                {
                    return Plan(BannerAction.UnknownCurrent, bucket);
                }

                currentScore = Score(current, bucket);
            }

            BannerView chosen = Pick(candidates, bucket);
            if (chosen == null)
            {
                return new BannerPlan(BannerAction.NoCandidate, bucket, null, 0, currentScore);
            }

            double chosenScore = Score(chosen, bucket);
            if (!slotOccupied)
            {
                return new BannerPlan(BannerAction.Fill, bucket, chosen, chosenScore, 0);
            }

            return chosenScore > currentScore + Epsilon
                ? new BannerPlan(BannerAction.Upgrade, bucket, chosen, chosenScore, currentScore)
                : new BannerPlan(BannerAction.NotBetter, bucket, chosen, chosenScore, currentScore);
        }

        /// <summary>Short reason for a plan that changes nothing (skip line).</summary>
        public static string SkipReason(BannerAction action)
        {
            switch (action)
            {
                case BannerAction.SwitchOff: return "banners switched off";
                case BannerAction.Player: return "banner step never touches the player";
                case BannerAction.NotAuto: return "auto-equip is not Auto";
                case BannerAction.NoRole: return "no combat role known";
                case BannerAction.UnknownCurrent: return "worn banner is unknown or denied - kept";
                case BannerAction.NoCandidate: return "no fitting banner in the inventory";
                case BannerAction.NotBetter: return "no strictly better banner in the inventory";
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Inputs part of the proof line. Whether this hero will captain a formation is decided at battle spawn
        /// (by power and horse), so it is not computable here: the line names the formation the banner is meant for.
        /// </summary>
        public static string ProofInputs(string trigger, CombatArchetype archetype, BannerPlan plan)
        {
            BannerView banner = plan.Chosen;
            string effect = banner == null ? "?" : banner.EffectId + " L" + banner.Level.ToString(CultureInfo.InvariantCulture)
                + " " + Percent(banner.Bonus);
            string score = plan.Action == BannerAction.Upgrade
                ? "score " + Num(plan.ChosenScore) + " > " + Num(plan.CurrentScore)
                : "score " + Num(plan.ChosenScore);
            return trigger + ", " + archetype + ", " + effect + ", fit "
                + FitOf(KindOf(banner?.EffectId), plan.Bucket).ToString(CultureInfo.InvariantCulture) + ", " + score
                + ", captain of " + FormationOf(plan.Bucket) + ": unknown until battle";
        }

        private static string Num(double value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static string Percent(float bonus)
        {
            double percent = Math.Round(bonus * 100.0, 1);
            return (percent > 0 ? "+" : string.Empty) + percent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        private static BannerPlan Plan(BannerAction action, BannerBucket bucket)
        {
            return new BannerPlan(action, bucket, null, 0, 0);
        }
    }
}
