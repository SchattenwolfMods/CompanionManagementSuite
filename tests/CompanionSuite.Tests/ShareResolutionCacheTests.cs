using System.Linq;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ShareResolutionCacheTests
    {
        private const string Text = "Infantry=50;Ranged=30;Cavalry=20";

        [Fact]
        public void SameKey_ReturnsTheSameInstance()
        {
            var cache = new ShareResolutionCache();
            ShareTestTree tree = ShareTestTree.Cultures();
            ShareResolveChange change;

            ShareResolution first = cache.Resolve("hero1", tree, "empire", Text, 60, out change);
            Assert.Equal(ShareResolveChange.First, change);

            ShareResolution second = cache.Resolve("hero1", tree, "empire", Text, 60, out change);
            Assert.Equal(ShareResolveChange.None, change);
            Assert.Same(first, second);
            Assert.Same(first.Plan, second.Plan);
            Assert.Equal(60, first.Plan.Targets.Values.Sum());
        }

        [Fact]
        public void ChangeOfSize_Recomputes()
        {
            var cache = new ShareResolutionCache();
            ShareTestTree tree = ShareTestTree.Cultures();
            ShareResolveChange change;
            ShareResolution a = cache.Resolve("h", tree, "empire", Text, 60, out change);
            ShareResolution b = cache.Resolve("h", tree, "empire", Text, 70, out change);

            Assert.Equal(ShareResolveChange.Size, change);
            Assert.NotSame(a, b);
            Assert.Equal(70, b.Plan.Targets.Values.Sum());
        }

        [Fact]
        public void ChangeOfSharesText_Recomputes()
        {
            var cache = new ShareResolutionCache();
            ShareTestTree tree = ShareTestTree.Cultures();
            ShareResolveChange change;
            ShareResolution a = cache.Resolve("h", tree, "empire", Text, 60, out change);
            ShareResolution b = cache.Resolve("h", tree, "empire", "Infantry=100", 60, out change);

            Assert.Equal(ShareResolveChange.Shares, change);
            Assert.NotSame(a, b);
            Assert.Equal(0, b.Plan.GetTarget("e_cav"));
        }

        [Fact]
        public void ChangeOfCulture_Recomputes()
        {
            var cache = new ShareResolutionCache();
            ShareTestTree tree = ShareTestTree.Cultures();
            ShareResolveChange change;
            cache.Resolve("h", tree, "empire", Text, 60, out change);
            ShareResolution b = cache.Resolve("h", tree, "battania", Text, 60, out change);

            Assert.Equal(ShareResolveChange.Culture, change);
            Assert.Equal("battania", b.Plan.CultureId);
        }

        [Fact]
        public void ChangeOfTreeInstance_Recomputes()
        {
            var cache = new ShareResolutionCache();
            ShareResolveChange change;
            cache.Resolve("h", ShareTestTree.Cultures(), "empire", Text, 60, out change);
            cache.Resolve("h", ShareTestTree.Cultures(), "empire", Text, 60, out change);

            Assert.Equal(ShareResolveChange.Tree, change);
        }

        [Fact]
        public void TwoLeaders_DoNotShareEntries()
        {
            var cache = new ShareResolutionCache();
            ShareTestTree tree = ShareTestTree.Cultures();
            ShareResolveChange change;
            ShareResolution a = cache.Resolve("a", tree, "empire", Text, 60, out change);
            ShareResolution b = cache.Resolve("b", tree, "empire", Text, 60, out change);
            Assert.Equal(ShareResolveChange.First, change);
            Assert.NotSame(a, b);

            // a leader's entry survives the other leader's calls
            ShareResolution a2 = cache.Resolve("a", tree, "empire", Text, 60, out change);
            Assert.Equal(ShareResolveChange.None, change);
            Assert.Same(a, a2);
        }

        [Fact]
        public void Forget_DropsTheEntry()
        {
            var cache = new ShareResolutionCache();
            ShareTestTree tree = ShareTestTree.Cultures();
            ShareResolveChange change;
            cache.Resolve("h", tree, "empire", Text, 60, out change);
            cache.Forget("h");
            cache.Resolve("h", tree, "empire", Text, 60, out change);
            Assert.Equal(ShareResolveChange.First, change);
        }

        [Fact]
        public void MalformedSharesText_GivesEmptyResolution()
        {
            var cache = new ShareResolutionCache();
            ShareResolveChange change;
            ShareResolution r = cache.Resolve("h", ShareTestTree.Cultures(), "empire", "Infantry=-4", 60, out change);
            Assert.True(r.IsEmpty);
            Assert.Equal(ShareEmptyReason.AllWeightsZero, r.EmptyReason);
        }
    }
}
