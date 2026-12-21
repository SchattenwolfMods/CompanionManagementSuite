using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class EquipPoolRoundTests
    {
        private static PoolHeroFacts Companion()
        {
            return new PoolHeroFacts
            {
                Alive = true, Active = true, Adult = true, InPlayerClan = true, EquipAuto = true, InMainParty = true,
            };
        }

        private static PoolEntry Entry(PoolHeroFacts facts, AllowanceAccount account = null)
        {
            return new PoolEntry { Facts = facts, Account = account };
        }

        // ---- the round ----

        [Fact]
        public void Run_SplitsPoolEquallyAndCreatesEntriesWithPercentZero()
        {
            var a = Entry(Companion());
            var b = Entry(Companion());
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { a, b });
            Assert.Equal(1000, r.Pool);
            Assert.Equal(2, r.Recipients);
            Assert.Equal(500, r.Share);
            Assert.Equal(2000, r.Ceiling);
            Assert.Equal(1000, r.Credited);
            Assert.True(a.Created);
            Assert.Equal(0, a.Account.Percent);
            Assert.False(a.Account.Unlimited);
            Assert.True(a.Account.ShopsOnOwn);
            Assert.Equal(500, a.Account.Balance);
            Assert.True(a.NeedsSave);
        }

        [Fact]
        public void CreateForPool_IsNotTheLeaderDefault()
        {
            AllowanceAccount acc = EquipPoolRound.CreateForPool();
            Assert.Equal(0, acc.Percent);
            Assert.Equal(0, acc.Balance);
            Assert.Equal(0, EquipPoolRound.DefaultPercentFor(false, 5));
            Assert.Equal(5, EquipPoolRound.DefaultPercentFor(true, 5));
        }

        [Fact]
        public void Run_Leader_IsNotTouched()
        {
            PoolHeroFacts leader = Companion();
            leader.IsOwnPartyLeader = true;
            var acc = new AllowanceAccount(10, false, 70, true);
            var e = Entry(leader, acc);
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { e, Entry(Companion()) });
            Assert.Equal(1, r.Recipients);
            Assert.Equal(70, acc.Balance);
            Assert.False(e.NeedsSave);
        }

        [Fact]
        public void Run_GarrisonPartyAndCastleGovernorAndDismissed_NotInN()
        {
            PoolHeroFacts garrison = Companion();
            garrison.InMainParty = false;
            garrison.HasOtherParty = true;
            garrison.InPlayerTown = true;
            PoolHeroFacts castle = Companion();
            castle.InMainParty = false;
            castle.GovernorOfCastle = true;
            castle.GovernorInPlace = true;
            PoolHeroFacts dismissed = Companion();
            dismissed.InPlayerClan = false;
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 0,
                new List<PoolEntry> { Entry(garrison), Entry(castle), Entry(dismissed), Entry(Companion()) });
            Assert.Equal(1, r.Recipients);
            Assert.Equal(1000, r.Share);
        }

        [Fact]
        public void Run_BalanceAboveCeiling_NoCreditNoClawback()
        {
            var acc = new AllowanceAccount(0, false, 5000, true);
            var e = Entry(Companion(), acc);
            EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { e });
            Assert.Equal(5000, acc.Balance);
            Assert.Equal(0, e.Credited);
            Assert.False(e.NeedsSave);
        }

        [Fact]
        public void Run_CapLimitsCeiling()
        {
            var acc = new AllowanceAccount(0, false, 400, true);
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 500, new List<PoolEntry> { Entry(Companion(), acc) });
            Assert.Equal(500, r.Ceiling);
            Assert.Equal(500, acc.Balance);
        }

        [Fact]
        public void Run_NoRecipients_PoolPositive_NothingStored()
        {
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry>());
            Assert.Equal(1000, r.Pool);
            Assert.Equal(0, r.Credited);
            Assert.Equal("N = 0", r.Variant);
            Assert.Equal("pool P 10% | basis 10000 | pool 1000 | heroes 0 | share 0 | ceiling 0 | credited 0 | N = 0", r.Summary());
        }

        [Fact]
        public void Run_IncomeZeroOrLess_NobodyCredited_ExistingKept()
        {
            var acc = new AllowanceAccount(0, false, 90, true);
            var fresh = Entry(Companion());
            PoolRoundResult r = EquipPoolRound.Run(10, -400, 0, new List<PoolEntry> { Entry(Companion(), acc), fresh });
            Assert.Equal("income <= 0", r.Variant);
            Assert.Equal(90, acc.Balance);
            Assert.Null(fresh.Account);
            Assert.False(fresh.NeedsSave);
        }

        [Fact]
        public void Run_PercentZero_Off_NoCredit_BalanceKept_OldFivePercentIgnored()
        {
            var old = new AllowanceAccount(5, false, 300, true);
            PoolRoundResult r = EquipPoolRound.Run(0, 10000, 0, new List<PoolEntry> { Entry(Companion(), old) });
            Assert.Equal("P = 0 (off)", r.Variant);
            Assert.Equal(300, old.Balance);
            Assert.Equal(0, r.Credited);
            Assert.False(EquipPool.MaySpend(0));
        }

        [Fact]
        public void Run_OldFivePercent_PoolOn_CreditsShareNotPercent()
        {
            var old = new AllowanceAccount(5, false, 0, true);
            EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { Entry(Companion(), old) });
            Assert.Equal(1000, old.Balance); // the share, not 5 % of 10000
            Assert.Equal(5, old.Percent);
        }

        [Fact]
        public void Run_UnlimitedOnIdlePartylessHero_Kept_ButStillCredited()
        {
            PoolHeroFacts idle = new PoolHeroFacts
            {
                Alive = true, Active = true, Adult = true, InPlayerClan = true, EquipAuto = true, InPlayerTown = true,
            };
            var acc = new AllowanceAccount(0, true, 10, true);
            var e = Entry(idle, acc);
            EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { e });
            Assert.True(acc.Unlimited);
            Assert.False(e.UnlimitedCleared);
            Assert.True(e.Credited > 0);
        }

        [Fact]
        public void ClearsUnlimited_OnlyMainPartyAndGovernors()
        {
            Assert.True(EquipPool.ClearsUnlimited(Companion()));
            Assert.True(EquipPool.ClearsUnlimited(new PoolHeroFacts { GovernorOfTown = true }));
            Assert.True(EquipPool.ClearsUnlimited(new PoolHeroFacts { GovernorOfCastle = true }));
            Assert.False(EquipPool.ClearsUnlimited(new PoolHeroFacts { InPlayerTown = true }));
            Assert.False(EquipPool.ClearsUnlimited(null));
        }

        [Theory]
        [InlineData(0, false, 5, 5)]
        [InlineData(0, true, 5, 0)]
        [InlineData(3, false, 5, 3)]
        [InlineData(0, false, 0, 0)]
        public void PercentOnBecomingLeader_LiftsOnlyPoolShapedAccounts(int percent, bool unlimited, int leaderDefault, int expected)
        {
            Assert.Equal(expected, EquipPoolRound.PercentOnBecomingLeader(percent, unlimited, leaderDefault));
        }

        [Fact]
        public void Run_UnlimitedOnNonLeader_Cleared()
        {
            var acc = new AllowanceAccount(0, true, 10, true);
            var e = Entry(Companion(), acc);
            EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { e });
            Assert.False(acc.Unlimited);
            Assert.True(e.UnlimitedCleared);
        }

        [Fact]
        public void Run_ShopsOnOwnOff_StaysOut_EntryUntouched()
        {
            var acc = new AllowanceAccount(0, false, 40, false);
            PoolHeroFacts f = Companion();
            f.HasEntry = true;
            f.EntryShopsOnOwn = false;
            var e = Entry(f, acc);
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { e });
            Assert.Equal(0, r.Recipients);
            Assert.Equal(40, acc.Balance);
        }

        [Fact]
        public void Run_NullEntriesTolerated()
        {
            PoolRoundResult r = EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { null, Entry(Companion()) });
            Assert.Equal(1, r.Recipients);
            Assert.Equal(0, EquipPoolRound.Run(10, 10000, 0, null).Recipients);
        }

        // ---- leader regression ----

        [Fact]
        public void LeaderCredit_UnchangedByThePool()
        {
            // The leader path is CreditWeekly / CreditAll; the pool round must not alter it (same inputs, same amounts).
            var a = new AllowanceAccount(10, false, 0, true);
            var b = new AllowanceAccount(5, false, 100, true);
            PaydayResult r = AllowancePayday.CreditAll(new[] { a, b }, 10000, 0);
            Assert.Equal(1000, a.Balance);
            Assert.Equal(600, b.Balance);
            Assert.Equal(1500, r.TotalCredited);
            Assert.Equal(2, r.Recipients);
        }

        [Fact]
        public void LeaderAndPoolCredit_DoNotInterfere()
        {
            var leader = new AllowanceAccount(10, false, 0, true);
            var pooled = new AllowanceAccount(0, false, 0, true);
            AllowancePayday.CreditAll(new[] { leader }, 10000, 0);
            EquipPoolRound.Run(10, 10000, 0, new List<PoolEntry> { Entry(Companion(), pooled) });
            Assert.Equal(1000, leader.Balance);
            Assert.Equal(1000, pooled.Balance);
        }

        [Fact]
        public void Settings_PoolCopy_LeavesSharedCapAtDefault()
        {
            var shared = new ShoppingSettings();
            Assert.Equal(0.40, shared.MaxShareOfBudgetPerItem);
            shared.WithMaxShareOfBudgetPerItem(EquipPool.PerItemShare);
            Assert.Equal(0.40, shared.MaxShareOfBudgetPerItem);
        }

        // ---- sweep ----

        [Fact]
        public void Sweep_DismissedHero_DefaultEntryRemoved_NonDefaultCleared()
        {
            var plain = new AllowanceAccount(0, false, 120, true);
            var former = new AllowanceAccount(8, false, 120, true);
            Assert.Equal(PoolSweepAction.Remove, EquipPool.Sweep(true, false, EquipPool.IsDefaultShaped(plain, false)));
            Assert.Equal(PoolSweepAction.Clear, EquipPool.Sweep(true, false, EquipPool.IsDefaultShaped(former, false)));
            Assert.Equal(PoolSweepAction.Clear, EquipPool.Sweep(true, false, EquipPool.IsDefaultShaped(plain, true)));
        }

        [Fact]
        public void Sweep_ShopsOnOwnOff_AbsentHeroKeepsEntry_ButLeavingTheClanStillRemoves()
        {
            var optOut = new AllowanceAccount(0, false, 50, false);
            Assert.Equal(PoolSweepAction.Keep, EquipPool.Sweep(true, true, EquipPool.IsDefaultShaped(optOut, false)));
            Assert.Equal(PoolSweepAction.Remove, EquipPool.Sweep(true, false, EquipPool.IsDefaultShaped(optOut, false)));
        }

        // ---- autonomous is leader-only (N1) ----

        [Fact]
        public void Autonomous_OnlyLeaders()
        {
            Assert.True(AutonomousMode.IsAvailableFor(true));
            Assert.False(AutonomousMode.IsAvailableFor(false));
        }

        [Fact]
        public void Autonomous_NonLeaderAccountCouldNeverBeOn()
        {
            // Why N1 exists: a pool account has percent 0, so IsOn can never be true for it.
            AllowanceAccount pool = EquipPoolRound.CreateForPool();
            Assert.False(AutonomousMode.IsOn(pool.Percent, pool.Unlimited, AutomationLevel.Auto, pool.ShopsOnOwn));
        }

        // ---- the saved percent ----

        [Theory]
        [InlineData(-5, 0)]
        [InlineData(0, 0)]
        [InlineData(25, 25)]
        [InlineData(50, 50)]
        [InlineData(51, 50)]
        [InlineData(int.MaxValue, 50)]
        public void PoolPercent_OutOfRangeIsClamped(int stored, int expected)
        {
            Assert.Equal(expected, EquipPool.ClampPercent(stored));
        }
    }
}
