using System.Collections.Generic;
using CompanionSuite.Equip;
using Xunit;

namespace CompanionSuite.Tests
{
    public class CaptainEstimateTests
    {
        private static CaptainCandidate Foot(double power, bool leader = false) => new CaptainCandidate(power, false, leader);

        private static CaptainCandidate Rider(double power) => new CaptainCandidate(power, true, false);

        private static Dictionary<BannerBucket, int> Troops(int infantry, int ranged = 0, int cavalry = 0) =>
            new Dictionary<BannerBucket, int>
            {
                { BannerBucket.Infantry, infantry },
                { BannerBucket.Ranged, ranged },
                { BannerBucket.Cavalry, cavalry },
            };

        private static string Run(int target, BannerBucket wanted, Dictionary<BannerBucket, int> troops, params CaptainCandidate[] heroes) =>
            CaptainEstimate.Estimate(heroes, target, troops, wanted, false);

        [Fact]
        public void StrongestFootHeroTakesTheLargestFootFormation()
        {
            Assert.Equal("likely yes", Run(1, BannerBucket.Infantry, Troops(10, 5), Foot(1), Foot(2)));
            Assert.Equal("likely no", Run(0, BannerBucket.Infantry, Troops(10, 5), Foot(1), Foot(2)));
            Assert.Equal("likely yes", Run(0, BannerBucket.Ranged, Troops(10, 5), Foot(1), Foot(2)));
        }

        [Fact]
        public void LeaderPicksBeforeAStrongerHero()
        {
            Assert.Equal("likely no", Run(1, BannerBucket.Infantry, Troops(10), Foot(1, true), Foot(9)));
            Assert.Equal("likely yes", Run(0, BannerBucket.Infantry, Troops(10), Foot(1, true), Foot(9)));
        }

        [Fact]
        public void MountStateDecidesWhichFormationsCount()
        {
            Assert.Equal("likely yes", Run(1, BannerBucket.Cavalry, Troops(10, 0, 3), Foot(9), Rider(1)));
            Assert.Equal("likely no", Run(0, BannerBucket.Cavalry, Troops(10), Rider(1)));
        }

        [Fact]
        public void HeroOutsideTheListCaptainsNothing()
        {
            Assert.Equal("likely no", Run(-1, BannerBucket.Infantry, Troops(10), Foot(1)));
        }

        [Theory]
        [InlineData(true, 20, true)]
        [InlineData(true, 19, false)]
        [InlineData(false, 200, false)]
        public void OrderOfBattleNeedsAPlayerLedBattleWithEnoughTroops(bool playerLeads, int troops, bool expected)
        {
            Assert.Equal(expected, CaptainEstimate.UsesOrderOfBattle(playerLeads, troops));
        }

        [Fact]
        public void OrderOfBattleMakesTheCaptainUnknown()
        {
            Assert.Equal("unknown (order of battle)",
                CaptainEstimate.Estimate(new[] { Foot(1) }, 0, Troops(30), BannerBucket.Infantry, true));
        }
    }
}
