using System;
using System.Collections.Generic;
using CompanionSuite.Allowance;
using Xunit;

namespace CompanionSuite.Tests
{
    public class AllowanceAccountTests
    {
        // Weekly net income used by the credit tests: 1 % of it is 100 gold.
        private const int Basis = 10000;

        private static AllowanceAccount Account(int weekly = 0, bool unlimited = false, int balance = 0, bool shops = false)
        {
            return new AllowanceAccount(weekly, unlimited, balance, shops);
        }

        // ---- construction and clamping ----

        [Fact]
        public void Constructor_StoresValues()
        {
            var a = Account(10, true, 250, true);
            Assert.Equal(10, a.Percent);
            Assert.True(a.Unlimited);
            Assert.Equal(250, a.Balance);
            Assert.True(a.ShopsOnOwn);
        }

        [Fact]
        public void Constructor_ClampsNegativeWeeklyAmountToZero()
        {
            Assert.Equal(0, Account(-5).Percent);
        }

        [Fact]
        public void Constructor_ClampsWeeklyAmountToMaximum()
        {
            Assert.Equal(AllowanceAccount.MaxPercent, Account(AllowanceAccount.MaxPercent + 1).Percent);
            Assert.Equal(25, AllowanceAccount.MaxPercent);
        }

        [Fact]
        public void Constructor_ClampsNegativeBalanceToZero()
        {
            Assert.Equal(0, Account(balance: -100).Balance);
        }

        [Fact]
        public void SetWeeklyAmount_ClampsBelowZeroAndAboveMax()
        {
            var a = Account(1);
            a.SetPercent(-1);
            Assert.Equal(0, a.Percent);
            a.SetPercent(1000000);
            Assert.Equal(AllowanceAccount.MaxPercent, a.Percent);
            a.SetPercent(7);
            Assert.Equal(7, a.Percent);
        }

        [Fact]
        public void SetUnlimitedAndShopsOnOwn_UpdateFlags()
        {
            var a = Account();
            a.SetUnlimited(true);
            a.SetShopsOnOwn(true);
            Assert.True(a.Unlimited);
            Assert.True(a.ShopsOnOwn);
            a.SetUnlimited(false);
            a.SetShopsOnOwn(false);
            Assert.False(a.Unlimited);
            Assert.False(a.ShopsOnOwn);
        }

        // ---- CreditWeekly ----

        [Fact]
        public void CreditWeekly_AddsWeeklyAmountAndReturnsIt()
        {
            var a = Account(5, balance: 100);
            Assert.Equal(500, a.CreditWeekly(Basis, 0));
            Assert.Equal(600, a.Balance);
        }

        [Fact]
        public void CreditWeekly_CarriesSavingsOverAcrossWeeks()
        {
            var a = Account(3);
            a.CreditWeekly(Basis, 0);
            a.CreditWeekly(Basis, 0);
            Assert.Equal(600, a.Balance);
        }

        [Fact]
        public void CreditWeekly_CapZeroMeansNoCap()
        {
            var a = Account(25, balance: 1000000);
            Assert.Equal(2500, a.CreditWeekly(Basis, 0));
            Assert.Equal(1002500, a.Balance);
        }

        [Fact]
        public void CreditWeekly_NegativeCapMeansNoCap()
        {
            var a = Account(4, balance: 100);
            Assert.Equal(400, a.CreditWeekly(Basis, -1));
            Assert.Equal(500, a.Balance);
        }

        [Fact]
        public void CreditWeekly_CreditsOnlyUpToCap()
        {
            var a = Account(5, balance: 800);
            Assert.Equal(200, a.CreditWeekly(Basis, 1000));
            Assert.Equal(1000, a.Balance);
        }

        [Fact]
        public void CreditWeekly_BalanceAtCap_CreditsNothing()
        {
            var a = Account(5, balance: 1000);
            Assert.Equal(0, a.CreditWeekly(Basis, 1000));
            Assert.Equal(1000, a.Balance);
        }

        [Fact]
        public void CreditWeekly_BalanceAboveLoweredCap_IsLeftUnchanged()
        {
            var a = Account(5, balance: 2000);
            Assert.Equal(0, a.CreditWeekly(Basis, 1000));
            Assert.Equal(2000, a.Balance);
        }

        [Fact]
        public void CreditWeekly_UnlimitedAccount_IsNotCredited()
        {
            var a = Account(5, unlimited: true, balance: 100);
            Assert.Equal(0, a.CreditWeekly(Basis, 0));
            Assert.Equal(100, a.Balance);
        }

        [Fact]
        public void CreditWeekly_ZeroAllowance_CreditsNothing()
        {
            var a = Account(0, balance: 50);
            Assert.Equal(0, a.CreditWeekly(Basis, 0));
            Assert.Equal(50, a.Balance);
        }

        // ---- AvailableBudget ----

        [Fact]
        public void AvailableBudget_Limited_IsBalanceWhenTreasuryIsLarger()
        {
            var a = Account(balance: 500);
            Assert.Equal(500, a.AvailableBudget(10000, 1000));
        }

        [Fact]
        public void AvailableBudget_Limited_IsCappedBySpendableTreasury()
        {
            var a = Account(balance: 5000);
            Assert.Equal(300, a.AvailableBudget(1300, 1000));
        }

        [Fact]
        public void AvailableBudget_PlayerGoldBelowReserve_IsZero()
        {
            var limited = Account(balance: 5000);
            var unlimited = Account(unlimited: true);
            Assert.Equal(0, limited.AvailableBudget(500, 1000));
            Assert.Equal(0, unlimited.AvailableBudget(500, 1000));
        }

        [Fact]
        public void AvailableBudget_PlayerGoldEqualsReserve_IsZero()
        {
            Assert.Equal(0, Account(balance: 5000).AvailableBudget(1000, 1000));
        }

        [Fact]
        public void AvailableBudget_Unlimited_IsSpendableTreasuryIgnoringBalance()
        {
            var a = Account(unlimited: true, balance: 10);
            Assert.Equal(9000, a.AvailableBudget(10000, 1000));
        }

        [Fact]
        public void AvailableBudget_ZeroBalanceLimited_IsZero()
        {
            Assert.Equal(0, Account().AvailableBudget(100000, 0));
        }

        // ---- Spend ----

        [Fact]
        public void Spend_ReducesBalance()
        {
            var a = Account(balance: 1000);
            a.Spend(400);
            Assert.Equal(600, a.Balance);
        }

        [Fact]
        public void Spend_MoreThanBalance_FloorsAtZero()
        {
            var a = Account(balance: 100);
            a.Spend(500);
            Assert.Equal(0, a.Balance);
        }

        [Fact]
        public void Spend_NegativeNetCost_IncreasesBalance()
        {
            var a = Account(balance: 100);
            a.Spend(-250);
            Assert.Equal(350, a.Balance);
        }

        [Fact]
        public void Spend_Unlimited_LeavesBalanceUnchanged()
        {
            var a = Account(unlimited: true, balance: 100);
            a.Spend(500);
            a.Spend(-50);
            Assert.Equal(100, a.Balance);
        }

        // ---- HandBack ----

        [Fact]
        public void HandBack_ReturnsPreviousBalanceAndZeroesIt()
        {
            var a = Account(balance: 1234);
            Assert.Equal(1234, a.HandBack());
            Assert.Equal(0, a.Balance);
        }

        [Fact]
        public void HandBack_EmptyAccount_ReturnsZero()
        {
            Assert.Equal(0, Account().HandBack());
        }

        [Fact]
        public void HandBack_CalledTwice_SecondReturnsZero()
        {
            var a = Account(balance: 80);
            a.HandBack();
            Assert.Equal(0, a.HandBack());
        }

        // ---- AllowancePayday ----

        [Fact]
        public void CreditAll_NullSequence_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => AllowancePayday.CreditAll(null, Basis, 0));
        }

        [Fact]
        public void CreditAll_EmptySequence_YieldsZeroes()
        {
            var r = AllowancePayday.CreditAll(new List<AllowanceAccount>(), Basis, 0);
            Assert.Equal(0, r.TotalCredited);
            Assert.Equal(0, r.Recipients);
        }

        [Fact]
        public void CreditAll_MixedAccounts_SumsCreditsAndCountsRecipients()
        {
            var normal = Account(5);
            var zero = Account(0);
            var unlimited = Account(9, unlimited: true);
            var capped = Account(5, balance: 800);
            var accounts = new List<AllowanceAccount> { normal, zero, unlimited, null, capped };

            var r = AllowancePayday.CreditAll(accounts, Basis, 1000);

            Assert.Equal(500, normal.Balance);
            Assert.Equal(0, zero.Balance);
            Assert.Equal(0, unlimited.Balance);
            Assert.Equal(1000, capped.Balance);
            Assert.Equal(700, r.TotalCredited);
            Assert.Equal(2, r.Recipients);
        }

        [Fact]
        public void CreditAll_AccountAboveCap_IsNotCountedAsRecipient()
        {
            var over = Account(5, balance: 5000);
            var r = AllowancePayday.CreditAll(new[] { over }, Basis, 1000);
            Assert.Equal(0, r.TotalCredited);
            Assert.Equal(0, r.Recipients);
            Assert.Equal(5000, over.Balance);
        }

        [Fact]
        public void CreditAll_CapZero_CreditsEveryoneInFull()
        {
            var a = Account(1);
            var b = Account(2);
            var r = AllowancePayday.CreditAll(new[] { a, b }, Basis, 0);
            Assert.Equal(300, r.TotalCredited);
            Assert.Equal(2, r.Recipients);
        }
    }
}
