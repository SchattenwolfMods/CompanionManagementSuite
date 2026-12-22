using CompanionSuite.Core;
using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class HeroShoppingRulesTests
    {
        [Fact]
        public void Toggle_flips_the_pool_state_and_a_hero_without_an_entry_counts_as_on()
        {
            Assert.True(HeroShoppingRules.PoolShopsOn(false, false));
            Assert.True(HeroShoppingRules.PoolShopsOn(true, true));
            Assert.False(HeroShoppingRules.PoolShopsOn(true, false));
            Assert.False(HeroShoppingRules.ShopsAfterToggle(false, false));
            Assert.False(HeroShoppingRules.ShopsAfterToggle(true, true));
            Assert.True(HeroShoppingRules.ShopsAfterToggle(true, false));
        }

        [Fact]
        public void The_pool_row_is_for_eligible_non_leaders_only()
        {
            Assert.True(HeroShoppingRules.ShowsPoolRow(true, false));
            Assert.False(HeroShoppingRules.ShowsPoolRow(true, true));
            Assert.False(HeroShoppingRules.ShowsPoolRow(false, false));
            Assert.False(HeroShoppingRules.ShowsPoolRow(false, true));
        }

        [Fact]
        public void A_main_party_companion_buys_on_town_entry_others_daily_castle_governors_never()
        {
            Assert.Equal(PoolShopPlace.TownEntry, HeroShoppingRules.ShopPlaceFor(true, false));
            Assert.Equal(PoolShopPlace.TownEntry, HeroShoppingRules.ShopPlaceFor(true, true));
            Assert.Equal(PoolShopPlace.DailyVisit, HeroShoppingRules.ShopPlaceFor(false, false));
            Assert.Equal(PoolShopPlace.CastleExcluded, HeroShoppingRules.ShopPlaceFor(false, true));
        }

        [Fact]
        public void A_castle_governor_is_told_he_is_excluded_even_with_the_pool_off()
        {
            Assert.Equal(ShoppingNote.CastleExcluded,
                HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.BalanceEmpty, 5, 0, PoolShopPlace.CastleExcluded));
            Assert.Equal(ShoppingNote.CastleExcluded,
                HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.None, 0, 0, PoolShopPlace.CastleExcluded));
        }

        [Fact]
        public void Pool_note_is_pool_off_at_zero_percent_whatever_else_applies()
        {
            Assert.Equal(ShoppingNote.PoolOff, HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.None, 0, 500, PoolShopPlace.TownEntry));
            Assert.Equal(ShoppingNote.PoolOff, HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.BalanceEmpty, 0, 0, PoolShopPlace.TownEntry));
            Assert.Equal(ShoppingNote.BalanceEmpty, HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.BalanceEmpty, 5, 500, PoolShopPlace.TownEntry));
            Assert.Equal(ShoppingNote.WeeklyZero, HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.BalanceEmpty, 5, 0, PoolShopPlace.TownEntry));
            Assert.Equal(ShoppingNote.None, HeroShoppingRules.PoolNoteFor(MainPartyShoppingSkip.None, 5, 500, PoolShopPlace.TownEntry));
        }

        [Fact]
        public void Note_shows_only_reasons_the_player_can_act_on()
        {
            Assert.Equal(ShoppingNote.AutoEquipOff, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.AutoEquipNotAuto, 1000));
            Assert.Equal(ShoppingNote.ReserveReached, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.ReserveReached, 1000));
            Assert.Equal(ShoppingNote.BalanceEmpty, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.BalanceEmpty, 1000));
            Assert.Equal(ShoppingNote.WeeklyZero, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.BalanceEmpty, 0));
            Assert.Equal(ShoppingNote.None, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.None, 1000));
            Assert.Equal(ShoppingNote.None, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.NoAccount, 0));
            Assert.Equal(ShoppingNote.None, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.SelfShoppingOff, 0));
            Assert.Equal(ShoppingNote.None, HeroShoppingRules.NoteFor(MainPartyShoppingSkip.SwitchOff, 0));
        }
    }
}
