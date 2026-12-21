using CompanionSuite.Allowance;
using Xunit;

namespace CompanionSuite.Tests
{
    public class PoolPurchaseLineTests
    {
        private static PoolPurchase Sample(PoolPath path)
        {
            return new PoolPurchase
            {
                Hero = "Arwen", Path = path, Town = "Sargot", Step = "Body", Slot = "Body",
                OldItem = "Rags", NewItem = "Mail Hauberk", Price = 1200, Resale = 150,
                ShareBefore = 900, ShareAfter = 150, PurseBefore = 20000, PurseAfter = 18950,
            };
        }

        [Fact]
        public void Format_CarriesEveryField()
        {
            string line = PoolPurchaseLine.Format(Sample(PoolPath.MainParty));
            Assert.Equal("[pool] Arwen | path main party in Sargot, step Body, Body Rags -> Mail Hauberk"
                + " | price 1200, resale 150, net 1050 | share balance 900 -> 150, purse 20000 -> 18950", line);
        }

        [Theory]
        [InlineData(PoolPath.MainParty, "main party")]
        [InlineData(PoolPath.Governor, "governor")]
        [InlineData(PoolPath.Idle, "idle")]
        public void PathLabel_ThreeWay(PoolPath path, string label)
        {
            Assert.Equal(label, PoolPurchaseLine.PathLabel(path));
            Assert.Contains("path " + label + " in", PoolPurchaseLine.Format(Sample(path)));
        }

        [Fact]
        public void Format_NoResale_NetEqualsPrice()
        {
            PoolPurchase p = Sample(PoolPath.Idle);
            p.Resale = 0;
            Assert.Contains("price 1200, resale 0, net 1200", PoolPurchaseLine.Format(p));
        }

        [Fact]
        public void Format_EmptySlot_ShowsEmpty()
        {
            PoolPurchase p = Sample(PoolPath.Governor);
            p.OldItem = null;
            Assert.Contains("Body (empty) -> Mail Hauberk", PoolPurchaseLine.Format(p));
        }

        [Fact]
        public void Format_NetSale_NegativeNet()
        {
            PoolPurchase p = Sample(PoolPath.Governor);
            p.Price = 100;
            p.Resale = 300;
            Assert.Contains("net -200", PoolPurchaseLine.Format(p));
        }
    }
}
