using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>T-0706: banner choice for companions. Pins ordering invariants only, never the weight values.</summary>
    public class BannerRuleTests
    {
        // (effect, bonus at L1/L2/L3) as in vanilla DefaultBannerEffects.
        private static readonly Dictionary<string, float[]> Bonuses = new Dictionary<string, float[]>
        {
            { "IncreasedMeleeDamage", new[] { 0.05f, 0.1f, 0.15f } },
            { "IncreasedMeleeDamageAgainstMountedTroops", new[] { 0.1f, 0.2f, 0.3f } },
            { "IncreasedRangedDamage", new[] { 0.04f, 0.06f, 0.08f } },
            { "DecreasedRangedAccuracyPenalty", new[] { -0.04f, -0.06f, -0.08f } },
            { "IncreasedChargeDamage", new[] { 0.1f, 0.2f, 0.3f } },
            { "DecreasedChargeDamage", new[] { -0.1f, -0.2f, -0.3f } },
            { "DecreasedMoraleShock", new[] { -0.1f, -0.2f, -0.3f } },
            { "IncreasedMoraleShockByMeleeTroops", new[] { 0.1f, 0.2f, 0.3f } },
            { "DecreasedMeleeAttackDamage", new[] { -0.05f, -0.1f, -0.15f } },
            { "DecreasedRangedAttackDamage", new[] { -0.05f, -0.1f, -0.15f } },
            { "DecreasedShieldDamage", new[] { -0.15f, -0.25f, -0.3f } },
            { "IncreasedTroopMovementSpeed", new[] { 0.15f, 0.25f, 0.3f } },
            { "IncreasedMountMovementSpeed", new[] { 0.05f, 0.08f, 0.1f } },
        };

        private static BannerView B(string id, string effect, int level, int tier = 1)
        {
            float[] b = Bonuses[effect];
            return new BannerView(id, effect, level, b[level - 1], b[2], tier);
        }

        private static BannerPlan Auto(CombatArchetype role, bool horse, bool occupied, BannerView current, params BannerView[] stock)
        {
            return BannerRule.Decide(true, false, AutomationLevel.Auto, role, horse, occupied, current, stock);
        }

        [Fact]
        public void All13EffectIdsMapAndEachHasATextKey()
        {
            Assert.Equal(13, Bonuses.Count);
            foreach (string id in Bonuses.Keys)
            {
                BannerEffectKind kind = BannerRule.KindOf(id);
                Assert.NotEqual(BannerEffectKind.Unknown, kind);
                Assert.Equal(id, kind.ToString());
                Assert.Equal("CMS_Banner_Effect_" + id, BannerRule.TextKeyOf(kind));
            }

            Assert.Equal(13, Bonuses.Keys.Select(BannerRule.KindOf).Distinct().Count());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("SomethingModded")]
        [InlineData("5")]
        [InlineData("Unknown")]
        public void UnknownEffectIdIsNeverUsable(string id)
        {
            Assert.Equal(BannerEffectKind.Unknown, BannerRule.KindOf(id));
            Assert.Null(BannerRule.TextKeyOf(BannerEffectKind.Unknown));
            Assert.Equal(0, BannerRule.Score(new BannerView("x", id, 3, 0.3f, 0.3f, 3), BannerBucket.Infantry));
        }

        [Fact]
        public void InfantryPrefersMeleeLevel2OverChargeLevel3()
        {
            BannerView melee = B("melee2", "IncreasedMeleeDamage", 2);
            BannerView charge = B("charge3", "IncreasedChargeDamage", 3);
            Assert.Same(melee, BannerRule.Pick(new[] { charge, melee }, BannerBucket.Infantry));
        }

        [Fact]
        public void CavalryPrefersChargeOverMelee()
        {
            BannerView melee = B("melee2", "IncreasedMeleeDamage", 2);
            BannerView charge = B("charge2", "IncreasedChargeDamage", 2);
            Assert.Same(charge, BannerRule.Pick(new[] { melee, charge }, BannerBucket.Cavalry));
        }

        [Fact]
        public void ArchersPreferRangedDamageOverMelee()
        {
            BannerView melee = B("melee3", "IncreasedMeleeDamage", 3);
            BannerView ranged = B("ranged1", "IncreasedRangedDamage", 1);
            Assert.Same(ranged, BannerRule.Pick(new[] { melee, ranged }, BannerBucket.Ranged));
            Assert.Same(ranged, BannerRule.Pick(new[] { melee, ranged }, BannerBucket.HorseArcher));
        }

        [Theory]
        [InlineData("IncreasedMeleeDamage", BannerBucket.Infantry)]
        [InlineData("IncreasedRangedDamage", BannerBucket.Ranged)]
        [InlineData("IncreasedChargeDamage", BannerBucket.Cavalry)]
        [InlineData("DecreasedRangedAccuracyPenalty", BannerBucket.HorseArcher)]
        public void HigherLevelOfTheSameEffectScoresHigher(string effect, BannerBucket bucket)
        {
            double l1 = BannerRule.Score(B("a", effect, 1), bucket);
            double l2 = BannerRule.Score(B("a", effect, 2), bucket);
            double l3 = BannerRule.Score(B("a", effect, 3), bucket);
            Assert.True(l1 > 0);
            Assert.True(l1 < l2);
            Assert.True(l2 < l3);
        }

        [Fact]
        public void BelowThresholdMeansNoBanner()
        {
            // Charge damage has no use for a foot soldier.
            BannerView charge = B("charge3", "IncreasedChargeDamage", 3);
            Assert.Equal(0, BannerRule.Score(charge, BannerBucket.Infantry));
            Assert.Null(BannerRule.Pick(new[] { charge }, BannerBucket.Infantry));
            Assert.Equal(BannerAction.NoCandidate, Auto(CombatArchetype.Infantry, false, false, null, charge).Action);
        }

        [Fact]
        public void EqualScoresBreakByTierThenItemId()
        {
            BannerView lowTier = B("zzz", "IncreasedMeleeDamage", 2, 1);
            BannerView highTier = B("zzz_high", "IncreasedMeleeDamage", 2, 3);
            Assert.Same(highTier, BannerRule.Pick(new[] { lowTier, highTier }, BannerBucket.Infantry));
            Assert.Same(highTier, BannerRule.Pick(new[] { highTier, lowTier }, BannerBucket.Infantry));

            BannerView b = B("b_banner", "IncreasedMeleeDamage", 2, 2);
            BannerView a = B("a_banner", "IncreasedMeleeDamage", 2, 2);
            Assert.Same(a, BannerRule.Pick(new[] { b, a }, BannerBucket.Infantry));
            Assert.Same(a, BannerRule.Pick(new[] { a, b }, BannerBucket.Infantry));
        }

        [Fact]
        public void MountedRoleWithoutHorseCountsAsFoot()
        {
            Assert.Equal(BannerBucket.Cavalry, BannerRule.BucketOf(CombatArchetype.Cavalry, true));
            Assert.Equal(BannerBucket.Infantry, BannerRule.BucketOf(CombatArchetype.Cavalry, false));
            Assert.Equal(BannerBucket.HorseArcher, BannerRule.BucketOf(CombatArchetype.HorseArcher, true));
            Assert.Equal(BannerBucket.Ranged, BannerRule.BucketOf(CombatArchetype.HorseArcher, false));
            Assert.Equal(BannerBucket.Cavalry, BannerRule.BucketOf(CombatArchetype.MountedSkirmisher, true));
            Assert.Equal(BannerBucket.Ranged, BannerRule.BucketOf(CombatArchetype.MountedSkirmisher, false));
            Assert.Equal(BannerBucket.None, BannerRule.BucketOf(CombatArchetype.Undefined, true));

            BannerView melee = B("melee2", "IncreasedMeleeDamage", 2);
            BannerView charge = B("charge3", "IncreasedChargeDamage", 3);
            Assert.Same(charge, Auto(CombatArchetype.Cavalry, true, false, null, melee, charge).Chosen);
            Assert.Same(melee, Auto(CombatArchetype.Cavalry, false, false, null, melee, charge).Chosen);
        }

        [Fact]
        public void DenyListedItemsAreNeverCandidates()
        {
            BannerView map = B("campaign_banner_small", "IncreasedMeleeDamage", 3);
            BannerView dragon = B("dragon_banner_x", "IncreasedMeleeDamage", 3);
            BannerView plain = B("standard_of_fury", "IncreasedMeleeDamage", 1);
            Assert.True(BannerRule.IsDenied("campaign_banner_small"));
            Assert.True(BannerRule.IsDenied("dragon_banner_a"));
            Assert.False(BannerRule.IsDenied("standard_of_fury"));
            Assert.Same(plain, BannerRule.Pick(new[] { map, dragon, plain }, BannerBucket.Infantry));
            Assert.Null(BannerRule.Pick(new[] { map, dragon }, BannerBucket.Infantry));
        }

        [Fact]
        public void EmptySlotIsFilled()
        {
            BannerView melee = B("m1", "IncreasedMeleeDamage", 1);
            BannerPlan plan = Auto(CombatArchetype.Infantry, false, false, null, melee);
            Assert.Equal(BannerAction.Fill, plan.Action);
            Assert.Same(melee, plan.Chosen);
            Assert.True(plan.TakesFromRoster);
            Assert.False(plan.DisplacedToRoster);
        }

        [Fact]
        public void StrictlyBetterBannerSwapsAndDisplacedGoesBackToTheRoster()
        {
            BannerView worn = B("m1", "IncreasedMeleeDamage", 1);
            BannerView better = B("m3", "IncreasedMeleeDamage", 3);
            BannerPlan plan = Auto(CombatArchetype.Infantry, false, true, worn, better);
            Assert.Equal(BannerAction.Upgrade, plan.Action);
            Assert.Same(better, plan.Chosen);
            Assert.True(plan.ChosenScore > plan.CurrentScore);
            Assert.True(plan.TakesFromRoster);
            Assert.True(plan.DisplacedToRoster);
        }

        [Fact]
        public void BetterFitOfAnotherEffectAlsoSwaps()
        {
            // A charge banner on a foot hero scores 0: any usable melee banner is an upgrade.
            BannerView worn = B("charge3", "IncreasedChargeDamage", 3);
            BannerView melee = B("m1", "IncreasedMeleeDamage", 1);
            Assert.Equal(BannerAction.Upgrade, Auto(CombatArchetype.Infantry, false, true, worn, melee).Action);
        }

        [Fact]
        public void EqualOrWorseKeepsTheWornBanner()
        {
            BannerView worn = B("m2", "IncreasedMeleeDamage", 2);
            BannerView same = B("m2_other", "IncreasedMeleeDamage", 2, 3);
            BannerView worse = B("m1", "IncreasedMeleeDamage", 1);
            BannerPlan equal = Auto(CombatArchetype.Infantry, false, true, worn, same);
            Assert.Equal(BannerAction.NotBetter, equal.Action);
            Assert.False(equal.TakesFromRoster);
            Assert.False(equal.DisplacedToRoster);
            Assert.Equal(BannerAction.NotBetter, Auto(CombatArchetype.Infantry, false, true, worn, worse).Action);
        }

        [Fact]
        public void UnknownOrDenyListedWornBannerIsNeverReplaced()
        {
            BannerView best = B("m3", "IncreasedMeleeDamage", 3);
            BannerView modded = new BannerView("modded", "SomethingModded", 1, 0.1f, 0.1f, 1);
            BannerView denied = B("dragon_banner_a", "IncreasedMeleeDamage", 1);
            Assert.Equal(BannerAction.UnknownCurrent, Auto(CombatArchetype.Infantry, false, true, modded, best).Action);
            Assert.Equal(BannerAction.UnknownCurrent, Auto(CombatArchetype.Infantry, false, true, denied, best).Action);
            // Occupied by something the mapper cannot read at all.
            Assert.Equal(BannerAction.UnknownCurrent, Auto(CombatArchetype.Infantry, false, true, null, best).Action);
        }

        [Theory]
        [InlineData(AutomationLevel.Off)]
        [InlineData(AutomationLevel.Suggest)]
        public void OffAndSuggestHeroesAreNeverTouched(AutomationLevel level)
        {
            BannerView best = B("m3", "IncreasedMeleeDamage", 3);
            BannerPlan empty = BannerRule.Decide(true, false, level, CombatArchetype.Infantry, false, false, null, new[] { best });
            BannerPlan worn = BannerRule.Decide(true, false, level, CombatArchetype.Infantry, false, true, B("m1", "IncreasedMeleeDamage", 1), new[] { best });
            Assert.Equal(BannerAction.NotAuto, empty.Action);
            Assert.Equal(BannerAction.NotAuto, worn.Action);
            Assert.False(worn.TakesFromRoster);
        }

        [Fact]
        public void PlayerSwitchOffAndMissingRoleChangeNothing()
        {
            BannerView best = B("m3", "IncreasedMeleeDamage", 3);
            Assert.Equal(BannerAction.Player,
                BannerRule.Decide(true, true, AutomationLevel.Auto, CombatArchetype.Infantry, false, false, null, new[] { best }).Action);
            Assert.Equal(BannerAction.SwitchOff,
                BannerRule.Decide(false, false, AutomationLevel.Auto, CombatArchetype.Infantry, false, false, null, new[] { best }).Action);
            Assert.Equal(BannerAction.NoRole, Auto(CombatArchetype.Undefined, false, false, null, best).Action);
        }

        [Fact]
        public void ASecondPassAfterTheSwapChangesNothing()
        {
            BannerView worn = B("m1", "IncreasedMeleeDamage", 1);
            BannerView better = B("m3", "IncreasedMeleeDamage", 3);
            BannerPlan first = Auto(CombatArchetype.Infantry, false, true, worn, better);
            Assert.Equal(BannerAction.Upgrade, first.Action);
            // After the swap: better is worn, the old one is back in the roster.
            BannerPlan second = Auto(CombatArchetype.Infantry, false, true, better, worn);
            Assert.Equal(BannerAction.NotBetter, second.Action);
        }

        [Fact]
        public void ProofInputsNameTheFormationAndTheCaptainEstimate()
        {
            BannerView worn = B("m1", "IncreasedMeleeDamage", 1);
            BannerView better = B("m2", "IncreasedMeleeDamage", 2);
            BannerPlan plan = Auto(CombatArchetype.Infantry, false, true, worn, better);
            string line = BannerRule.ProofInputs("daily", CombatArchetype.Infantry, plan, CaptainEstimate.LikelyYes);
            Assert.Contains("IncreasedMeleeDamage L2 +10%", line);
            Assert.Contains("captain of Infantry: likely yes", line);
            Assert.StartsWith("daily, Infantry", line);
        }
    }
}
