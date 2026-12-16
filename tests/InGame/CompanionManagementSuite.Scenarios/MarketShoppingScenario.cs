using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.Shopping;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC7: a clan companion leading its own party stands in a friendly town with seeded better body
    /// armor and an allowance budget. After <c>ShopNow</c> the armor is worn, the replaced piece is in
    /// the town roster, the leader's own gold is untouched, the player's gold and the ledger both
    /// dropped by exactly the net cost, a purchase was reported and the player's inventory did not
    /// move (D17). A second short check shows that with "shops on own" off nothing happens.
    /// </summary>
    public sealed class MarketShoppingScenario : IScenario
    {
        private const string WornItemId = "padded_leather_shirt";
        private const string BetterItemId = "lamellar_with_scale_skirt";
        private const int Balance = 40000;
        private const int Weekly = 1000;

        public string Id => "companion.market-shopping";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            LeaderShoppingService shopping = SuiteServices.ShoppingService;
            AllowanceBehavior behavior = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            CompanionSuiteBehavior profiles = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            bool wired = service != null && parties != null && shopping != null && behavior != null;
            ctx.Check("setup.shopping-services", wired,
                "AllowanceService, ClanPartyService, ShoppingService and AllowanceBehavior available", wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            ItemObject worn = MBObjectManager.Instance.GetObject<ItemObject>(WornItemId);
            ItemObject better = MBObjectManager.Instance.GetObject<ItemObject>(BetterItemId);
            bool itemsExist = worn != null && better != null && better.Effectiveness > worn.Effectiveness;
            ctx.Check("setup.items", itemsExist, WornItemId + " and " + BetterItemId + " exist, better ranks higher",
                itemsExist ? "ok" : "missing or not better");
            if (!itemsExist)
            {
                yield break;
            }

            Hero leader = CompanionFixture.Hire(ctx, "S");
            if (!CompanionFixture.CheckJoined(ctx, leader, "S"))
            {
                yield break;
            }

            AllowanceSettings settings = AllowanceSettings.Current;
            bool enabled = settings.Enabled;
            int playerGoldStart = Hero.MainHero.Gold;
            bool created = parties.CreatePartyFor(leader);
            ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
            if (!created)
            {
                yield break;
            }

            Settlement town = null;
            int townGoldOriginal = -1;
            int wornMainBefore = -1;
            ItemRoster townRoster = null;
            Dictionary<string, int> townBaseline = null;
            Dictionary<string, EquipmentElement> townElements = new Dictionary<string, EquipmentElement>();

            // From here on the party exists; party, town stock, gold, account and settings are put back in the finally.
            try
            {
                yield return ScenarioStep.Ticks(1);

                bool eligible = HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("setup.eligible", eligible, "IsOwnPartyLeader == true", eligible.ToString());
                MobileParty party = leader.PartyBelongedTo;
                if (!eligible || party == null || party == MobileParty.MainParty)
                {
                    yield break;
                }

                town = Settlement.All
                    .Where(s => s.IsTown && s.Town != null && !s.IsUnderSiege
                        && !FactionManager.IsAtWarAgainstFaction(party.MapFaction, s.MapFaction))
                    .OrderBy(s => s.Culture != null && s.Culture.StringId == "empire" ? 0 : 1)
                    .ThenBy(s => s.StringId, StringComparer.Ordinal)
                    .FirstOrDefault();
                ctx.Check("setup.friendly-town", town != null, "a friendly town not under siege exists",
                    town != null ? town.StringId : "none");
                if (town == null)
                {
                    yield break;
                }

                townRoster = town.ItemRoster;
                townGoldOriginal = town.SettlementComponent.Gold;

                settings.Enabled = true;
                CompanionProfile profile = profiles.GetProfile(leader);
                profile.SetManualArchetype(CombatArchetype.Infantry);
                profiles.SetProfile(leader, profile);

                // Account with a big balance, "shops on own" off so the entry event below does not shop by itself.
                service.Save(leader, new AllowanceAccount(Weekly, false, Balance, false));

                // The player needs the balance plus the reserve in the purse so the balance is the binding limit.
                int needed = Balance + settings.PlayerMinimumReserve + 10000;
                if (Hero.MainHero.Gold < needed)
                {
                    GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, needed - Hero.MainHero.Gold, true);
                }

                // Own-loot sale by vanilla on entry would muddy the picture: the leader's party roster must be empty.
                // A fresh party starts with provisions, so clear them first (the party is destroyed in finally).
                ClearRoster(party.ItemRoster);
                int leaderRosterRows = CountRows(party.ItemRoster);
                ctx.Check("setup.leader-roster-empty", leaderRosterRows == 0, "leader party roster has no items", leaderRosterRows + " row(s)");
                if (leaderRosterRows != 0)
                {
                    yield break;
                }

                // Enter for real: ShopNow requires party.CurrentSettlement == town.
                if (party.CurrentSettlement != null && party.CurrentSettlement != town)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                // The entry itself fires the shopping hook (BeforeSettlementEntered); with "shops on own" off it must do nothing.
                int playerGoldBeforeEntry = Hero.MainHero.Gold;
                int leaderGoldBeforeEntry = leader.Gold;
                int ledgerBeforeEntry = StoredAccount(service, leader).Balance;
                if (party.CurrentSettlement != town)
                {
                    EnterSettlementAction.ApplyForParty(party, town);
                }

                ctx.Check("entry.no-shopping-while-off",
                    Hero.MainHero.Gold == playerGoldBeforeEntry && leader.Gold == leaderGoldBeforeEntry
                        && StoredAccount(service, leader).Balance == ledgerBeforeEntry,
                    "entering a town with ShopsOnOwn off moves no gold and no ledger balance",
                    "player " + (Hero.MainHero.Gold - playerGoldBeforeEntry) + ", leader " + (leader.Gold - leaderGoldBeforeEntry)
                        + ", ledger " + (StoredAccount(service, leader).Balance - ledgerBeforeEntry));

                bool inTown = party.CurrentSettlement == town;
                ctx.Check("setup.entered-town", inTown, "party.CurrentSettlement == " + town.StringId,
                    party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "(none)");
                if (!inTown)
                {
                    yield break;
                }

                // O2 evidence (log only): how much gear the town holds on its own.
                int armor = 0, weapons = 0, horses = 0;
                for (int i = 0; i < townRoster.Count; i++)
                {
                    ItemRosterElement row = townRoster.GetElementCopyAtIndex(i);
                    ItemObject item = row.EquipmentElement.Item;
                    if (item == null || row.Amount <= 0)
                    {
                        continue;
                    }

                    if (item.HasArmorComponent)
                    {
                        armor += row.Amount;
                    }
                    else if (item.IsMountable)
                    {
                        horses += row.Amount;
                    }
                    else if (item.HasWeaponComponent)
                    {
                        weapons += row.Amount;
                    }
                }

                ctx.Log("O2 evidence: " + town.StringId + " natural stock before seeding: armor " + armor + ", weapons " + weapons + ", horses " + horses);

                townBaseline = Snapshot(townRoster, townElements);

                // Dress the leader in the worn shirt only. No specific better item is assumed: the planner picks
                // the best affordable one. Only when the town holds no better, affordable body armor, a cheap one is seeded.
                CompanionFixture.ClearBattleEquipment(leader);
                leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(worn));

                int budget = Math.Min(Balance, Hero.MainHero.Gold - settings.PlayerMinimumReserve);
                float wornEff = ItemViewMapper.ToView(new EquipmentElement(worn)).Effectiveness;
                int shirtSellPrice = town.Town.GetItemPrice(new EquipmentElement(worn), party, true);
                int shirtResale = Math.Min(shirtSellPrice, town.SettlementComponent.Gold);
                bool townHasAffordable = false;
                for (int i = 0; i < townRoster.Count && !townHasAffordable; i++)
                {
                    ItemRosterElement row = townRoster.GetElementCopyAtIndex(i);
                    townHasAffordable = row.Amount > 0 && QualifiesForShopping(town, party, row.EquipmentElement, wornEff, shirtResale, budget);
                }

                if (townHasAffordable)
                {
                    ctx.Log("path: town stock already holds a better affordable body armor, nothing seeded");
                }
                else
                {
                    ItemObject seed = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                        .Where(it => !it.NotMerchandise && QualifiesForShopping(town, party, new EquipmentElement(it), wornEff, shirtResale, budget))
                        .OrderBy(it => town.Town.GetItemPrice(it, party, false)).ThenBy(it => it.StringId, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (seed != null)
                    {
                        townRoster.AddToCounts(seed, 1);
                        ctx.Log("path: no better affordable body armor in town, seeded " + seed.StringId);
                    }
                    else
                    {
                        ctx.Log("path: no better affordable body armor in town and none to seed");
                    }
                }

                // Best effectiveness the planner can reach without a skill gate (a gated item the hero can use may be better).
                float maxExpectedEff = float.MinValue;
                for (int i = 0; i < townRoster.Count; i++)
                {
                    ItemRosterElement row = townRoster.GetElementCopyAtIndex(i);
                    if (row.Amount > 0 && QualifiesForShopping(town, party, row.EquipmentElement, wornEff, shirtResale, budget))
                    {
                        ItemView view = ItemViewMapper.ToView(row.EquipmentElement);
                        if (string.IsNullOrEmpty(view.RequiredSkillId) && view.Effectiveness > maxExpectedEff)
                        {
                            maxExpectedEff = view.Effectiveness;
                        }
                    }
                }

                ctx.Log("qualifying ungated body armor: best effectiveness " + (maxExpectedEff == float.MinValue ? "none" : maxExpectedEff.ToString("0.#"))
                    + " (worn " + wornEff.ToString("0.#") + ", margin " + LeaderShoppingService.Settings.ImprovementMargin
                    + ", share " + LeaderShoppingService.Settings.MaxShareOfBudgetPerItem + ", budget " + budget + ")");

                string wornKey = Key(new EquipmentElement(worn));

                // ---- Check B first: with "shops on own" off nothing happens.
                Dictionary<string, int> mainBefore = Snapshot(MobileParty.MainParty.ItemRoster, null);
                Dictionary<string, int> townBeforeOff = Snapshot(townRoster, townElements);
                int playerBeforeOff = Hero.MainHero.Gold;
                int leaderGoldBefore = leader.Gold;
                AllowanceAccount offAccount = StoredAccount(service, leader);
                int balanceBeforeOff = offAccount != null ? offAccount.Balance : -1;

                ShoppingResult off = shopping.ShopNow(leader, town);
                ctx.Check("off.skipped", off != null && off.SkipReason != null && !off.Ran,
                    "SkipReason set while ShopsOnOwn == false", off == null ? "null" : (off.SkipReason ?? "(null, shopping ran)"));
                bool offBody = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item == worn;
                bool offTown = Same(townBeforeOff, Snapshot(townRoster, townElements));
                AllowanceAccount offAfter = StoredAccount(service, leader);
                ctx.Check("off.nothing-changed",
                    offBody && offTown && Hero.MainHero.Gold == playerBeforeOff && leader.Gold == leaderGoldBefore
                        && offAfter != null && offAfter.Balance == balanceBeforeOff,
                    "body, town roster, player gold, leader gold, ledger unchanged",
                    "body " + offBody + ", town " + offTown + ", player " + (Hero.MainHero.Gold - playerBeforeOff)
                        + ", leader " + (leader.Gold - leaderGoldBefore) + ", ledger " + (offAfter == null ? "none" : (offAfter.Balance - balanceBeforeOff).ToString()));

                // ---- Check A: switch the flag on and shop for real.
                AllowanceAccount account = StoredAccount(service, leader);
                if (account == null)
                {
                    ctx.Check("shop.account", false, "account stored", "none");
                    yield break;
                }

                account.SetShopsOnOwn(true);
                service.Save(leader, account);

                Dictionary<string, int> townBefore = Snapshot(townRoster, townElements);
                int playerBefore = Hero.MainHero.Gold;
                int ledgerBefore = StoredAccount(service, leader).Balance;
                int leaderBefore = leader.Gold;
                int shirtSellBeforeA = town.Town.GetItemPrice(new EquipmentElement(worn), party, true);
                var buyPrices = new Dictionary<string, int>();
                for (int i = 0; i < townRoster.Count; i++)
                {
                    ItemRosterElement row = townRoster.GetElementCopyAtIndex(i);
                    if (row.EquipmentElement.Item != null && row.Amount > 0)
                    {
                        buyPrices[Key(row.EquipmentElement)] = town.Town.GetItemPrice(row.EquipmentElement, party, false);
                    }
                }

                long logOffset = CompanionFixture.LogLength();

                ShoppingResult result = shopping.ShopNow(leader, town);

                ctx.Check("shop.ran", result != null && result.Ran, "SkipReason == null",
                    result == null ? "null" : (result.SkipReason ?? "ran") + (result.StopReason != null ? ", stop: " + result.StopReason : string.Empty));
                if (result == null || !result.Ran)
                {
                    yield break;
                }

                ctx.Log("ShopNow bought [" + string.Join(", ", result.BoughtItemIds) + "] sold [" + string.Join(", ", result.SoldItemIds)
                    + "] net " + result.NetCost + " remaining " + result.RemainingBudget);

                EquipmentElement bodyElement = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body);
                ItemObject bodyItem = bodyElement.Item;
                float bodyEff = bodyItem != null ? ItemViewMapper.ToView(bodyElement).Effectiveness : float.MinValue;
                bool upgraded = bodyItem != null && bodyItem != worn && bodyEff > wornEff;
                ctx.Check("shop.body-upgraded", upgraded,
                    "BattleEquipment[Body] is not " + WornItemId + " and has higher effectiveness than " + wornEff.ToString("0.#"),
                    bodyItem != null ? bodyItem.StringId + " (eff " + bodyEff.ToString("0.#") + ")" : "(empty)");
                ctx.Check("shop.body-best", maxExpectedEff == float.MinValue || bodyEff >= maxExpectedEff - 0.01f,
                    "Body effectiveness >= best qualifying ungated town body armor (" + (maxExpectedEff == float.MinValue ? "none" : maxExpectedEff.ToString("0.#")) + ")",
                    bodyEff.ToString("0.#"));
                string boughtBodyId = bodyItem != null ? bodyItem.StringId : "(none)";
                ctx.Check("shop.bought-ids", bodyItem != null && result.BoughtItemIds.Contains(boughtBodyId),
                    "BoughtItemIds contains the worn body armor " + boughtBodyId, string.Join(", ", result.BoughtItemIds));

                Dictionary<string, int> townAfter = Snapshot(townRoster, townElements);
                string boughtKey = bodyItem != null ? Key(bodyElement) : string.Empty;
                int wornDelta = Get(townAfter, wornKey) - Get(townBefore, wornKey);
                int boughtDelta = Get(townAfter, boughtKey) - Get(townBefore, boughtKey);
                ctx.Check("shop.replaced-in-town", wornDelta == 1, WornItemId + " in town roster +1", wornDelta.ToString("+0;-0;0"));
                ctx.Check("shop.bought-left-town", boughtDelta == -1, boughtBodyId + " in town roster -1", boughtDelta.ToString("+0;-0;0"));

                ctx.Check("shop.leader-gold-unchanged", leader.Gold == leaderBefore, "leader Hero.Gold unchanged",
                    leader.Gold == leaderBefore ? "unchanged" : (leader.Gold - leaderBefore).ToString("+0;-0;0"));

                int playerDelta = playerBefore - Hero.MainHero.Gold;
                ctx.Check("shop.player-gold", result.NetCost > 0 && playerDelta == result.NetCost,
                    "player gold reduced by NetCost (" + result.NetCost + "), NetCost > 0", playerDelta.ToString());

                // Independent of NetCost: what left the town at its pre-visit buy prices, minus what the shirt fetches.
                int leftSum = 0;
                foreach (KeyValuePair<string, int> pair in townBefore)
                {
                    int left = pair.Value - Get(townAfter, pair.Key);
                    if (left > 0 && pair.Key != wornKey && buyPrices.ContainsKey(pair.Key))
                    {
                        leftSum += left * buyPrices[pair.Key];
                    }
                }

                int expectedNet = leftSum - shirtSellBeforeA;
                ctx.Check("shop.player-gold-expected", expectedNet > 0 && Math.Abs(playerDelta - expectedNet) <= 0.1 * expectedNet,
                    "player gold delta within 10% of sum(buy prices of items that left the town) - shirt sell price = "
                        + leftSum + " - " + shirtSellBeforeA + " = " + expectedNet,
                    playerDelta.ToString());

                AllowanceAccount ledgerAfter = StoredAccount(service, leader);
                int ledgerDelta = ledgerAfter == null ? int.MinValue : ledgerBefore - ledgerAfter.Balance;
                ctx.Check("shop.ledger", ledgerAfter != null && ledgerDelta == result.NetCost,
                    "ledger balance reduced by NetCost (" + result.NetCost + ")", ledgerAfter == null ? "no account" : ledgerDelta.ToString());

                // The purchase message itself (InformationManager) cannot be read back; the mod log line is the evidence.
                string log = CompanionFixture.ReadLogSince(logOffset);
                if (log == null)
                {
                    ctx.Log("message: mod log not readable, only result.BoughtItemIds is evidence of the purchase report");
                }
                else
                {
                    ctx.Check("shop.log-bought", log.Contains("bought") && log.Contains(boughtBodyId),
                        "mod log of this visit names " + boughtBodyId, log.Contains(boughtBodyId) ? "found" : "not found");
                }

                ctx.Check("d17.main-roster-unchanged", Same(mainBefore, Snapshot(MobileParty.MainParty.ItemRoster, null)),
                    "MobileParty.MainParty.ItemRoster identical (full snapshot)", "compared");
                int leaderRosterAfter = CountRows(party.ItemRoster);
                ctx.Check("d17.leader-roster-clean", leaderRosterAfter == 0, "leader party roster empty again", leaderRosterAfter + " row(s)");

                // ---- Check B: loot, broke town. No purchase happens first, so nothing feeds the town: its 0 gold means
                // the displaced old piece cannot be sold and stays in the leader's party roster. Budget is 0.
                SetupLootCase(leader, party, town, better, worn, settings, 0);
                int shirtSellB = town.Town.GetItemPrice(new EquipmentElement(worn), party, true);
                ctx.Check("broke-town.precondition", town.SettlementComponent.Gold == 0 && shirtSellB > 0,
                    "town gold == 0 and the shirt's sell price > 0",
                    "town gold " + town.SettlementComponent.Gold + ", shirt sell price " + shirtSellB);
                Dictionary<string, int> townBeforeB = Snapshot(townRoster, townElements);
                int playerBeforeB = Hero.MainHero.Gold;
                int ledgerBeforeB = StoredAccount(service, leader).Balance;
                int leaderGoldBeforeB = leader.Gold;

                ShoppingResult broke = shopping.ShopNow(leader, town);
                bool brokeRan = broke != null && broke.Ran;
                ctx.Check("broke-town.ran", brokeRan, "ShopNow ran against a town with 0 gold and player below the reserve",
                    broke == null ? "null" : (broke.SkipReason ?? "ran"));
                if (brokeRan)
                {
                    Dictionary<string, int> leaderRosterB = Snapshot(party.ItemRoster, null);
                    AllowanceAccount ledgerB = StoredAccount(service, leader);
                    ItemObject bodyB = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;

                    ctx.Check("broke-town.loot-equipped", bodyB == better, BetterItemId + " equipped from loot",
                        bodyB != null ? bodyB.StringId : "(empty)");
                    ctx.Check("broke-town.old-kept", Get(leaderRosterB, wornKey) == 1 && broke.SoldItemIds.Count == 0
                        && Get(Snapshot(townRoster, townElements), wornKey) == Get(townBeforeB, wornKey),
                        WornItemId + " still in the leader's party roster, nothing sold",
                        "roster " + Get(leaderRosterB, wornKey) + ", sold " + broke.SoldItemIds.Count);
                    ctx.Check("broke-town.player-gold", Hero.MainHero.Gold == playerBeforeB, "player gold unchanged",
                        (Hero.MainHero.Gold - playerBeforeB).ToString("+0;-0;0"));
                    ctx.Check("broke-town.ledger", ledgerB != null && ledgerB.Balance == ledgerBeforeB, "ledger unchanged",
                        ledgerB == null ? "no account" : (ledgerB.Balance - ledgerBeforeB).ToString("+0;-0;0"));
                    ctx.Check("broke-town.town-gold", town.SettlementComponent.Gold == 0, "town gold still 0",
                        town.SettlementComponent.Gold.ToString());
                    ctx.Check("broke-town.leader-gold", leader.Gold == leaderGoldBeforeB, "leader Hero.Gold unchanged",
                        (leader.Gold - leaderGoldBeforeB).ToString("+0;-0;0"));
                }

                ctx.Check("broke-town.d17-main-roster", Same(mainBefore, Snapshot(MobileParty.MainParty.ItemRoster, null)),
                    "MobileParty.MainParty.ItemRoster identical after the loot case", "compared");

                // ---- Check C: loot with a paying town. The old piece is sold to the town; the net gain is booked.
                const int payingGold = 20000;
                SetupLootCase(leader, party, town, better, worn, settings, payingGold);
                int expectedResale = town.Town.GetItemPrice(new EquipmentElement(worn), party, true);
                ctx.Check("loot-only.precondition", town.SettlementComponent.Gold >= expectedResale && expectedResale > 0,
                    "town gold >= the shirt's sell price (> 0)",
                    "town gold " + town.SettlementComponent.Gold + ", shirt sell price " + expectedResale);
                Dictionary<string, int> townBeforeC = Snapshot(townRoster, townElements);
                int playerBeforeC = Hero.MainHero.Gold;
                int ledgerBeforeC = StoredAccount(service, leader).Balance;
                int townGoldBeforeC = town.SettlementComponent.Gold;

                ShoppingResult loot = shopping.ShopNow(leader, town);
                bool lootRan = loot != null && loot.Ran;
                ctx.Check("loot-only.ran", lootRan, "ShopNow ran with the player below the reserve",
                    loot == null ? "null" : (loot.SkipReason ?? "ran"));
                if (lootRan)
                {
                    ItemObject bodyC = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;
                    AllowanceAccount ledgerC = StoredAccount(service, leader);
                    int gain = Hero.MainHero.Gold - playerBeforeC;
                    int ledgerGain = ledgerC == null ? int.MinValue : ledgerC.Balance - ledgerBeforeC;
                    ctx.Log("loot-only: net cost " + loot.NetCost + ", player gain " + gain + ", town gold " + townGoldBeforeC
                        + " -> " + town.SettlementComponent.Gold);
                    ctx.Check("loot-only.equipped", bodyC == better, BetterItemId + " equipped from loot",
                        bodyC != null ? bodyC.StringId : "(empty)");
                    ctx.Check("loot-only.loot-names", loot.LootNames.Count == 1 && loot.BoughtNames.Count == 0,
                        "LootNames has the item, BoughtNames empty", "loot " + loot.LootNames.Count + ", bought " + loot.BoughtNames.Count);
                    ctx.Check("loot-only.old-sold", loot.SoldItemIds.Contains(WornItemId)
                        && Get(Snapshot(townRoster, townElements), wornKey) - Get(townBeforeC, wornKey) == 1
                        && Get(Snapshot(party.ItemRoster, null), wornKey) == 0,
                        WornItemId + " sold to the town (town roster +1, not in the leader's roster)",
                        "sold [" + string.Join(", ", loot.SoldItemIds) + "]");
                    ctx.Check("loot-only.gold-rose", gain == expectedResale && loot.NetCost == -gain,
                        "player gold rose by exactly the pre-computed shirt sell price (" + expectedResale + "), == -NetCost (" + (-loot.NetCost) + ")",
                        gain.ToString("+0;-0;0"));
                    ctx.Check("loot-only.ledger-rose", ledgerC != null && ledgerGain == gain,
                        "ledger rose by the same amount (" + gain + ")", ledgerC == null ? "no account" : ledgerGain.ToString("+0;-0;0"));
                    ctx.Check("loot-only.no-stop", loot.StopReason == null, "no stop reason", loot.StopReason ?? "none");
                }

                ctx.Check("loot-only.d17-main-roster", Same(mainBefore, Snapshot(MobileParty.MainParty.ItemRoster, null)),
                    "MobileParty.MainParty.ItemRoster identical after the loot case", "compared");

                // ---- Check D: the leader wears a player-forged piece that the loot replaces. It is never sold and never stays
                // in the leader's party roster (vanilla sells that on the next town entry): it goes to the player's inventory.
                SetupLootCase(leader, party, town, better, worn, settings, payingGold);
                wornMainBefore = CountOfMain(worn);
                Dictionary<string, int> mainBeforeD = Snapshot(MobileParty.MainParty.ItemRoster, null);
                Dictionary<string, int> townBeforeD = Snapshot(townRoster, townElements);
                int playerBeforeD = Hero.MainHero.Gold;
                long craftedOffset = CompanionFixture.LogLength();
                ShoppingResult craftedResult;
                CompanionFixture.SetCrafted(worn, true);
                try
                {
                    craftedResult = shopping.ShopNow(leader, town);
                }
                finally
                {
                    CompanionFixture.SetCrafted(worn, false);
                }

                ItemObject bodyD = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;
                ctx.Check("crafted.ran", craftedResult != null && craftedResult.Ran && bodyD == better,
                    "ShopNow ran and " + BetterItemId + " is worn", bodyD != null ? bodyD.StringId : "(empty)");
                ctx.Check("crafted.in-main-inventory",
                    Get(Snapshot(MobileParty.MainParty.ItemRoster, null), wornKey) - Get(mainBeforeD, wornKey) == 1,
                    "the forged " + WornItemId + " is in the main party's inventory (+1)", "compared");
                ctx.Check("crafted.not-in-leader-roster", Get(Snapshot(party.ItemRoster, null), wornKey) == 0,
                    "the forged piece is not in the leader's party roster", Get(Snapshot(party.ItemRoster, null), wornKey) + " unit(s)");
                ctx.Check("crafted.not-in-town", Get(Snapshot(townRoster, townElements), wornKey) == Get(townBeforeD, wornKey)
                    && craftedResult != null && craftedResult.SoldItemIds.Count == 0 && Hero.MainHero.Gold == playerBeforeD,
                    "the town's stock did not change, nothing sold, player gold unchanged",
                    "gold " + (Hero.MainHero.Gold - playerBeforeD).ToString("+0;-0;0"));
                int keptLinesD = CompanionFixture.KeptCraftedLines(CompanionFixture.ReadLogSince(craftedOffset), worn);
                ctx.Check("crafted.proof-line", keptLinesD == 1, "exactly one 'kept crafted item' line in the mod log", keptLinesD + " line(s)");

                ClearRoster(party.ItemRoster);
            }
            finally
            {
                CompanionFixture.SetCrafted(worn, false);
                int wornExtra = wornMainBefore < 0 ? 0 : CountOfMain(worn) - wornMainBefore;
                if (wornExtra > 0)
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(worn, -wornExtra);
                }

                settings.Enabled = enabled;

                if (town != null && townGoldOriginal >= 0)
                {
                    SetTownGold(town, townGoldOriginal);
                }

                // Town stock back to its baseline (also reverts the market data through the roster events).
                if (townRoster != null && townBaseline != null)
                {
                    Dictionary<string, int> now = Snapshot(townRoster, townElements);
                    foreach (string key in now.Keys.Union(townBaseline.Keys).ToList())
                    {
                        int diff = Get(townBaseline, key) - Get(now, key);
                        EquipmentElement element;
                        if (diff != 0 && townElements.TryGetValue(key, out element))
                        {
                            townRoster.AddToCounts(element, diff);
                        }
                    }
                }

                // Gold back to where it was, silently.
                int goldDiff = Hero.MainHero.Gold - playerGoldStart;
                if (goldDiff > 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, goldDiff, true);
                }
                else if (goldDiff < 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, -goldDiff, true);
                }

                service.RemoveAccount(leader);

                MobileParty leaderParty = leader.PartyBelongedTo;
                if (leaderParty != null && leaderParty != MobileParty.MainParty)
                {
                    if (leaderParty.CurrentSettlement != null)
                    {
                        LeaveSettlementAction.ApplyForParty(leaderParty);
                    }

                    DestroyPartyAction.Apply(null, leaderParty);
                }
            }
        }

        private static int CountOfMain(ItemObject item)
        {
            return Get(Snapshot(MobileParty.MainParty.ItemRoster, null), Key(new EquipmentElement(item)));
        }

        /// <summary>
        /// Resets everything a loot case depends on right before its ShopNow: town gold, the leader wearing only the
        /// old shirt, a better body armor as loot in the leader's party roster, player gold below the reserve (budget 0).
        /// </summary>
        private static void SetupLootCase(Hero leader, MobileParty party, Settlement town,
            ItemObject loot, ItemObject worn, AllowanceSettings settings, int townGold)
        {
            SetTownGold(town, townGold);
            CompanionFixture.ClearBattleEquipment(leader);
            leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(worn));
            ClearRoster(party.ItemRoster);
            party.ItemRoster.AddToCounts(loot, 1);

            int belowReserve = Math.Max(0, settings.PlayerMinimumReserve - 1000);
            int diff = Hero.MainHero.Gold - belowReserve;
            if (diff > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, diff, true);
            }
            else if (diff < 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, -diff, true);
            }
        }

        /// <summary>The planner's own criteria for a body armor worth buying: margin, per-item share, affordable net of resale.</summary>
        private static bool QualifiesForShopping(Settlement town, MobileParty party, EquipmentElement element,
            float wornEff, int shirtResale, int budget)
        {
            if (element.Item == null || element.Item.Type != ItemObject.ItemTypeEnum.BodyArmor)
            {
                return false;
            }

            ShoppingSettings s = LeaderShoppingService.Settings;
            int price = town.Town.GetItemPrice(element, party, false);
            return price > 0
                && ItemViewMapper.ToView(element).Effectiveness >= wornEff * (1 + s.ImprovementMargin)
                && price <= s.MaxShareOfBudgetPerItem * budget
                && price - shirtResale <= budget;
        }

        private static void SetTownGold(Settlement town, int gold)
        {
            town.SettlementComponent.ChangeGold(gold - town.SettlementComponent.Gold);
        }

        private static void ClearRoster(ItemRoster roster)
        {
            for (int i = roster.Count - 1; i >= 0; i--)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0)
                {
                    roster.AddToCounts(row.EquipmentElement, -row.Amount);
                }
            }
        }

        private static AllowanceAccount StoredAccount(AllowanceService service, Hero hero)
        {
            AllowanceAccount account;
            return service.TryGetAccount(hero, out account) ? account : null;
        }

        private static string Key(EquipmentElement element)
        {
            return element.Item.StringId + "|" + (element.ItemModifier != null ? element.ItemModifier.StringId : string.Empty);
        }

        private static Dictionary<string, int> Snapshot(ItemRoster roster, Dictionary<string, EquipmentElement> elements)
        {
            var rows = new Dictionary<string, int>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0)
                {
                    string key = Key(row.EquipmentElement);
                    rows[key] = (rows.TryGetValue(key, out int have) ? have : 0) + row.Amount;
                    if (elements != null)
                    {
                        elements[key] = row.EquipmentElement;
                    }
                }
            }

            return rows;
        }

        private static int Get(Dictionary<string, int> rows, string key)
        {
            return rows.TryGetValue(key, out int amount) ? amount : 0;
        }

        private static bool Same(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            return a.Count == b.Count && a.All(pair => Get(b, pair.Key) == pair.Value);
        }

        private static int CountRows(ItemRoster roster)
        {
            int rows = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0)
                {
                    rows++;
                }
            }

            return rows;
        }
    }
}
