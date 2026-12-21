using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class EquipPoolTests
    {
        // A main-party companion who qualifies; each test flips one fact.
        private static PoolHeroFacts Companion()
        {
            return new PoolHeroFacts
            {
                Alive = true, Active = true, Adult = true, InPlayerClan = true, EquipAuto = true, InMainParty = true,
            };
        }

        private static PoolHeroFacts Governor()
        {
            return new PoolHeroFacts
            {
                Alive = true, Active = true, Adult = true, InPlayerClan = true, EquipAuto = true,
                GovernorOfTown = true, GovernorInPlace = true, InPlayerTown = true,
            };
        }

        private static PoolHeroFacts Idle()
        {
            return new PoolHeroFacts
            {
                Alive = true, Active = true, Adult = true, InPlayerClan = true, EquipAuto = true, InPlayerTown = true,
            };
        }

        // ---- pool, share, ceiling ----

        [Theory]
        [InlineData(10, 10000, 1000)]
        [InlineData(1, 99, 0)]
        [InlineData(33, 1000, 330)]
        [InlineData(0, 10000, 0)]
        [InlineData(10, 0, 0)]
        [InlineData(10, -500, 0)]
        [InlineData(99, 10000, 5000)] // percent clamped to 50
        public void Pool_FloorOfPercentOfBasis(int percent, int basis, int expected)
        {
            Assert.Equal(expected, EquipPool.Pool(percent, basis));
        }

        [Fact]
        public void Pool_LargeBasis_NoOverflow()
        {
            Assert.Equal(int.MaxValue / 2, EquipPool.Pool(50, int.MaxValue));
        }

        [Theory]
        [InlineData(1000, 3, 333)]
        [InlineData(1000, 0, 0)]
        [InlineData(0, 3, 0)]
        [InlineData(2, 3, 0)]
        public void Share_FloorAndZeroWithoutRecipients(int pool, int n, int expected)
        {
            Assert.Equal(expected, EquipPool.Share(pool, n));
        }

        [Theory]
        [InlineData(100, 0, 400)]
        [InlineData(100, 250, 250)]
        [InlineData(100, 900, 400)]
        [InlineData(100, -1, 400)]
        [InlineData(0, 0, 0)]
        public void Ceiling_FourSharesLimitedByCapWhenPositive(int share, int cap, int expected)
        {
            Assert.Equal(expected, EquipPool.Ceiling(share, cap));
        }

        [Fact]
        public void CreditShare_BelowCeiling_Credits()
        {
            var a = new AllowanceAccount(0, false, 100, true);
            Assert.Equal(100, a.CreditShare(100, 400));
            Assert.Equal(200, a.Balance);
        }

        [Fact]
        public void CreditShare_TopsUpToCeiling()
        {
            var a = new AllowanceAccount(0, false, 350, true);
            Assert.Equal(50, a.CreditShare(100, 400));
            Assert.Equal(400, a.Balance);
        }

        [Fact]
        public void CreditShare_BalanceAboveCeiling_NoCreditNoClawback()
        {
            var a = new AllowanceAccount(0, false, 900, true);
            Assert.Equal(0, a.CreditShare(100, 400));
            Assert.Equal(900, a.Balance);
        }

        [Fact]
        public void CreditShare_IgnoresUnlimitedAndPercent()
        {
            var a = new AllowanceAccount(5, true, 0, true);
            Assert.Equal(100, a.CreditShare(100, 400));
            Assert.Equal(100, a.Balance);
        }

        [Fact]
        public void CreditShare_ZeroShare_NoCredit()
        {
            var a = new AllowanceAccount(0, false, 10, true);
            Assert.Equal(0, a.CreditShare(0, 0));
            Assert.Equal(10, a.Balance);
        }

        [Fact]
        public void CreditShare_NearIntMax_NoOverflow()
        {
            var a = new AllowanceAccount(0, false, int.MaxValue - 5, true);
            Assert.Equal(5, a.CreditShare(100, int.MaxValue));
            Assert.Equal(int.MaxValue, a.Balance);
        }

        [Fact]
        public void NoRecipients_PoolPositive_NothingCredited()
        {
            int pool = EquipPool.Pool(10, 10000);
            Assert.True(pool > 0);
            int n = EquipPool.CountRecipients(new List<PoolHeroFacts>());
            Assert.Equal(0, n);
            Assert.Equal(0, EquipPool.Share(pool, n));
        }

        [Fact]
        public void IncomeZeroOrLess_NobodyCredited()
        {
            int pool = EquipPool.Pool(20, -100);
            int share = EquipPool.Share(pool, 4);
            var a = new AllowanceAccount(0, false, 50, true);
            Assert.Equal(0, a.CreditShare(share, EquipPool.Ceiling(share, 0)));
            Assert.Equal(50, a.Balance);
        }

        // ---- spending gate, unlimited, settings copy ----

        [Fact]
        public void MaySpend_OnlyWhenPoolIsOn()
        {
            Assert.False(EquipPool.MaySpend(0));
            Assert.True(EquipPool.MaySpend(1));
        }

        [Fact]
        public void OldSave_NonLeaderFivePercent_NoCreditBalanceKept_SpendBlocked()
        {
            var a = new AllowanceAccount(5, false, 300, true);
            int pool = EquipPool.Pool(0, 10000);
            int share = EquipPool.Share(pool, 3);
            Assert.Equal(0, a.CreditShare(share, EquipPool.Ceiling(share, 0)));
            Assert.Equal(300, a.Balance);
            Assert.False(EquipPool.MaySpend(0));
        }

        [Fact]
        public void PoolBudget_IgnoresUnlimited()
        {
            var a = new AllowanceAccount(0, true, 200, true);
            Assert.Equal(200, a.PoolBudget(10000, 5000));
            Assert.Equal(0, a.PoolBudget(5000, 5000));
            Assert.Equal(10000, a.AvailableBudget(15000, 5000)); // the leader path is unchanged
        }

        [Fact]
        public void ClearUnlimited_DropsFlagOnce()
        {
            var a = new AllowanceAccount(0, true, 40, true);
            Assert.True(a.ClearUnlimited());
            Assert.False(a.Unlimited);
            Assert.False(a.ClearUnlimited());
            Assert.Equal(40, a.Balance);
        }

        [Fact]
        public void SettingsCopy_ChangesOnlyTheCap_StaticUntouched()
        {
            var shared = new ShoppingSettings { MaxShareOfBudgetPerItem = 0.40, ImprovementMargin = 0.2, BuyHorseIfNone = false, MinRidingForFirstHorse = 55, UseOwnLootFirst = false };
            ShoppingSettings copy = shared.WithMaxShareOfBudgetPerItem(EquipPool.PerItemShare);
            Assert.NotSame(shared, copy);
            Assert.Equal(1.0, copy.MaxShareOfBudgetPerItem);
            Assert.Equal(0.2, copy.ImprovementMargin);
            Assert.False(copy.BuyHorseIfNone);
            Assert.Equal(55, copy.MinRidingForFirstHorse);
            Assert.False(copy.UseOwnLootFirst);
            Assert.Equal(0.40, shared.MaxShareOfBudgetPerItem);
        }

        // ---- recipients (N) ----

        [Fact]
        public void Recipient_ThreeKinds()
        {
            Assert.True(EquipPool.IsRecipient(Companion()));
            Assert.True(EquipPool.IsRecipient(Governor()));
            Assert.True(EquipPool.IsRecipient(Idle()));
        }

        [Fact]
        public void NotRecipient_BaseFacts()
        {
            var cases = new List<PoolHeroFacts>();
            PoolHeroFacts f;
            f = Companion(); f.Alive = false; cases.Add(f);
            f = Companion(); f.Active = false; cases.Add(f);
            f = Companion(); f.Adult = false; cases.Add(f);
            f = Companion(); f.Prisoner = true; cases.Add(f);
            f = Companion(); f.InPlayerClan = false; cases.Add(f);   // dismissed: Clan null
            f = Companion(); f.IsPlayerHero = true; cases.Add(f);
            f = Companion(); f.IsOwnPartyLeader = true; cases.Add(f);
            f = Companion(); f.EquipAuto = false; cases.Add(f);
            f = Companion(); f.HasEntry = true; f.EntryShopsOnOwn = false; cases.Add(f);
            foreach (PoolHeroFacts c in cases)
            {
                Assert.False(EquipPool.IsRecipient(c));
            }
        }

        [Fact]
        public void Entry_ShopsOnOwnOn_StillRecipient()
        {
            PoolHeroFacts f = Companion();
            f.HasEntry = true;
            f.EntryShopsOnOwn = true;
            Assert.True(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void CastleGovernor_NotInN()
        {
            PoolHeroFacts f = Governor();
            f.GovernorOfTown = false;
            f.GovernorOfCastle = true;
            f.InPlayerTown = false;
            Assert.False(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void GovernorNotYetArrived_NotInN()
        {
            PoolHeroFacts f = Governor();
            f.GovernorInPlace = false;
            f.InPlayerTown = false;
            Assert.False(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void OtherClanPartyMember_NotInN()
        {
            PoolHeroFacts f = Idle();
            f.HasOtherParty = true;
            Assert.False(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void GarrisonPartyHero_NotIdle_NotInN()
        {
            // The AI hero sits in a GarrisonParty of a player town: has a party, so never idle.
            PoolHeroFacts f = Idle();
            f.HasOtherParty = true;
            f.InPlayerTown = true;
            Assert.False(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void Traveller_NoPartyNoSettlement_NotInN()
        {
            PoolHeroFacts f = Idle();
            f.InPlayerTown = false;
            Assert.False(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void CastleBoundIdle_NotInN()
        {
            PoolHeroFacts f = Idle();
            f.InPlayerTown = false; // in a castle (or a foreign town)
            Assert.False(EquipPool.IsRecipient(f));
        }

        [Fact]
        public void BattleSiegeLowPurse_AreNotFacts_HeroStaysInN()
        {
            // Transient states have no field in PoolHeroFacts: the same stable facts give the same answer.
            Assert.True(EquipPool.IsRecipient(Companion()));
            Assert.True(EquipPool.IsRecipient(Governor()));
        }

        [Fact]
        public void CountRecipients_CountsOnlyRecipients()
        {
            PoolHeroFacts dead = Companion();
            dead.Alive = false;
            PoolHeroFacts castle = Governor();
            castle.GovernorOfTown = false;
            castle.GovernorOfCastle = true;
            Assert.Equal(3, EquipPool.CountRecipients(new[] { Companion(), Governor(), Idle(), dead, castle, null }));
        }

        // ---- sweep ----

        [Fact]
        public void Sweep_Dead_Cleared()
        {
            Assert.Equal(PoolSweepAction.Clear, EquipPool.Sweep(false, true, true));
        }

        [Fact]
        public void Sweep_Dismissed_DefaultShape_Removed()
        {
            Assert.Equal(PoolSweepAction.Remove, EquipPool.Sweep(true, false, true));
        }

        [Fact]
        public void Sweep_Dismissed_NonDefaultShape_ClearedAndKept()
        {
            Assert.Equal(PoolSweepAction.Clear, EquipPool.Sweep(true, false, false));
        }

        [Fact]
        public void Sweep_StillInClan_KeepsBalance_ForEveryAbsence()
        {
            // prisoner, traveller, other-party member, castle-bound, wounded, becoming a leader, ShopsOnOwn off:
            // none of them is a sweep input, the hero is alive and in the clan, so the balance stays.
            Assert.Equal(PoolSweepAction.Keep, EquipPool.Sweep(true, true, true));
            Assert.Equal(PoolSweepAction.Keep, EquipPool.Sweep(true, true, false));
        }

        [Fact]
        public void BecomingLeader_NotRecipient_ButLeftoverKept()
        {
            PoolHeroFacts f = Companion();
            f.IsOwnPartyLeader = true;
            Assert.False(EquipPool.IsRecipient(f));
            Assert.Equal(PoolSweepAction.Keep, EquipPool.Sweep(true, true, false));
        }

        [Fact]
        public void IsDefaultShaped_Rules()
        {
            Assert.True(EquipPool.IsDefaultShaped(new AllowanceAccount(0, false, 30, true), false));
            Assert.False(EquipPool.IsDefaultShaped(new AllowanceAccount(5, false, 0, true), false));
            Assert.False(EquipPool.IsDefaultShaped(new AllowanceAccount(0, true, 0, true), false));
            Assert.False(EquipPool.IsDefaultShaped(new AllowanceAccount(0, false, 0, true), true));
            Assert.False(EquipPool.IsDefaultShaped(null, false));
        }
    }
}
