using System;
using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC6: a clan-party leader with a percent allowance gets exactly that share of the weekly income
    /// basis as ledger balance on payday (nothing without income), the cap holds, the player's gold
    /// does not move, and the account survives the save data round trip.
    /// </summary>
    public sealed class AllowancePaydayScenario : IScenario
    {
        // Income percentage of the test account and the basis seeded for the paying steps: 10 % of 100,000.
        private const int Weekly = 10;
        private const int IncomeBasisGold = 100000;
        private const int Credit = 10000;

        // 1.5 paydays, so the second credit is cut in half.
        private const int LowCap = 15000;

        public string Id => "companion.allowance-payday";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            AllowanceBehavior behavior = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            bool wired = service != null && parties != null && behavior != null;
            ctx.Check("setup.allowance-services", wired,
                "AllowanceService, ClanPartyService and AllowanceBehavior available", wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            Hero leader = CompanionFixture.Hire(ctx, "P");
            if (!CompanionFixture.CheckJoined(ctx, leader, "P"))
            {
                yield break;
            }

            AllowanceSettings settings = AllowanceSettings.Current;
            bool enabled = settings.Enabled;
            int cap = settings.AllowanceCap;

            bool created = parties.CreatePartyFor(leader);
            ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
            if (!created)
            {
                yield break;
            }

            // From here on the party exists; the settings, the income basis and the party are put back in the finally.
            Action restoreBasis = null;
            try
            {
                yield return ScenarioStep.Ticks(1);

                bool eligible = HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("setup.eligible", eligible, "IsOwnPartyLeader == true", eligible.ToString());
                if (!eligible)
                {
                    yield break;
                }

                settings.Enabled = true;
                settings.AllowanceCap = 30000;

                AllowanceAccount account = service.GetOrCreate(leader);
                bool haveAccount = account != null;
                ctx.Check("setup.account", haveAccount, "GetOrCreate returns an account", haveAccount ? "ok" : "null");
                if (!haveAccount)
                {
                    yield break;
                }

                account.SetPercent(Weekly);
                account.SetUnlimited(false);
                account.HandBack();
                service.Save(leader, account);
                int goldBefore = Hero.MainHero.Gold;

                // Without income nothing is credited. No tick runs from here on, so no daily sample can move the basis.
                restoreBasis = CompanionFixture.SeedIncomeBasis(service, 0);
                bool zeroSeeded = restoreBasis != null && service.WeeklyIncomeBasis == 0;
                ctx.Check("setup.basis-zero", zeroSeeded, "income basis seeded to 0",
                    restoreBasis == null ? "basis fields not found" : service.WeeklyIncomeBasis.ToString());
                if (!zeroSeeded)
                {
                    yield break;
                }

                behavior.RunPayday();
                AllowanceAccount afterZero = StoredAccount(service, leader);
                bool nothing = afterZero != null && afterZero.Balance == 0;
                ctx.Check("payday.zero-income", nothing, "balance == 0 at " + Weekly + " % of basis 0",
                    afterZero == null ? "no account" : afterZero.Balance.ToString());

                // Payday 1 with income: the balance is exactly Weekly % of the basis, no gold moves.
                CompanionFixture.SeedIncomeBasis(service, IncomeBasisGold);
                bool seeded = service.WeeklyIncomeBasis == IncomeBasisGold;
                ctx.Check("setup.basis", seeded, "income basis seeded to " + IncomeBasisGold, service.WeeklyIncomeBasis.ToString());
                if (!seeded)
                {
                    yield break;
                }

                behavior.RunPayday();
                AllowanceAccount afterFirst = StoredAccount(service, leader);
                bool first = afterFirst != null && afterFirst.Balance == Credit;
                ctx.Check("payday.balance", first, "balance == " + Credit + " (" + Weekly + " % of basis " + IncomeBasisGold + ")",
                    afterFirst == null ? "no account" : afterFirst.Balance.ToString());
                ctx.Check("payday.gold-unchanged", Hero.MainHero.Gold == goldBefore, "player gold unchanged",
                    Hero.MainHero.Gold == goldBefore ? "unchanged" : "changed by " + (Hero.MainHero.Gold - goldBefore));

                // Payday 2 under a cap of 1.5 paydays: two full credits would exceed it, so only half is added.
                settings.AllowanceCap = LowCap;
                behavior.RunPayday();
                AllowanceAccount afterSecond = StoredAccount(service, leader);
                bool capped = afterSecond != null && afterSecond.Balance == LowCap;
                ctx.Check("payday.cap", capped, "balance == " + LowCap + " under cap " + LowCap + " (two credits would be " + (2 * Credit) + ")",
                    afterSecond == null ? "no account" : afterSecond.Balance.ToString());
                ctx.Check("payday.gold-unchanged-cap", Hero.MainHero.Gold == goldBefore, "player gold unchanged",
                    Hero.MainHero.Gold == goldBefore ? "unchanged" : "changed by " + (Hero.MainHero.Gold - goldBefore));

                // Save round trip of the data object.
                if (afterSecond != null)
                {
                    AllowanceAccount restored = AllowanceData.FromDomain(afterSecond).ToDomain();
                    bool same = restored.Percent == afterSecond.Percent
                        && restored.Unlimited == afterSecond.Unlimited
                        && restored.Balance == afterSecond.Balance
                        && restored.ShopsOnOwn == afterSecond.ShopsOnOwn;
                    ctx.Check("roundtrip.fields", same, "Percent, Unlimited, Balance, ShopsOnOwn equal after FromDomain/ToDomain",
                        same ? "equal" : "differs");
                }
            }
            finally
            {
                restoreBasis?.Invoke();
                settings.Enabled = enabled;
                settings.AllowanceCap = cap;
                MobileParty party = leader.PartyBelongedTo;
                if (party != null && party != MobileParty.MainParty)
                {
                    DestroyPartyAction.Apply(null, party);
                }
            }
        }

        private static AllowanceAccount StoredAccount(AllowanceService service, Hero hero)
        {
            AllowanceAccount account;
            return service.TryGetAccount(hero, out account) ? account : null;
        }
    }
}
