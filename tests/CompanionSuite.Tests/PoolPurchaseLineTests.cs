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

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        public void IsPurchase_NeedsAnItemInASlot(int itemsInSlots, bool expected)
        {
            Assert.Equal(expected, PoolPurchaseLine.IsPurchase(itemsInSlots));
        }

        [Theory]
        [InlineData(1050, 150, 1200)]
        [InlineData(300, 0, 300)]
        [InlineData(-20, 0, 0)]
        public void PriceFor_NetPlusResale_MatchesTheBalanceChange(int purseSpent, int resale, int price)
        {
            Assert.Equal(price, PoolPurchaseLine.PriceFor(purseSpent, resale));
            Assert.Equal(System.Math.Max(0, purseSpent), System.Math.Max(0, PoolPurchaseLine.PriceFor(purseSpent, resale) - resale));
        }

        [Fact]
        public void Format_NoResale_NetEqualsPrice()
        {
            PoolPurchase p = Sample(PoolPath.Idle);
            p.Resale = 0;
            Assert.Contains("price 1200, resale 0, net 1200", PoolPurchaseLine.Format(p));
        }

        [Fact]
        public void Format_PreferenceDecidedPick_IsNamedAtTheEnd()
        {
            PoolPurchase p = Sample(PoolPath.MainParty);
            Assert.DoesNotContain("preference", PoolPurchaseLine.Format(p));

            p.Preference = "melee=Auto, polearm=Auto, armor=Light";
            Assert.EndsWith(" | preference melee=Auto, polearm=Auto, armor=Light", PoolPurchaseLine.Format(p));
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

        [Fact]
        public void IdleLine_CarriesTownAndStep()
        {
            string line = PoolPurchaseLine.Format(Sample(PoolPath.Idle));
            Assert.StartsWith("[pool] Arwen | path idle in Sargot, step Body, ", line);
        }

        [Theory]
        [InlineData(false, true, true)]    // leader, market: keeps the equip line
        [InlineData(false, false, true)]   // leader, loot
        [InlineData(true, false, true)]    // pool path, loot: keeps the equip line
        [InlineData(true, true, false)]    // pool path, market: [pool] line instead
        public void WritesEquipLine_OnlyNotForPoolMarketBuys(bool poolFunded, bool fromMarket, bool expected)
        {
            Assert.Equal(expected, PoolPurchaseLine.WritesEquipLine(poolFunded, fromMarket));
        }

        [Fact]
        public void PoolSettingsCopy_HasFullCap_LeaderSettingsKeepForty()
        {
            var shared = new CompanionSuite.Shopping.ShoppingSettings();
            Assert.Equal(0.40, shared.MaxShareOfBudgetPerItem, 6);
            CompanionSuite.Shopping.ShoppingSettings pool = shared.WithMaxShareOfBudgetPerItem(EquipPool.PerItemShare);
            Assert.Equal(1.0, pool.MaxShareOfBudgetPerItem, 6);
            Assert.Equal(0.40, shared.MaxShareOfBudgetPerItem, 6);
        }
    }
}
