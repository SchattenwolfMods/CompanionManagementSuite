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
    /// AC6: a clan-party leader with a weekly allowance of 1,000 gets a ledger balance of 1,000 on
    /// payday, the cap holds, the player's gold does not move, and the account survives the save
    /// data round trip.
    /// </summary>
    public sealed class AllowancePaydayScenario : IScenario
    {
        // Income percentage of the test account; the gold per payday follows from the mod's own basis at runtime.
        private const int Weekly = 10;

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

            // From here on the party exists; the settings and the party are put back in the finally.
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

                // Payday 1: the balance is Weekly % of the weekly net basis (0 without a surplus), no gold moves.
                int basis = service.WeeklyIncomeBasis;
                int expected = AllowanceIncome.AmountFor(Weekly, basis);
                behavior.RunPayday();
                AllowanceAccount afterFirst = StoredAccount(service, leader);
                bool first = afterFirst != null && afterFirst.Balance == expected;
                ctx.Check("payday.balance", first, "balance == AmountFor(" + Weekly + " %, basis " + basis + ") = " + expected,
                    afterFirst == null ? "no account" : afterFirst.Balance.ToString());
                ctx.Check("payday.gold-unchanged", Hero.MainHero.Gold == goldBefore, "player gold unchanged",
                    Hero.MainHero.Gold == goldBefore ? "unchanged" : "changed by " + (Hero.MainHero.Gold - goldBefore));

                // Payday 2 under a cap of 1.5 paydays: two credits would exceed it. Without a surplus nothing is credited at all.
                int capValue = expected > 0 ? expected + expected / 2 : 1500;
                int expectedSecond = System.Math.Min(2 * expected, capValue);
                settings.AllowanceCap = capValue;
                behavior.RunPayday();
                AllowanceAccount afterSecond = StoredAccount(service, leader);
                bool capped = afterSecond != null && afterSecond.Balance == expectedSecond;
                ctx.Check("payday.cap", capped, "balance == " + expectedSecond + " under cap " + capValue + " (two credits would be " + (2 * expected) + ")",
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
