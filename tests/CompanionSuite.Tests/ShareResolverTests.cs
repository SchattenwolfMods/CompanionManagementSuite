using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ShareResolverTests
    {
        private static ClassShares Shares(int inf, int rng, int cav, int ha)
        {
            return new ClassShares(new[]
            {
                new KeyValuePair<TroopClass, int>(TroopClass.Infantry, inf),
                new KeyValuePair<TroopClass, int>(TroopClass.Ranged, rng),
                new KeyValuePair<TroopClass, int>(TroopClass.Cavalry, cav),
                new KeyValuePair<TroopClass, int>(TroopClass.HorseArcher, ha)
            });
        }

        private static int Total(ShareResolution r)
        {
            return r.Plan.Targets.Values.Sum();
        }

        [Fact]
        public void WorkedExample_Empire_60_50_30_20()
        {
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(50, 30, 20, 0), 60);

            Assert.Equal(new[] { 30, 18, 12, 0 }, r.ClassTotals);
            Assert.Equal(new[] { 50, 30, 20, 0 }, r.EffectivePercent);
            // Infantry: 3 leaves, 10 each
            Assert.Equal(10, r.Plan.GetTarget("e_inf_a"));
            Assert.Equal(10, r.Plan.GetTarget("e_inf_b"));
            Assert.Equal(10, r.Plan.GetTarget("e_marine"));
            // Ranged: 2 leaves, 9 each; Cavalry: 1 leaf, 12
            Assert.Equal(9, r.Plan.GetTarget("e_rng_a"));
            Assert.Equal(9, r.Plan.GetTarget("e_rng_b"));
            Assert.Equal(12, r.Plan.GetTarget("e_cav"));
            Assert.Equal(0, r.Plan.GetTarget("e_ha"));
            Assert.Equal(60, Total(r));
            Assert.Equal("empire", r.Plan.CultureId);
            Assert.Equal(ShareEmptyReason.None, r.EmptyReason);
        }

        [Fact]
        public void WorkedExample_Battania_50_HorseArcherDropped()
        {
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "battania", Shares(40, 0, 0, 60), 50);

            Assert.Equal(new[] { TroopClass.HorseArcher }, r.DroppedClasses.ToArray());
            Assert.Equal(new[] { 100, 0, 0, 0 }, r.EffectivePercent);
            Assert.Equal(new[] { 50, 0, 0, 0 }, r.ClassTotals);
            // 4 leaves, order tier desc then id: b_inf_a (6), then b_inf_b, b_inf_c, b_inf_d (5) -> 13, 13, 12, 12
            Assert.Equal(13, r.Plan.GetTarget("b_inf_a"));
            Assert.Equal(13, r.Plan.GetTarget("b_inf_b"));
            Assert.Equal(12, r.Plan.GetTarget("b_inf_c"));
            Assert.Equal(12, r.Plan.GetTarget("b_inf_d"));
            Assert.Contains(r.Explanations, e => e.StartsWith("muster shares: dropped HorseArcher weight 60: culture battania has no HorseArcher troop"));
        }

        [Fact]
        public void TargetsSumToPlanSize_ForAGridOfSizesAndWeights()
        {
            ShareTestTree tree = ShareTestTree.Cultures();
            foreach (int t in new[] { 1, 2, 3, 7, 19, 50, 77, 100, 333 })
            {
                foreach (ClassShares s in new[] { Shares(1, 1, 1, 1), Shares(50, 30, 20, 0), Shares(3, 0, 0, 97), Shares(100, 1, 0, 0), Shares(0, 7, 13, 99) })
                {
                    ShareResolution r = ShareResolver.Resolve(tree, "empire", s, t);
                    Assert.Equal(t, Total(r));
                    Assert.Equal(t, r.ClassTotals.Sum());
                    Assert.Equal(100, r.EffectivePercent.Sum());
                }
            }
        }

        [Fact]
        public void LargestRemainder_TieGoesInClassOrder()
        {
            // T=2 over four equal weights: all remainders tie, the units go to Infantry then Ranged.
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(1, 1, 1, 1), 2);
            Assert.Equal(new[] { 1, 1, 0, 0 }, r.ClassTotals);

            // T=3: Infantry, Ranged, Cavalry.
            r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(1, 1, 1, 1), 3);
            Assert.Equal(new[] { 1, 1, 1, 0 }, r.ClassTotals);
        }

        [Fact]
        public void LargestRemainder_LargerRemainderWinsBeforeOrder()
        {
            // T=10 over 1:1:2 -> 2.5, 2.5, 5.0: floors 2,2,5, the leftover tie goes to Infantry.
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(1, 1, 2, 0), 10);
            Assert.Equal(new[] { 3, 2, 5, 0 }, r.ClassTotals);

            // T=10 over 3:3:1 (7): 4.29, 4.29, 1.43 -> floors 4,4,1; remainders 2/7,2/7,3/7: Cavalry wins.
            r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(3, 3, 1, 0), 10);
            Assert.Equal(new[] { 4, 4, 2, 0 }, r.ClassTotals);
        }

        [Fact]
        public void LeafOrder_TierDescendingThenOrdinalId()
        {
            // Empire infantry leaves: e_inf_a (6), then e_inf_b, e_marine (5): T=10 -> 4, 3, 3
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(1, 0, 0, 0), 10);
            Assert.Equal(new[] { "e_inf_a", "e_inf_b", "e_marine" }, r.Lines[0].Select(l => l.TroopId).ToArray());
            Assert.Equal(new[] { 4, 3, 3 }, r.Lines[0].Select(l => l.Target).ToArray());
        }

        [Fact]
        public void DroppedClass_IsRenormalised()
        {
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "battania", Shares(20, 0, 20, 60), 40);
            Assert.Equal(new[] { 50, 0, 50, 0 }, r.EffectivePercent);
            Assert.Equal(new[] { 20, 0, 20, 0 }, r.ClassTotals);
            Assert.Equal(40, Total(r));
        }

        [Fact]
        public void EmptyResults_CarryTheRightReason()
        {
            ShareTestTree tree = ShareTestTree.Cultures();

            ShareResolution zero = ShareResolver.Resolve(tree, "empire", Shares(0, 0, 0, 0), 60);
            Assert.True(zero.IsEmpty);
            Assert.Equal(ShareEmptyReason.AllWeightsZero, zero.EmptyReason);
            Assert.Equal("all weights 0", zero.EmptyReasonText);

            ShareResolution unusable = ShareResolver.Resolve(tree, "battania", Shares(0, 0, 0, 80), 60);
            Assert.True(unusable.IsEmpty);
            Assert.Equal(ShareEmptyReason.NoUsableClass, unusable.EmptyReason);
            Assert.Equal("no usable class", unusable.EmptyReasonText);
            Assert.Equal(new[] { TroopClass.HorseArcher }, unusable.DroppedClasses.ToArray());

            ShareResolution size0 = ShareResolver.Resolve(tree, "empire", Shares(1, 0, 0, 0), 0);
            Assert.True(size0.IsEmpty);
            Assert.Equal(ShareEmptyReason.PlanSizeZero, size0.EmptyReason);
            Assert.Equal("plan size 0", size0.EmptyReasonText);
            Assert.Equal(new[] { 100, 0, 0, 0 }, size0.EffectivePercent);

            ShareResolution negative = ShareResolver.Resolve(tree, "empire", Shares(1, 0, 0, 0), -5);
            Assert.Equal(ShareEmptyReason.PlanSizeZero, negative.EmptyReason);

            ShareResolution unknownCulture = ShareResolver.Resolve(tree, "nowhere", Shares(1, 0, 0, 0), 30);
            Assert.True(unknownCulture.IsEmpty);
            Assert.Equal(ShareEmptyReason.NoUsableClass, unknownCulture.EmptyReason);

            Assert.True(ShareResolver.Resolve(null, "empire", Shares(1, 0, 0, 0), 30).IsEmpty);
            Assert.True(ShareResolver.Resolve(tree, "empire", null, 30).IsEmpty);
        }

        [Fact]
        public void ClassTotalBelowLeafCount_LeavesLeavesWithoutTarget_AndSaysSo()
        {
            // Battania has 4 infantry leaves; 10 percent of 30 = 3 troops.
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "battania", Shares(10, 0, 90, 0), 30);

            Assert.Equal(3, r.ClassTotals[0]);
            Assert.Equal(1, r.Plan.GetTarget("b_inf_a"));
            Assert.Equal(1, r.Plan.GetTarget("b_inf_b"));
            Assert.Equal(1, r.Plan.GetTarget("b_inf_c"));
            Assert.Equal(0, r.Plan.GetTarget("b_inf_d"));
            Assert.Equal(30, Total(r));
            Assert.Contains(r.Explanations, e => e == "muster shares: Infantry total 3 is below its 4 lines, no target for b_inf_d");
            Assert.Equal(4, r.Lines[0].Count);
            Assert.Equal(0, r.Lines[0][3].Target);
        }

        [Fact]
        public void OneLeafCulture_AndRootThatIsALeaf()
        {
            ShareTestTree tree = ShareTestTree.Cultures();

            ShareResolution solo = ShareResolver.Resolve(tree, "solo", Shares(50, 0, 50, 0), 24);
            Assert.Equal(24, solo.Plan.GetTarget("solo_cav"));
            Assert.Equal(new[] { TroopClass.Infantry }, solo.DroppedClasses.ToArray());

            ShareResolution rootLeaf = ShareResolver.Resolve(tree, "rootleaf", Shares(5, 0, 0, 0), 17);
            Assert.Equal(17, rootLeaf.Plan.GetTarget("rl_inf"));
        }

        [Fact]
        public void LineEndingInALeafOfAnotherClass_CountsByTheLeafClass()
        {
            // ShareTestTree roots are Infantry but lead to leaves of every class: the class is the leaf's.
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(0, 0, 0, 1), 9);
            Assert.Equal(9, r.Plan.GetTarget("e_ha"));
        }

        [Fact]
        public void IntermediateTroopsGetNoTarget()
        {
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "empire", Shares(1, 1, 1, 1), 40);
            Assert.Equal(0, r.Plan.GetTarget("empire_root"));
        }

        [Fact]
        public void ResultIsIndependentOfInputOrder_AndRepeatable()
        {
            ShareTestTree tree = ShareTestTree.Cultures();
            // Same leaves registered in a different order give the same plan.
            ShareTestTree shuffled = new ShareTestTree().AddCulture("empire",
                "e_ha", 5, TroopClass.HorseArcher, "e_cav", 6, TroopClass.Cavalry, "e_rng_b", 5, TroopClass.Ranged,
                "e_rng_a", 5, TroopClass.Ranged, "e_marine", 5, TroopClass.Infantry, "e_inf_b", 5, TroopClass.Infantry,
                "e_inf_a", 6, TroopClass.Infantry);

            ShareResolution a = ShareResolver.Resolve(tree, "empire", Shares(37, 29, 21, 13), 71);
            ShareResolution b = ShareResolver.Resolve(shuffled, "empire", Shares(37, 29, 21, 13), 71);
            ShareResolution c = ShareResolver.Resolve(tree, "empire", Shares(37, 29, 21, 13), 71);

            Assert.Equal(MusterPlanCodec.EncodeTargets(a.Plan), MusterPlanCodec.EncodeTargets(b.Plan));
            Assert.Equal(MusterPlanCodec.EncodeTargets(a.Plan), MusterPlanCodec.EncodeTargets(c.Plan));
        }

        [Fact]
        public void PerTroopTargetIsCappedAtMaxTarget()
        {
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), "solo", Shares(0, 0, 1, 0), 50000);
            Assert.Equal(MusterPlan.MaxTarget, r.Plan.GetTarget("solo_cav"));
        }

        [Theory]
        [InlineData(88, 10, 78)]
        [InlineData(88, 0, 88)]
        [InlineData(5, 10, 0)]
        [InlineData(-3, 0, 0)]
        [InlineData(20, -2, 20)]
        public void PlanSize_IsLimitMinusHeroes_NeverNegative(int limit, int heroes, int expected)
        {
            Assert.Equal(expected, ShareResolver.PlanSize(limit, heroes));
        }
    }
}
