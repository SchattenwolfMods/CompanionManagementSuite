using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using CompanionSuite.Allowance;
using CompanionSuite.Config;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.Shopping;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;
// Vanilla also defines an ItemCategory (trade goods); alias ours.
using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// D19: companions in the main party shop for themselves when the player enters a town.
    /// Two hired companions A and B; the party inventory and the town market hold exactly what the checks expect
    /// (the town's own gear stock is parked, so the visit is deterministic and everything is restored in a finally).
    /// default.*   the real automation round (OnDailyTick) opens a default account once; Equip Off gets none; off stays off.
    /// payday.*    the account is credited, the player's gold is not touched, the payday opens no account.
    /// visit.*     the REAL town entry (TownFixture.EnterTown): inventory first, then the market; D17, gold, one line.
    /// locked.*    an inventory-locked better piece is not taken.
    /// no-downgrade.*  a second visit (leave and re-enter) with only worse offers changes nothing and shows no line.
    /// off.*       self-shopping off buys nothing. reserve.*  gold at 300/500/800 and the wage floor buy nothing; a control
    /// with ample gold does buy, so the skips are proven to come from the reserve and not from an empty market.
    /// The chat line itself (InformationManager) cannot be read back: the town-visit decision line of the mod log, which
    /// states whether the line was shown, is the evidence.
    /// </summary>
    public sealed class MainPartyShoppingScenario : IScenario
    {
        private const string WornBodyId = "padded_leather_shirt";
        private const string BetterBodyId = "lamellar_with_scale_skirt";
        private const int Weekly = 10;

        // Equipment pool percent for the run (T-0707): a non-leader hero spends only while the pool is on (P > 0).
        private const int PoolPercent = 10;
        private const int PoolIncomeBasis = 100000;
        private const int Balance = 60000;
        private const int GoldAboveReserve = 150000;
        private const int TownGold = 400000;
        private const int AutonomousDefault = 7;
        private const int ReserveMin = 5000;
        private const int DefaultWageDays = 3;
        private const int MaxWageDays = 30;
        private const string SkipReserve = "player gold is at the reserve";
        private const string SkipShopsOff = "shopping on own is off";

        public string Id => "companion.main-party-shopping";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            MainPartyShoppingService visits = SuiteServices.MainPartyShoppingService;
            AllowanceBehavior allowance = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            CompanionSuiteBehavior profiles = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            CompanionSuiteMcmSettings mcm = CompanionSuiteMcmSettings.Instance;
            IViewDataTracker tracker = Campaign.Current.GetCampaignBehavior<IViewDataTracker>();
            MethodInfo dailyHandler = typeof(CompanionSuiteBehavior).GetMethod("OnDailyTick", BindingFlags.Instance | BindingFlags.NonPublic);
            bool wired = service != null && visits != null && allowance != null && profiles != null && mcm != null
                && tracker != null && dailyHandler != null;
            ctx.Check("setup.services", wired,
                "AllowanceService, MainPartyShoppingService, AllowanceBehavior, MCM instance, locks tracker and OnDailyTick available",
                wired ? "ok" : "service " + (service != null) + ", visits " + (visits != null) + ", behavior " + (allowance != null)
                    + ", mcm " + (mcm != null) + ", tracker " + (tracker != null) + ", daily " + (dailyHandler != null));
            if (!wired)
            {
                yield break;
            }

            MobileParty party = MobileParty.MainParty;
            ItemObject shirt = MBObjectManager.Instance.GetObject<ItemObject>(WornBodyId);
            ItemObject lamellar = MBObjectManager.Instance.GetObject<ItemObject>(BetterBodyId);
            bool bodyOk = shirt != null && lamellar != null && View(lamellar).Effectiveness > View(shirt).Effectiveness;
            ctx.Check("setup.items", bodyOk, WornBodyId + " and " + BetterBodyId + " exist, the second ranks higher", bodyOk ? "ok" : "missing or not better");
            Settlement town = TownFixture.FindTown(s => s.Town != null && TownFixture.IsAtPeaceWithPlayer(s));
            ctx.Check("setup.town", town != null, "a town at peace with the player, not besieged, exists", town != null ? town.StringId : "none");
            if (!bodyOk || town == null)
            {
                yield break;
            }

            // Test pieces: a poor and a better piece for A's head and for B's legs, the best piece of the other type
            // for the hero that must not want the seed (so exactly one hero buys each seed).
            double margin = LeaderShoppingService.Settings.ImprovementMargin;
            ItemObject poorHead = PickPoor(ItemObject.ItemTypeEnum.HeadArmor);
            ItemObject bestHead = PickBest(ItemObject.ItemTypeEnum.HeadArmor);
            ItemObject poorLeg = PickPoor(ItemObject.ItemTypeEnum.LegArmor);
            ItemObject bestLeg = PickBest(ItemObject.ItemTypeEnum.LegArmor);
            bool piecesExist = poorHead != null && bestHead != null && poorLeg != null && bestLeg != null;
            ItemObject seedHead = null;
            ItemObject seedLeg = null;
            if (piecesExist)
            {
                seedHead = PickSeed(ItemObject.ItemTypeEnum.HeadArmor, poorHead, bestHead, town, Math.Min(Balance, GoldAboveReserve));
                seedLeg = PickSeed(ItemObject.ItemTypeEnum.LegArmor, poorLeg, bestLeg, town, Math.Min(Balance, GoldAboveReserve));
            }

            bool lockIsUpgrade = piecesExist && View(bestLeg).Effectiveness >= View(poorLeg).Effectiveness * (1 + margin);
            bool pieces = piecesExist && seedHead != null && seedLeg != null && lockIsUpgrade;
            ctx.Check("setup.pieces", pieces,
                "poor/best head and leg pieces exist, a qualifying seed for each (neither is the best piece), the best leg beats the poor one by the margin",
                !piecesExist ? "a head or leg piece is missing"
                    : pieces ? "head " + poorHead.StringId + " -> " + seedHead.StringId + " (best " + bestHead.StringId + "), leg "
                        + poorLeg.StringId + " -> " + seedLeg.StringId + " (best " + bestLeg.StringId + ")"
                    : "seed head " + (seedHead != null) + ", seed leg " + (seedLeg != null) + ", lock is upgrade " + lockIsUpgrade);
            if (!pieces)
            {
                yield break;
            }

            ctx.Log("town " + town.StringId + ", poor/seed/best head " + poorHead.StringId + "/" + seedHead.StringId + "/" + bestHead.StringId
                + ", leg " + poorLeg.StringId + "/" + seedLeg.StringId + "/" + bestLeg.StringId);

            IViewDataTracker locks = tracker;
            ItemRoster main = party.ItemRoster;
            ItemRoster townRoster = town.ItemRoster;
            string townName = town.Name.ToString();
            string mainHeroBefore = PlayerEquipment();
            int playerGoldStart = Hero.MainHero.Gold;
            int townGoldStart = town.SettlementComponent.Gold;
            var townElements = new Dictionary<string, EquipmentElement>();
            Dictionary<string, int> townBaseline = Snapshot(townRoster, townElements);
            List<string> originalLocks = (locks.GetInventoryLocks() ?? Enumerable.Empty<string>()).ToList();
            McmState mcmStart = McmState.Read(mcm);

            // Everything that was changed registers its undo right away; the finally runs them newest first, each guarded,
            // BEFORE any check that could throw.
            var undo = new List<KeyValuePair<string, Action>>();
            var undoErrors = new List<string>();
            var originalProfiles = new Dictionary<Hero, CompanionProfile>();
            var parkedGear = new List<KeyValuePair<EquipmentElement, int>>();
            DailyEquipSummary previousSummary = null;
            Hero a = null;
            Hero b = null;
            CharacterObject addedTroop = null;
            int addedTroops = 0;

            // OnDailyTick and RunPayday below touch the stored accounts of ALL heroes (credit, default accounts), not only A and B:
            // every account is snapshot first and put back exactly. Other heroes' gear is safe: all of them are parked at Equip Off.
            Dictionary<Hero, AllowanceData> accountsBefore = SnapshotAccounts(allowance);

            try
            {
                undo.Add(Step("all stored accounts", () => RestoreAccounts(allowance, accountsBefore)));
                undo.Add(Step("MCM values", () => { mcmStart.Write(mcm); SettingsBridge.Apply(); }));
                int poolPercentStart = allowance.EquipPoolPercent;
                undo.Add(Step("equipment pool percent", () => { allowance.EquipPoolPercent = poolPercentStart; }));
                undo.Add(Step("player gold", () => SetPlayerGold(playerGoldStart)));
                undo.Add(Step("town gold and stock", () => RestoreTown(town, townGoldStart, townRoster, townBaseline, townElements)));

                previousSummary = CompanionFixture.SwapDailySummary(profiles, new DailyEquipSummary());
                DailyEquipSummary summaryToPutBack = previousSummary;
                undo.Add(Step("daily summary", () =>
                {
                    if (summaryToPutBack != null)
                    {
                        CompanionFixture.SwapDailySummary(profiles, summaryToPutBack);
                    }
                }));

                undo.Add(Step("inventory locks", () => locks.SetInventoryLocks(originalLocks)));

                parkedGear = ParkGear(main);
                undo.Add(Step("main inventory gear", () =>
                {
                    ClearGear(main);
                    foreach (KeyValuePair<EquipmentElement, int> row in parkedGear)
                    {
                        main.AddToCounts(row.Key, row.Value);
                    }
                }));
                int gearRows = CountGear(main);
                ctx.Check("setup.clean-inventory", gearRows == 0, "no gear rows in the main inventory after parking (" + parkedGear.Count + " parked)",
                    gearRows + " gear row(s)");
                if (gearRows != 0)
                {
                    yield break;
                }

                // Other companions must not compete: Equip Off (no account, no purchase, no inventory step).
                foreach (Hero other in profiles.ManagedHeroes().ToList())
                {
                    originalProfiles[other] = profiles.HasProfile(other) ? profiles.GetProfile(other) : null;
                    CompanionProfile parked = profiles.GetProfile(other);
                    parked.DefaultsApplied = true;
                    parked.EquipAutomation = AutomationLevel.Off;
                    profiles.SetProfile(other, parked);
                }

                undo.Add(Step("other profiles", () =>
                {
                    foreach (KeyValuePair<Hero, CompanionProfile> entry in originalProfiles)
                    {
                        if (entry.Value == null)
                        {
                            profiles.RemoveProfile(entry.Key);
                        }
                        else
                        {
                            profiles.SetProfile(entry.Key, entry.Value);
                        }
                    }
                }));

                // MCM: everything the visit reads, fixed; the bridge runs on every entry and round, so the MCM instance is the source.
                McmState.Set(mcm, true, ReserveMin, DefaultWageDays, AutonomousDefault, 30000, true, false);
                SettingsBridge.Apply();
                bool bridged = AllowanceSettings.Current.Enabled && AllowanceSettings.Current.PlayerMinimumReserve == ReserveMin
                    && AllowanceSettings.Current.WageDays == DefaultWageDays
                    && AllowanceSettings.Current.AutonomousDefaultPercent == AutonomousDefault && !PlayerArmorSettings.Enabled;
                ctx.Check("setup.mcm-bridged", bridged, "allowance on, reserve " + ReserveMin + ", wage days " + DefaultWageDays + ", autonomous default "
                    + AutonomousDefault + ", player armor switch off", bridged ? "ok" : "MCM values did not arrive in the settings objects");
                if (!bridged)
                {
                    yield break;
                }

                a = CompanionFixture.Hire(ctx, "D19A");
                b = CompanionFixture.Hire(ctx, "D19B");
                Hero heroA = a;
                Hero heroB = b;
                undo.Add(Step("hired companions", () =>
                {
                    foreach (Hero hero in new[] { heroA, heroB })
                    {
                        if (hero == null)
                        {
                            continue;
                        }

                        service.RemoveAccount(hero);
                        CompanionFixture.ClearBattleEquipment(hero);
                        if (hero.Clan == Clan.PlayerClan)
                        {
                            RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, hero);
                        }

                        profiles.RemoveProfile(hero);
                    }
                }));
                bool joined = CompanionFixture.CheckJoined(ctx, a, "A") & CompanionFixture.CheckJoined(ctx, b, "B");
                if (!joined)
                {
                    yield break;
                }

                foreach (Hero hero in new[] { a, b })
                {
                    CompanionProfile profile = profiles.GetProfile(hero);
                    profile.SetManualArchetype(CombatArchetype.Infantry);
                    profiles.SetProfile(hero, profile);
                    service.RemoveAccount(hero);
                }

                // ---- default.*: the real automation round (the daily tick path).
                CompanionProfile profileB = profiles.GetProfile(b);
                profileB.DefaultsApplied = true;
                profileB.EquipAutomation = AutomationLevel.Off;
                profiles.SetProfile(b, profileB);
                bool setupDefault = profiles.GetProfile(a).EquipAutomation == AutomationLevel.Auto
                    && StoredAccount(service, a) == null && StoredAccount(service, b) == null;
                ctx.Check("setup.default-start", setupDefault, "A has Equip Auto and no account, B has Equip Off and no account",
                    "A equip " + profiles.GetProfile(a).EquipAutomation + ", A account " + (StoredAccount(service, a) != null)
                        + ", B account " + (StoredAccount(service, b) != null));
                if (!setupDefault)
                {
                    yield break;
                }

                allowance.EquipPoolPercent = PoolPercent;
                AutomationLevel developmentBefore = profiles.GetProfile(a).DevelopmentAutomation;
                int goldBeforeRound = Hero.MainHero.Gold;
                long roundOffset = CompanionFixture.LogLength();
                dailyHandler.Invoke(profiles, null);

                AllowanceAccount opened = StoredAccount(service, a);
                ctx.Check("default.account-opened", opened != null, "the daily round opened an account for A (main party, Equip Auto)",
                    opened != null ? "account" : "none");
                ctx.Check("default.weekly-pool", opened != null && opened.Percent == 0,
                    "weekly amount == 0 (a non-leader is paid from the equipment pool, not the autonomous default " + AutonomousDefault + ")",
                    opened != null ? opened.Percent.ToString() : "no account");
                ctx.Check("default.balance-zero", opened != null && opened.Balance == 0, "balance 0", opened != null ? opened.Balance.ToString() : "no account");
                ctx.Check("default.shops-on-own", opened != null && opened.ShopsOnOwn && !opened.Unlimited,
                    "shops on own on, not unlimited", opened != null ? "shops " + opened.ShopsOnOwn + ", unlimited " + opened.Unlimited : "no account");
                AutomationLevel developmentAfter = profiles.GetProfile(a).DevelopmentAutomation;
                ctx.Check("default.development-unchanged", developmentAfter == developmentBefore, "development level unchanged by the round (" + developmentBefore + ")",
                    developmentAfter.ToString());
                ctx.Check("default.gold-unchanged", Hero.MainHero.Gold == goldBeforeRound, "the round moves no player gold",
                    (Hero.MainHero.Gold - goldBeforeRound).ToString("+0;-0;0"));
                ctx.Check("default.equip-off-no-account", StoredAccount(service, b) == null, "B (Equip Off) got no account",
                    StoredAccount(service, b) == null ? "none" : "account exists");
                string roundLog = CompanionFixture.ReadLogSince(roundOffset);
                string openLine = "allowance " + a.Name + ": open default account";
                ctx.Check("default.log-line", roundLog != null && roundLog.Contains(openLine), "log has '" + openLine + "'",
                    roundLog == null ? "no mod log file" : roundLog.Contains(openLine) ? "found" : "not found");

                if (opened != null)
                {
                    opened.SetShopsOnOwn(false);
                    service.Save(a, opened);
                }

                dailyHandler.Invoke(profiles, null);
                AllowanceAccount stays = StoredAccount(service, a);
                ctx.Check("default.off-stays-off", stays != null && !stays.ShopsOnOwn && stays.Percent == 0,
                    "after switching shops-on-own off another round keeps the account and leaves it off",
                    stays == null ? "account gone" : "shops " + stays.ShopsOnOwn + ", weekly " + stays.Percent);

                // ---- payday.*
                // The off-stays-off step above left A opted out, which would drop him from the pool: opt him back in.
                if (stays != null)
                {
                    stays.SetShopsOnOwn(true);
                    service.Save(a, stays);
                }

                // Without income there is no pool at all: give the mod a known weekly net basis for the payday.
                Action restoreBasis = CompanionFixture.SeedIncomeBasis(service, PoolIncomeBasis);
                if (restoreBasis != null)
                {
                    undo.Add(Step("income basis", restoreBasis));
                }

                int goldBeforePayday = Hero.MainHero.Gold;
                int balanceBefore = stays != null ? stays.Balance : -1;
                // A is the only recipient (B and everybody else are Equip Off), so the weekly equipment pool credits him all of it.
                int paydayBasis = service.WeeklyIncomeBasis;
                int poolTotal = EquipPool.Pool(PoolPercent, paydayBasis);
                ctx.Check("setup.income-basis", restoreBasis != null && paydayBasis == PoolIncomeBasis && poolTotal > 0,
                    "weekly net basis " + PoolIncomeBasis + " and a pool above 0", "basis " + paydayBasis + ", pool " + poolTotal);
                long paydayOffset = CompanionFixture.LogLength();
                allowance.RunEquipPool(AllowanceSettings.Current);
                AllowanceAccount credited = StoredAccount(service, a);
                int delta = credited != null ? credited.Balance - balanceBefore : -1;

                // The summary line of the round names the head count and share it computed; A must have got exactly that.
                string paydayLog = CompanionFixture.ReadLogSince(paydayOffset);
                Match summary = Regex.Match(paydayLog ?? string.Empty, @"\| heroes (\d+) \| share (\d+) \|");
                int recipients = summary.Success ? int.Parse(summary.Groups[1].Value) : -1;
                int share = summary.Success ? int.Parse(summary.Groups[2].Value) : -1;
                bool creditOk = credited != null && recipients == 1 && poolTotal > 0 && share == poolTotal && delta == share;
                ctx.Check("payday.credited", creditOk,
                    "pool " + poolTotal + " (" + PoolPercent + " %, basis " + paydayBasis + "): exactly 1 recipient, his share is the whole pool and A's balance rose by it",
                    credited == null ? "no account"
                        : "balance " + credited.Balance + " (+" + delta + "), " + (summary.Success ? "heroes " + recipients + ", share " + share : "no summary line"));
                ctx.Check("payday.gold-unchanged", Hero.MainHero.Gold == goldBeforePayday, "player gold unchanged",
                    (Hero.MainHero.Gold - goldBeforePayday).ToString("+0;-0;0"));
                ctx.Check("payday.opens-no-account", StoredAccount(service, b) == null, "the payday opened no account for B", StoredAccount(service, b) == null ? "none" : "account exists");
                restoreBasis?.Invoke();

                // ---- Visit state: accounts, gear, inventory, market, gold.
                CompanionProfile autoB = profiles.GetProfile(b);
                autoB.EquipAutomation = AutomationLevel.Auto;
                profiles.SetProfile(b, autoB);
                SetAccount(service, a, Balance, true);
                SetAccount(service, b, Balance, true);
                SetPlayerGold(ReserveMin + GoldAboveReserve);
                SetTownGold(town, TownGold);
                ParkTownGear(townRoster);
                townRoster.AddToCounts(seedHead, 1);
                townRoster.AddToCounts(seedLeg, 1);
                main.AddToCounts(lamellar, 1);
                main.AddToCounts(bestLeg, 1);
                locks.SetInventoryLocks(originalLocks.Concat(new[] { bestLeg.StringId }).Distinct().ToList());

                Dress(a, P(EquipmentIndex.Head, poorHead), P(EquipmentIndex.Body, shirt), P(EquipmentIndex.Leg, bestLeg));
                Dress(b, P(EquipmentIndex.Head, bestHead), P(EquipmentIndex.Body, lamellar), P(EquipmentIndex.Leg, poorLeg));

                bool townReady = town.SettlementComponent.Gold >= TownGold && Same(SnapshotGear(townRoster), Exp(seedHead, seedLeg));
                ctx.Check("setup.town-stock", townReady, "town gold >= " + TownGold + ", gear stock is exactly the two seeded pieces",
                    "gold " + town.SettlementComponent.Gold + ", gear rows " + Describe(SnapshotGear(townRoster)));
                if (!townReady)
                {
                    yield break;
                }

                if (party.CurrentSettlement != null || PlayerEncounter.Current != null)
                {
                    foreach (ScenarioStep step in TownFixture.LeaveTown())
                    {
                        yield return step;
                    }
                }

                bool outside = party.CurrentSettlement == null && PlayerEncounter.Current == null;
                ctx.Check("setup.outside", outside, "the main party starts outside any settlement", outside ? "ok" : "in " + party.CurrentSettlement);
                if (!outside)
                {
                    yield break;
                }

                undo.Add(Step("leave town", TownFixture.LeaveTownNow));

                // ---- visit.*: the REAL entry.
                Snap before = Take(a, b, service, townRoster, main);
                long visitOffset = CompanionFixture.LogLength();
                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
                Snap after = Take(a, b, service, townRoster, main);
                string visitLog = CompanionFixture.ReadLogSince(visitOffset);
                List<string> visitLines = VisitLines(visitLog, townName);
                int shownLines = visitLines.Count(l => l.Contains("chat line shown"));
                ctx.Check("visit.entered", party.CurrentSettlement == town, "the main party is in " + town.StringId + " after the real entry",
                    party.CurrentSettlement != null ? party.CurrentSettlement.StringId : "(none)");
                ctx.Check("visit.decision-line-once", visitLines.Count == 1, "exactly 1 'town-visit " + townName + "' decision line in the mod log",
                    visitLog == null ? "no mod log file" : visitLines.Count + " line(s); " + SkipDiagnosis(visitLog));
                ctx.Check("visit.chat-once", visitLines.Count == 1 && shownLines == 1,
                    "that line says 'chat line shown' (one chat line for all companions, none per hero)", visitLog == null ? "no mod log file" : shownLines + " shown");

                string aBody = ItemAt(a, EquipmentIndex.Body);
                bool aInventory = aBody == BetterBodyId && Get(after.Inv, Key(shirt)) == 1 && Get(after.Inv, Key(lamellar)) == 0;
                ctx.Check("visit.a-inventory-first", aInventory,
                    "A wears " + BetterBodyId + " from the party inventory and its old " + WornBodyId + " is in the party inventory",
                    "A body " + aBody + ", inventory " + Describe(after.Inv));
                ctx.Check("visit.a-bought", ItemAt(a, EquipmentIndex.Head) == seedHead.StringId, "A wears the bought head piece " + seedHead.StringId,
                    ItemAt(a, EquipmentIndex.Head));
                ctx.Check("visit.b-bought", ItemAt(b, EquipmentIndex.Leg) == seedLeg.StringId, "B wears the bought leg piece " + seedLeg.StringId,
                    ItemAt(b, EquipmentIndex.Leg));
                bool collateral = ItemAt(a, EquipmentIndex.Leg) == bestLeg.StringId && ItemAt(b, EquipmentIndex.Head) == bestHead.StringId
                    && ItemAt(b, EquipmentIndex.Body) == BetterBodyId;
                ctx.Check("visit.no-collateral", collateral, "A's legs, B's head and body (already best) stay as they were",
                    "A leg " + ItemAt(a, EquipmentIndex.Leg) + ", B head " + ItemAt(b, EquipmentIndex.Head) + ", B body " + ItemAt(b, EquipmentIndex.Body));
                // A replaced piece worth more than its replacement is kept in the party inventory, any other one is sold.
                var soldToTown = new List<ItemObject>();
                var inInventory = new List<ItemObject> { shirt, bestLeg };
                (new EquipmentElement(poorHead).ItemValue > new EquipmentElement(seedHead).ItemValue ? inInventory : soldToTown).Add(poorHead);
                (new EquipmentElement(poorLeg).ItemValue > new EquipmentElement(seedLeg).ItemValue ? inInventory : soldToTown).Add(poorLeg);
                ctx.Check("visit.replaced-in-town", Same(after.Town, Exp(soldToTown.ToArray())),
                    "town gear stock == the replaced pieces not worth more than their replacement (bought ones left)", Describe(after.Town));
                ctx.Check("d17.main-roster", Same(after.Inv, Exp(inInventory.ToArray())),
                    "party inventory gear == the old piece the inventory step handed back + the locked piece + replaced pieces worth more; no bought item in it (full gear snapshot)",
                    Describe(after.Inv));

                int playerDelta = before.Gold - after.Gold;
                int ledgerSum = (before.ABal - after.ABal) + (before.BBal - after.BBal);
                int loggedNet = LoggedNet(visitLines);
                ctx.Check("visit.gold-three-way", playerDelta == ledgerSum && playerDelta == loggedNet,
                    "player gold delta == sum of ledger deltas == net cost of the decision line",
                    "player " + playerDelta + ", ledgers " + ledgerSum + ", log " + (loggedNet == int.MinValue ? "(none)" : loggedNet.ToString()));
                ctx.Check("visit.gold-moved", playerDelta != 0 && ledgerSum != 0, "gold really moved (a purchase happened)", "player " + playerDelta);
                ctx.Check("visit.companion-gold-unchanged", after.AGold == before.AGold && after.BGold == before.BGold,
                    "the companions' own Hero.Gold unchanged",
                    "A " + (after.AGold - before.AGold).ToString("+0;-0;0") + ", B " + (after.BGold - before.BGold).ToString("+0;-0;0"));
                ctx.Check("visit.player-equipment-unchanged", after.Player == before.Player && PlayerEquipment() == mainHeroBefore,
                    "the player hero's equipment is identical", after.Player == before.Player ? "ok" : "changed");

                // ---- locked.*: bestLeg was an upgrade for B but locked in the inventory.
                ctx.Check("locked.not-taken", Get(after.Inv, Key(bestLeg)) == 1 && ItemAt(b, EquipmentIndex.Leg) != bestLeg.StringId,
                    "the locked " + bestLeg.StringId + " is still in the inventory, B did not take it", "inventory " + Get(after.Inv, Key(bestLeg)) + ", B leg " + ItemAt(b, EquipmentIndex.Leg));

                // ---- no-downgrade.*: leave, add a worse body piece, re-enter. Every offer (the two old pieces, the shirt) is worse than what is worn.
                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool left = party.CurrentSettlement == null && PlayerEncounter.Current == null;
                ctx.Check("no-downgrade.left", left, "the main party left the town", left ? "ok" : "still in " + party.CurrentSettlement);
                if (!left)
                {
                    yield break;
                }

                townRoster.AddToCounts(shirt, 1);
                Snap before2 = Take(a, b, service, townRoster, main);
                long secondOffset = CompanionFixture.LogLength();
                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
                Snap after2 = Take(a, b, service, townRoster, main);
                string secondLog = CompanionFixture.ReadLogSince(secondOffset);
                List<string> secondLines = VisitLines(secondLog, townName);
                string diff2;
                ctx.Check("no-downgrade.nothing-changed", Unchanged(before2, after2, out diff2),
                    "equipment, party inventory, town stock, ledgers and gold identical after the second visit", diff2);
                ctx.Check("no-downgrade.no-chat-line", secondLines.Count == 1 && secondLines[0].Contains("nothing changed") && !secondLines[0].Contains("chat line shown"),
                    "one 'town-visit' decision line saying 'nothing changed', no chat line shown",
                    secondLog == null ? "no mod log file" : secondLines.Count + " line(s); " + (secondLines.Count > 0 ? secondLines[0] : SkipDiagnosis(secondLog)));

                // ---- loadout.* (G3): A wears a heavy body piece and wants light armor; the town offers the lighter, weaker shirt.
                CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
                CompanionProfile wish = behavior.GetProfile(a);
                wish.Loadout = new LoadoutPreference(MeleeStyle.Auto, PolearmPreference.Auto, ArmorWeight.Light);
                behavior.SetProfile(a, wish);
                EquipmentElement bodyFound = a.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body);
                List<KeyValuePair<EquipmentElement, int>> parkedForLoadout = CompanionFixture.ParkGear(main);
                try
                {
                    ParkTownGear(townRoster);
                    townRoster.AddToCounts(shirt, 1);
                    a.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(lamellar));
                    SetTownGold(town, TownGold);
                    SetPlayerGold(ReserveMin + GoldAboveReserve);
                    SetAccount(service, a, Balance, true);
                    SetAccount(service, b, Balance, false);
                    visits.RunTownVisit(town);
                    ctx.Check("loadout.visit.bought-light", ItemAt(a, EquipmentIndex.Body) == WornBodyId,
                        "A wears the bought " + WornBodyId, ItemAt(a, EquipmentIndex.Body));
                    int goldAfterFirst = Hero.MainHero.Gold;
                    visits.RunTownVisit(town);
                    ctx.Check("loadout.visit.second-buys-nothing", Hero.MainHero.Gold == goldAfterFirst && ItemAt(a, EquipmentIndex.Body) == WornBodyId,
                        "a second visit moves no gold and keeps the light piece",
                        "gold " + goldAfterFirst + " -> " + Hero.MainHero.Gold + ", body " + ItemAt(a, EquipmentIndex.Body));
                }
                finally
                {
                    CompanionProfile reset = behavior.GetProfile(a);
                    reset.Loadout = LoadoutPreference.Default;
                    behavior.SetProfile(a, reset);
                    a.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, bodyFound);
                    CompanionFixture.ParkGear(main);
                    CompanionFixture.UnparkGear(main, parkedForLoadout);
                }

                // ---- crafted.*: A wears a player-forged head piece that the planned purchase replaces (flag set and reset in one tick, no yield).
                ParkTownGear(townRoster);
                townRoster.AddToCounts(seedHead, 1);
                a.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Head, new EquipmentElement(poorHead));
                SetPlayerGold(ReserveMin + GoldAboveReserve);
                SetAccount(service, a, Balance, true);
                SetAccount(service, b, Balance, false);
                int craftedPrice = PriceOf(town, party, seedHead);
                int craftedTownBefore = Get(SnapshotGear(townRoster), Key(poorHead));
                Snap beforeCrafted = Take(a, b, service, townRoster, main);
                int craftedMainBefore = Get(SnapshotGear(main), Key(poorHead));
                Action removeCrafted = () => main.AddToCounts(poorHead, craftedMainBefore - Get(SnapshotGear(main), Key(poorHead)));
                undo.Add(Step("forged piece in the main inventory", removeCrafted));
                long craftedOffset = CompanionFixture.LogLength();
                undo.Add(Step("player-forged flag", () => CompanionFixture.SetCrafted(poorHead, false)));
                MainPartyVisitResult crafted;
                CompanionFixture.SetCrafted(poorHead, true);
                try
                {
                    crafted = visits.RunTownVisit(town);
                }
                finally
                {
                    CompanionFixture.SetCrafted(poorHead, false);
                }

                Snap afterCrafted = Take(a, b, service, townRoster, main);
                string craftedLog = CompanionFixture.ReadLogSince(craftedOffset);
                MainPartyHeroResult craftedA = crafted.Heroes.Find(h => h.HeroId == a.StringId);
                ctx.Check("crafted.bought", ItemAt(a, EquipmentIndex.Head) == seedHead.StringId && craftedA != null && craftedA.BoughtItemIds.Contains(seedHead.StringId),
                    "A bought " + seedHead.StringId + " and wears it in place of the forged " + poorHead.StringId, ItemAt(a, EquipmentIndex.Head));
                ctx.Check("crafted.in-inventory", Get(SnapshotGear(main), Key(poorHead)) - craftedMainBefore == 1,
                    "the forged " + poorHead.StringId + " is in the main party's inventory exactly +1",
                    (Get(SnapshotGear(main), Key(poorHead)) - craftedMainBefore).ToString("+0;-0;0"));
                ctx.Check("crafted.not-in-town", Get(SnapshotGear(townRoster), Key(poorHead)) == craftedTownBefore,
                    "the town's stock of " + poorHead.StringId + " did not change (" + craftedTownBefore + ")", Get(SnapshotGear(townRoster), Key(poorHead)).ToString());
                ctx.Check("crafted.not-sold", craftedA != null && craftedA.SoldItemIds.Count == 0,
                    "SoldItemIds of A is empty", craftedA == null ? "(no entry)" : string.Join(", ", craftedA.SoldItemIds));
                int craftedDelta = beforeCrafted.Gold - afterCrafted.Gold;
                ctx.Check("crafted.gold", craftedDelta == craftedPrice && crafted.NetCost == craftedPrice,
                    "player gold fell by the price paid (" + craftedPrice + ") with no sale proceeds, NetCost the same",
                    "delta " + craftedDelta + ", net " + crafted.NetCost);
                int keptLines = CompanionFixture.KeptCraftedLines(craftedLog, poorHead);
                ctx.Check("crafted.proof-line", keptLines == 1, "exactly one 'kept crafted item " + poorHead.Name + ": player-forged' line in the mod log",
                    craftedLog == null ? "no mod log file" : keptLines + " line(s)");
                ctx.Check("crafted.no-could-not-pay", crafted.TotalMovedToInventory == 0,
                    "no unit counted as 'the town could not pay' (the chat text claims nothing about it)", crafted.TotalMovedToInventory + " unit(s)");

                removeCrafted();

                // ---- off.*: heads cleared, two seeded head pieces in the market, self-shopping off for both.
                ParkTownGear(townRoster);
                townRoster.AddToCounts(seedHead, 2);
                ClearSlot(a, EquipmentIndex.Head);
                ClearSlot(b, EquipmentIndex.Head);
                SetPlayerGold(ReserveMin + GoldAboveReserve);
                SetAccount(service, a, Balance, false);
                SetAccount(service, b, Balance, false);
                Snap beforeOff = Take(a, b, service, townRoster, main);
                MainPartyVisitResult off = visits.RunTownVisit(town);
                Snap afterOff = Take(a, b, service, townRoster, main);
                string offDiff;
                ctx.Check("off.skip-reason", HeroSkip(off, a) == SkipShopsOff && HeroSkip(off, b) == SkipShopsOff,
                    "both heroes skipped with '" + SkipShopsOff + "'", "A '" + HeroSkip(off, a) + "', B '" + HeroSkip(off, b) + "', visit '" + off.SkipReason + "'");
                ctx.Check("off.no-purchase", Unchanged(beforeOff, afterOff, out offDiff) && off.TotalBought == 0 && !off.ChatShown,
                    "nothing bought, gold/ledgers/equipment/stock identical, no chat line", offDiff + ", bought " + off.TotalBought + ", chat " + off.ChatShown);

                // ---- player-first.*: armor switch ON, the player wears a poor head piece (no hand lock), the inventory holds exactly one
                // better head piece that would also be an upgrade for A. B wears that same best piece (no wish), the market has no gear,
                // so A has nothing to buy and the only thing in play is the inventory step.
                string armorLocksStart = profiles.PlayerArmor.Serialize();
                EquipmentElement playerHead = Hero.MainHero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Head);
                undo.Add(Step("player head and armor locks", () =>
                {
                    Hero.MainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Head, playerHead);
                    profiles.PlayerArmor.Load(armorLocksStart);
                }));
                profiles.PlayerArmor.Load(string.Empty);
                string pfLocks = profiles.PlayerArmor.Serialize();
                Hero.MainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Head, new EquipmentElement(poorHead));
                ParkTownGear(townRoster);
                ClearGear(main);
                main.AddToCounts(bestHead, 1);
                Dress(a);
                Dress(b, P(EquipmentIndex.Head, bestHead));
                SetAccount(service, a, Balance, true);
                SetAccount(service, b, Balance, true);
                SetPlayerGold(ReserveMin + GoldAboveReserve);
                McmState.Set(mcm, true, ReserveMin, DefaultWageDays, AutonomousDefault, 30000, true, true);
                SettingsBridge.Apply();
                bool pfReady = PlayerArmorSettings.Enabled && View(bestHead).Effectiveness >= View(poorHead).Effectiveness * (1 + margin)
                    && SnapshotGear(townRoster).Count == 0 && Same(SnapshotGear(main), Exp(bestHead)) && ItemAt(a, EquipmentIndex.Head) == "(empty)";
                ctx.Check("player-first.precondition", pfReady,
                    "switch on, player head " + poorHead.StringId + ", inventory exactly " + bestHead.StringId + " (an upgrade for both), town gear stock empty, A's head empty",
                    "switch " + PlayerArmorSettings.Enabled + ", inventory " + Describe(SnapshotGear(main)) + ", town " + Describe(SnapshotGear(townRoster)));
                if (pfReady)
                {
                    Snap pfBefore = Take(a, b, service, townRoster, main);
                    MainPartyVisitResult withheld = visits.RunTownVisit(town);
                    Snap pfAfter = Take(a, b, service, townRoster, main);
                    ctx.Check("player-first.piece-stays", Same(pfAfter.Inv, Exp(bestHead)) && ItemAt(a, EquipmentIndex.Head) == "(empty)" && withheld.TotalInventorySlots == 0,
                        "the piece is still in the party inventory, A does not wear it, no inventory slot changed",
                        "inventory " + Describe(pfAfter.Inv) + ", A head " + ItemAt(a, EquipmentIndex.Head) + ", slots " + withheld.TotalInventorySlots);
                    bool lockedSame = profiles.PlayerArmor.Serialize() == pfLocks;
                    ctx.Check("player-first.player-and-locks-unchanged", pfAfter.Player == pfBefore.Player && lockedSame,
                        "the player's equipment and the serialized PlayerArmor locks are unchanged by the visit",
                        "equipment " + (pfAfter.Player == pfBefore.Player ? "same" : "changed") + ", locks " + (lockedSame ? "same" : "changed"));

                    // Control: the same visit with the switch OFF gives the piece to A.
                    McmState.Set(mcm, true, ReserveMin, DefaultWageDays, AutonomousDefault, 30000, true, false);
                    SettingsBridge.Apply();
                    MainPartyVisitResult released = visits.RunTownVisit(town);
                    ctx.Check("player-first.control-off-gives-to-a", ItemAt(a, EquipmentIndex.Head) == bestHead.StringId && Get(SnapshotGear(main), Key(bestHead)) == 0,
                        "with the switch off the same visit gives the piece to A (so the withholding above was the armor switch)",
                        "A head " + ItemAt(a, EquipmentIndex.Head) + ", inventory " + Describe(SnapshotGear(main)) + ", slots " + released.TotalInventorySlots);
                }

                McmState.Set(mcm, true, ReserveMin, DefaultWageDays, AutonomousDefault, 30000, true, false);
                SettingsBridge.Apply();
                Hero.MainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Head, playerHead);
                ClearGear(main);
                ClearSlot(a, EquipmentIndex.Head);
                ClearSlot(b, EquipmentIndex.Head);
                ParkTownGear(townRoster);
                townRoster.AddToCounts(seedHead, 2);

                // ---- modifier.*: the market snapshot rates an offer without its bonus. B (plain) is worn; the only offer is A with a positive
                // modifier whose plain rating is below B but whose modified rating beats B by the margin. Rated with the bonus the planner
                // would buy it (and the equip pass would hand it back later), so no purchase proves the clamp is wired into the snapshot.
                ItemObject modA;
                ItemObject modB;
                ItemModifier modifier;
                bool pairFound = FindModifierPair(town, margin, Math.Min(Balance, GoldAboveReserve), out modA, out modifier, out modB);
                ctx.Check("modifier.precondition", pairFound,
                    "a body piece A with a positive modifier exists whose plain rating is below a body piece B and whose modified rating beats B by the margin",
                    pairFound ? "A " + modA.StringId + " [" + modifier.StringId + "], B " + modB.StringId : "none found in the game data");
                if (pairFound)
                {
                    var modifiedA = new EquipmentElement(modA, modifier);
                    float plainRating = ItemViewMapper.ToView(modA).Effectiveness;
                    float modifiedRating = ItemViewMapper.ToView(modifiedA).Effectiveness;
                    float wornRating = ItemViewMapper.ToView(modB).Effectiveness;
                    bool plainBelow = plainRating < wornRating;
                    bool modifiedBeats = modifiedRating >= wornRating * (1 + margin) && modifiedRating > wornRating;
                    ctx.Check("modifier.control-ratings", plainBelow && modifiedBeats,
                        "A rated plain (ToView(ItemObject)) is below B, and A rated with its modifier (ToView(EquipmentElement)) beats B by the margin " + margin,
                        "plain A " + plainRating + ", modified A " + modifiedRating + ", B " + wornRating);

                    ParkTownGear(townRoster);
                    ClearGear(main);
                    townRoster.AddToCounts(modifiedA, 1);
                    Dress(a, P(EquipmentIndex.Body, modB));
                    Dress(b, P(EquipmentIndex.Body, modB));
                    SetAccount(service, a, Balance, true);
                    SetAccount(service, b, Balance, true);
                    SetPlayerGold(ReserveMin + GoldAboveReserve);
                    SetTownGold(town, TownGold);
                    Snap beforeMod = Take(a, b, service, townRoster, main);
                    MainPartyVisitResult modVisit = visits.RunTownVisit(town);
                    Snap afterMod = Take(a, b, service, townRoster, main);
                    string modDiff;
                    ctx.Check("modifier.no-purchase", modVisit.TotalBought == 0 && Unchanged(beforeMod, afterMod, out modDiff) && ItemAt(a, EquipmentIndex.Body) == modB.StringId
                        && ItemAt(b, EquipmentIndex.Body) == modB.StringId,
                        "neither companion buys " + modA.StringId + " [" + modifier.StringId + "]: gold, ledgers, equipment and stock identical",
                        "bought " + modVisit.TotalBought + ", A body " + ItemAt(a, EquipmentIndex.Body) + ", B body " + ItemAt(b, EquipmentIndex.Body));

                    // Back to the state the next block expects (the undo list restores the rest at the end).
                    Dress(a);
                    Dress(b);
                    ClearGear(main);
                    ParkTownGear(townRoster);
                    townRoster.AddToCounts(seedHead, 2);
                }

                // ---- reserve.*: default settings (reserve 5000 or more), filled balances, gold 300 / 500 / 800.
                SetAccount(service, a, Balance, true);
                SetAccount(service, b, Balance, true);
                int reserveNow = PlayerReserve.Current();
                ctx.Check("reserve.precondition", reserveNow >= 800 && reserveNow == Math.Max(ReserveMin, DefaultWageDays * party.TotalWage),
                    "PlayerReserve.Current() == max(" + ReserveMin + ", " + DefaultWageDays + " x wage " + party.TotalWage + "), above 800", reserveNow.ToString());
                int[] lowGold = { 300, 500, 800 };
                for (int i = 0; i < lowGold.Length; i++)
                {
                    SetPlayerGold(lowGold[i]);
                    if (i == 0)
                    {
                        SuiteLog.ResetSkips();
                    }

                    long lowOffset = CompanionFixture.LogLength();
                    Snap beforeLow = Take(a, b, service, townRoster, main);
                    MainPartyVisitResult low = visits.RunTownVisit(town);
                    Snap afterLow = Take(a, b, service, townRoster, main);
                    CheckReserveSkip(ctx, "reserve.gold" + lowGold[i], low, a, b, beforeLow, afterLow);
                    if (i == 0)
                    {
                        string lowLog = CompanionFixture.ReadLogSince(lowOffset);
                        string skipLine = "skip shopping " + a.Name + ": " + SkipReserve;
                        ctx.Check("reserve.gold300.log-skip-line", lowLog != null && lowLog.Contains(skipLine), "log has '" + skipLine + "'",
                            lowLog == null ? "no mod log file" : lowLog.Contains(skipLine) ? "found" : "not found");
                    }
                }

                // ---- reserve.wage.*: WageDays x daily wage above the minimum reserve decides.
                int wage = party.TotalWage;
                if (wage * MaxWageDays <= ReserveMin)
                {
                    addedTroop = MBObjectManager.Instance.GetObjectTypeList<CharacterObject>()
                        .Where(c => !c.IsHero && c.IsSoldier && c.Tier >= 5)
                        .OrderBy(c => c.StringId, StringComparer.Ordinal).FirstOrDefault();
                    if (addedTroop != null)
                    {
                        addedTroops = 60;
                        party.MemberRoster.AddToCounts(addedTroop, addedTroops);
                        CharacterObject troop = addedTroop;
                        int count = addedTroops;
                        undo.Add(Step("added troops", () => party.MemberRoster.AddToCounts(troop, -count)));
                    }
                }

                int wageNow = party.TotalWage;
                ctx.Log("main party wage " + wage + " -> " + wageNow + (addedTroop != null ? " after adding " + addedTroops + " x " + addedTroop.StringId : " (no troops added)"));
                bool wageOk = wageNow > 0 && wageNow * MaxWageDays > ReserveMin;
                ctx.Check("reserve.wage.precondition", wageOk, "the main party's daily wage x " + MaxWageDays + " exceeds the minimum reserve " + ReserveMin,
                    "TotalWage " + wageNow);
                if (wageOk)
                {
                    int days = Math.Min(MaxWageDays, ReserveMin / wageNow + 1);
                    McmState.Set(mcm, true, ReserveMin, days, AutonomousDefault, 30000, true, false);
                    SettingsBridge.Apply();
                    int floor = PlayerReserve.Current();
                    ctx.Check("reserve.wage.floor", floor == days * party.TotalWage && floor > ReserveMin,
                        "PlayerReserve.Current() == " + days + " x " + party.TotalWage + " and above the minimum " + ReserveMin, floor.ToString());
                    int[] floorGold = { floor, floor - 1 };
                    string[] names = { "at", "below" };
                    for (int i = 0; i < floorGold.Length; i++)
                    {
                        SetPlayerGold(floorGold[i]);
                        Snap beforeFloor = Take(a, b, service, townRoster, main);
                        MainPartyVisitResult atFloor = visits.RunTownVisit(town);
                        Snap afterFloor = Take(a, b, service, townRoster, main);
                        CheckReserveSkip(ctx, "reserve.wage." + names[i], atFloor, a, b, beforeFloor, afterFloor);
                    }

                    // Control: the same market and balances with ample gold DO buy, so the skips above come from the reserve.
                    SetPlayerGold(floor + GoldAboveReserve);
                    MainPartyVisitResult control = visits.RunTownVisit(town);
                    ctx.Check("reserve.control-buys", control.TotalBought >= 1 && control.ChatShown,
                        "with ample gold above the floor the same companions buy (proves the skips came from the reserve) and one chat line is shown",
                        "bought " + control.TotalBought + ", chat " + control.ChatShown);
                }
            }
            finally
            {
                for (int i = undo.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        undo[i].Value();
                    }
                    catch (Exception ex)
                    {
                        undoErrors.Add(undo[i].Key + ": " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }

            ctx.Check("cleanup.no-undo-errors", undoErrors.Count == 0, "every restore step ran without error", undoErrors.Count == 0 ? "ok" : string.Join("; ", undoErrors));
            bool heroesGone = (a == null || (a.Clan != Clan.PlayerClan && !profiles.ManagedHeroes().Contains(a) && StoredAccount(service, a) == null))
                && (b == null || (b.Clan != Clan.PlayerClan && !profiles.ManagedHeroes().Contains(b) && StoredAccount(service, b) == null));
            ctx.Check("cleanup.companions-removed", heroesGone, "both hired companions left the clan, are not managed and hold no account", heroesGone ? "ok" : "still present");
            string accountDiff = DescribeAccountDiff(accountsBefore, SnapshotAccounts(allowance));
            ctx.Check("cleanup.accounts-restored", accountDiff.Length == 0,
                "every stored allowance account (all heroes) is exactly as before the scenario, none added, none lost",
                accountDiff.Length == 0 ? "ok" : accountDiff);
            ctx.Check("cleanup.player-gold", Hero.MainHero.Gold == playerGoldStart, "player gold back at " + playerGoldStart, Hero.MainHero.Gold.ToString());
            bool townBack = town.SettlementComponent.Gold == townGoldStart && Same(Snapshot(townRoster, null), townBaseline);
            ctx.Check("cleanup.town-restored", townBack, "town gold and full stock as before", townBack ? "ok" : "gold " + town.SettlementComponent.Gold + " (was " + townGoldStart + "), stock differs " + !Same(Snapshot(townRoster, null), townBaseline));
            ctx.Check("cleanup.inventory-restored", CountGear(main) == parkedGear.Count, parkedGear.Count + " parked gear row(s) back", CountGear(main) + " gear row(s)");
            bool settingsBack = AllowanceSettings.Current.PlayerMinimumReserve == mcmStart.Reserve && AllowanceSettings.Current.WageDays == mcmStart.WageDays
                && AllowanceSettings.Current.Enabled == mcmStart.Enabled && PlayerArmorSettings.Enabled == mcmStart.PlayerArmor;
            ctx.Check("cleanup.settings-restored", settingsBack, "MCM and the settings objects as before", settingsBack ? "ok" : "differ");
            bool locksBack = (locks.GetInventoryLocks() ?? Enumerable.Empty<string>()).OrderBy(x => x).SequenceEqual(originalLocks.OrderBy(x => x));
            ctx.Check("cleanup.locks-restored", locksBack, "inventory locks as before", locksBack ? "ok" : "differ");
            ctx.Check("cleanup.mainhero-equipment", PlayerEquipment() == mainHeroBefore, "the player hero's equipment unchanged over the whole scenario",
                PlayerEquipment() == mainHeroBefore ? "ok" : "changed");
        }

        #region Checks

        private static void CheckReserveSkip(IScenarioContext ctx, string prefix, MainPartyVisitResult visit, Hero a, Hero b, Snap before, Snap after)
        {
            string diff;
            ctx.Check(prefix + ".skip-reason", HeroSkip(visit, a) == SkipReserve && HeroSkip(visit, b) == SkipReserve,
                "both heroes skipped with '" + SkipReserve + "'", "A '" + HeroSkip(visit, a) + "', B '" + HeroSkip(visit, b) + "', visit '" + visit.SkipReason + "'");
            ctx.Check(prefix + ".buys-nothing", Unchanged(before, after, out diff) && visit.TotalBought == 0 && visit.NetCost == 0,
                "nothing bought, player gold/ledgers/equipment/stock unchanged", diff + ", bought " + visit.TotalBought + ", net " + visit.NetCost);
            ctx.Check(prefix + ".no-chat-line", !visit.ChatShown, "no chat line (the reserve stops quietly, log only)", visit.ChatShown ? "line shown" : "none");
        }

        private static string HeroSkip(MainPartyVisitResult visit, Hero hero)
        {
            MainPartyHeroResult entry = visit.Heroes.Find(h => h.HeroId == hero.StringId);
            return entry == null ? "(no entry)" : entry.SkipReason ?? "(ran)";
        }

        private static List<string> VisitLines(string log, string townName)
        {
            string marker = "town-visit " + townName + ":";
            return log == null
                ? new List<string>()
                : log.Split('\n').Where(l => l.Contains(marker)).ToList();
        }

        private static string SkipDiagnosis(string log)
        {
            string line = log.Split('\n').FirstOrDefault(l => l.Contains("skip town-visit") || l.Contains("main party town visit"));
            return line == null ? "no town-visit skip or error line" : line.Trim();
        }

        private static int LoggedNet(List<string> lines)
        {
            if (lines.Count != 1)
            {
                return int.MinValue;
            }

            Match m = Regex.Match(lines[0], @"net cost (-?\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : int.MinValue;
        }

        #endregion

        #region State and gold

        /// <summary>Everything a "nothing changed" claim covers.</summary>
        private sealed class Snap
        {
            public int Gold;
            public int AGold;
            public int BGold;
            public int ABal;
            public int BBal;
            public string ASig;
            public string BSig;
            public string Player;
            public Dictionary<string, int> Town;
            public Dictionary<string, int> Inv;
        }

        private static Snap Take(Hero a, Hero b, AllowanceService service, ItemRoster townRoster, ItemRoster main)
        {
            AllowanceAccount accountA = StoredAccount(service, a);
            AllowanceAccount accountB = StoredAccount(service, b);
            return new Snap
            {
                Gold = Hero.MainHero.Gold,
                AGold = a.Gold,
                BGold = b.Gold,
                ABal = accountA != null ? accountA.Balance : -1,
                BBal = accountB != null ? accountB.Balance : -1,
                ASig = Signature(a),
                BSig = Signature(b),
                Player = PlayerEquipment(),
                Town = SnapshotGear(townRoster),
                Inv = SnapshotGear(main),
            };
        }

        private static bool Unchanged(Snap before, Snap after, out string diff)
        {
            var parts = new List<string>();
            if (before.Gold != after.Gold)
            {
                parts.Add("player gold " + (after.Gold - before.Gold).ToString("+0;-0;0"));
            }

            if (before.ABal != after.ABal || before.BBal != after.BBal)
            {
                parts.Add("ledger A " + (after.ABal - before.ABal).ToString("+0;-0;0") + ", B " + (after.BBal - before.BBal).ToString("+0;-0;0"));
            }

            if (before.AGold != after.AGold || before.BGold != after.BGold)
            {
                parts.Add("hero gold changed");
            }

            if (before.ASig != after.ASig || before.BSig != after.BSig)
            {
                parts.Add("equipment changed");
            }

            if (before.Player != after.Player)
            {
                parts.Add("player equipment changed");
            }

            if (!Same(before.Town, after.Town))
            {
                parts.Add("town stock " + Describe(after.Town));
            }

            if (!Same(before.Inv, after.Inv))
            {
                parts.Add("party inventory " + Describe(after.Inv));
            }

            diff = parts.Count == 0 ? "unchanged" : string.Join("; ", parts);
            return parts.Count == 0;
        }

        private static void SetPlayerGold(int target)
        {
            int diff = Hero.MainHero.Gold - target;
            if (diff > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, diff, true);
            }
            else if (diff < 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, -diff, true);
            }
        }

        private static void SetTownGold(Settlement town, int gold)
        {
            town.SettlementComponent.ChangeGold(gold - town.SettlementComponent.Gold);
        }

        private static void RestoreTown(Settlement town, int gold, ItemRoster roster, Dictionary<string, int> baseline, Dictionary<string, EquipmentElement> elements)
        {
            SetTownGold(town, gold);
            Dictionary<string, int> now = Snapshot(roster, elements);
            foreach (string key in now.Keys.Union(baseline.Keys).ToList())
            {
                int diff = Get(baseline, key) - Get(now, key);
                EquipmentElement element;
                if (diff != 0 && elements.TryGetValue(key, out element))
                {
                    roster.AddToCounts(element, diff);
                }
            }
        }

        private static KeyValuePair<string, Action> Step(string name, Action action)
        {
            return new KeyValuePair<string, Action>(name, action);
        }

        private static readonly FieldInfo AccountsField = typeof(AllowanceBehavior).GetField("_accounts", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>The behavior's own account dictionary (every stored entry, trip fields included); null when it cannot be reached.</summary>
        private static Dictionary<Hero, AllowanceData> StoredEntries(AllowanceBehavior behavior)
        {
            return AccountsField == null ? null : AccountsField.GetValue(behavior) as Dictionary<Hero, AllowanceData>;
        }

        private static AllowanceData CloneEntry(AllowanceData d)
        {
            return new AllowanceData
            {
                Version = d.Version,
                Percent = d.Percent,
                Unlimited = d.Unlimited,
                Balance = d.Balance,
                ShopsOnOwn = d.ShopsOnOwn,
                TripPhase = d.TripPhase,
                TripCancelReason = d.TripCancelReason,
                TripTargetId = d.TripTargetId,
                TripStartedAtDays = d.TripStartedAtDays,
                LastPurchaseDay = d.LastPurchaseDay,
            };
        }

        /// <summary>Every stored entry of every hero with all its fields, copied from the behavior's own dictionary.</summary>
        private static Dictionary<Hero, AllowanceData> SnapshotAccounts(AllowanceBehavior behavior)
        {
            var map = new Dictionary<Hero, AllowanceData>();
            Dictionary<Hero, AllowanceData> live = StoredEntries(behavior);
            if (live != null)
            {
                foreach (KeyValuePair<Hero, AllowanceData> entry in live)
                {
                    if (entry.Key != null && entry.Value != null)
                    {
                        map[entry.Key] = CloneEntry(entry.Value);
                    }
                }
            }

            return map;
        }

        /// <summary>Puts the stored entries back to the snapshot, each hero in its own try; throws once with every error collected.</summary>
        private static void RestoreAccounts(AllowanceBehavior behavior, Dictionary<Hero, AllowanceData> saved)
        {
            Dictionary<Hero, AllowanceData> live = StoredEntries(behavior);
            if (live == null)
            {
                throw new InvalidOperationException("AllowanceBehavior._accounts not reachable");
            }

            var errors = new List<string>();
            foreach (Hero hero in live.Keys.Where(h => h != null && !saved.ContainsKey(h)).ToList())
            {
                try
                {
                    behavior.RemoveAccount(hero);
                    live.Remove(hero);
                }
                catch (Exception ex)
                {
                    errors.Add(hero.StringId + ": " + ex.GetType().Name + " " + ex.Message);
                }
            }

            foreach (KeyValuePair<Hero, AllowanceData> entry in saved)
            {
                try
                {
                    live[entry.Key] = CloneEntry(entry.Value);
                }
                catch (Exception ex)
                {
                    errors.Add(entry.Key.StringId + ": " + ex.GetType().Name + " " + ex.Message);
                }
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join("; ", errors));
            }
        }

        private static string DescribeAccountDiff(Dictionary<Hero, AllowanceData> expected, Dictionary<Hero, AllowanceData> actual)
        {
            var diffs = new List<string>();
            foreach (KeyValuePair<Hero, AllowanceData> entry in expected)
            {
                AllowanceData now;
                if (!actual.TryGetValue(entry.Key, out now))
                {
                    diffs.Add(entry.Key.StringId + " lost");
                }
                else if (AccountText(now) != AccountText(entry.Value))
                {
                    diffs.Add(entry.Key.StringId + " " + AccountText(entry.Value) + " -> " + AccountText(now));
                }
            }

            foreach (Hero hero in actual.Keys)
            {
                if (!expected.ContainsKey(hero))
                {
                    diffs.Add(hero.StringId + " added (" + AccountText(actual[hero]) + ")");
                }
            }

            return string.Join("; ", diffs);
        }

        private static string AccountText(AllowanceData d)
        {
            return "v" + d.Version + " weekly " + d.Percent + ", unlimited " + d.Unlimited + ", balance " + d.Balance + ", shops " + d.ShopsOnOwn
                + ", trip " + d.TripPhase + "/" + d.TripCancelReason + "/" + (d.TripTargetId ?? string.Empty) + "/" + d.TripStartedAtDays + ", last purchase " + d.LastPurchaseDay;
        }

        private static AllowanceAccount StoredAccount(AllowanceService service, Hero hero)
        {
            AllowanceAccount account;
            return service.TryGetAccount(hero, out account) ? account : null;
        }

        private static void SetAccount(AllowanceService service, Hero hero, int balance, bool shopsOnOwn)
        {
            service.Save(hero, new AllowanceAccount(Weekly, false, balance, shopsOnOwn));
        }

        /// <summary>The MCM values this scenario fixes; written back in the finally.</summary>
        private sealed class McmState
        {
            public bool Enabled;
            public int Reserve;
            public int WageDays;
            public int Autonomous;
            public int Cap;
            public bool Messages;
            public bool PlayerArmor;

            public static McmState Read(CompanionSuiteMcmSettings m)
            {
                return new McmState
                {
                    Enabled = m.AllowanceEnabled,
                    Reserve = m.PlayerMinimumReserve,
                    WageDays = m.AllowanceWageDays,
                    Autonomous = m.AllowanceAutonomousDefaultPercent,
                    Cap = m.AllowanceCap,
                    Messages = m.ShowAllowanceMessages,
                    PlayerArmor = m.PlayerArmorAutoEquip,
                };
            }

            public void Write(CompanionSuiteMcmSettings m)
            {
                Set(m, Enabled, Reserve, WageDays, Autonomous, Cap, Messages, PlayerArmor);
            }

            public static void Set(CompanionSuiteMcmSettings m, bool enabled, int reserve, int wageDays, int autonomous, int cap, bool messages, bool playerArmor)
            {
                m.AllowanceEnabled = enabled;
                m.PlayerMinimumReserve = reserve;
                m.AllowanceWageDays = wageDays;
                m.AllowanceAutonomousDefaultPercent = autonomous;
                m.AllowanceCap = cap;
                m.ShowAllowanceMessages = messages;
                m.PlayerArmorAutoEquip = playerArmor;
            }
        }

        #endregion

        #region Items and rosters

        private static ItemView View(ItemObject item)
        {
            return ItemViewMapper.ToView(item);
        }

        private static ItemObject PickPoor(ItemObject.ItemTypeEnum type)
        {
            return MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == type && i.Difficulty == 0 && !i.NotMerchandise && View(i).Effectiveness > 0f)
                .OrderBy(i => View(i).Effectiveness).ThenBy(i => i.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private static ItemObject PickBest(ItemObject.ItemTypeEnum type)
        {
            return MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == type && i.Difficulty == 0 && !i.NotMerchandise)
                .OrderByDescending(i => View(i).Effectiveness).ThenBy(i => i.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// The cheapest piece of the type that the planner's own criteria accept as an upgrade of <paramref name="poor"/> (margin, per-item
        /// share, affordable net of resale), ungated, not the best piece (so the hero wearing the best one does not want it).
        /// </summary>
        private static ItemObject PickSeed(ItemObject.ItemTypeEnum type, ItemObject poor, ItemObject best, Settlement town, int budget)
        {
            MobileParty party = MobileParty.MainParty;
            ShoppingSettings s = LeaderShoppingService.Settings;
            float poorEff = View(poor).Effectiveness;
            int resale = Math.Min(town.Town.GetItemPrice(new EquipmentElement(poor), party, true), TownGold);
            return MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == type && i.Difficulty == 0 && !i.NotMerchandise && i != poor && i != best
                    && View(i).Effectiveness <= View(best).Effectiveness
                    && string.IsNullOrEmpty(View(i).RequiredSkillId)
                    && View(i).Effectiveness >= poorEff * (1 + s.ImprovementMargin + 0.05)
                    && PriceOf(town, party, i) > 0
                    && PriceOf(town, party, i) <= s.MaxShareOfBudgetPerItem * budget
                    && PriceOf(town, party, i) - resale <= budget)
                .OrderBy(i => PriceOf(town, party, i)).ThenBy(i => i.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Finds body piece A with a positive modifier M of its own group and a body piece B so that A plain &lt; B (clearly) and A with M beats B by
        /// the margin (clearly); A must be buyable under the planner's own criteria (no skill, price within the per-item share).
        /// </summary>
        private static bool FindModifierPair(Settlement town, double margin, int budget, out ItemObject a, out ItemModifier modifier, out ItemObject b)
        {
            a = null;
            modifier = null;
            b = null;
            MobileParty party = MobileParty.MainParty;
            ShoppingSettings s = LeaderShoppingService.Settings;
            List<ItemObject> bodies = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == ItemObject.ItemTypeEnum.BodyArmor && i.Difficulty == 0 && !i.NotMerchandise && View(i).Effectiveness > 0f)
                .OrderBy(i => i.StringId, StringComparer.Ordinal).ToList();
            foreach (ItemObject candidate in bodies)
            {
                ItemModifierGroup group = candidate.ItemComponent != null ? candidate.ItemComponent.ItemModifierGroup : null;
                if (group == null || !string.IsNullOrEmpty(View(candidate).RequiredSkillId))
                {
                    continue;
                }

                float plain = View(candidate).Effectiveness;
                foreach (ItemModifier m in group.ItemModifiers.OrderBy(x => x.StringId, StringComparer.Ordinal))
                {
                    var element = new EquipmentElement(candidate, m);
                    float modified = ItemViewMapper.ToView(element).Effectiveness;
                    int price = town.Town.GetItemPrice(element, party, false);
                    if (modified <= plain * 1.2f || price <= 0 || price > s.MaxShareOfBudgetPerItem * budget)
                    {
                        continue;
                    }

                    ItemObject worn = bodies
                        .Where(w => w != candidate && View(w).Effectiveness > plain * 1.02f && View(w).Effectiveness * (1 + margin + 0.02) <= modified)
                        .OrderByDescending(w => View(w).Effectiveness).ThenBy(w => w.StringId, StringComparer.Ordinal).FirstOrDefault();
                    if (worn != null)
                    {
                        a = candidate;
                        modifier = m;
                        b = worn;
                        return true;
                    }
                }
            }

            return false;
        }

        private static int PriceOf(Settlement town, MobileParty party, ItemObject item)
        {
            return town.Town.GetItemPrice(new EquipmentElement(item), party, false);
        }

        private static KeyValuePair<EquipmentIndex, ItemObject> P(EquipmentIndex slot, ItemObject item)
        {
            return new KeyValuePair<EquipmentIndex, ItemObject>(slot, item);
        }

        private static void Dress(Hero hero, params KeyValuePair<EquipmentIndex, ItemObject>[] pieces)
        {
            CompanionFixture.ClearBattleEquipment(hero);
            foreach (KeyValuePair<EquipmentIndex, ItemObject> piece in pieces)
            {
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(piece.Key, new EquipmentElement(piece.Value));
            }
        }

        private static void ClearSlot(Hero hero, EquipmentIndex slot)
        {
            hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(slot, new EquipmentElement());
        }

        private static string ItemAt(Hero hero, EquipmentIndex slot)
        {
            ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot(slot).Item;
            return item != null ? item.StringId : "(empty)";
        }

        private static string Signature(Hero hero)
        {
            return EquipmentSignature(hero.BattleEquipment);
        }

        private static string PlayerEquipment()
        {
            return EquipmentSignature(Hero.MainHero.BattleEquipment);
        }

        private static string EquipmentSignature(Equipment equipment)
        {
            var parts = new List<string>();
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                EquipmentElement element = equipment.GetEquipmentFromSlot((EquipmentIndex)slot);
                parts.Add(element.Item != null
                    ? element.Item.StringId + "/" + (element.ItemModifier != null ? element.ItemModifier.StringId : string.Empty)
                    : "-");
            }

            return string.Join(";", parts);
        }

        private static bool IsGear(ItemObject item)
        {
            return item != null && ItemViewMapper.CategoryOf(item) != ItemCategory.Other;
        }

        private static string Key(ItemObject item)
        {
            return item.StringId + "|";
        }

        private static string Key(EquipmentElement element)
        {
            return element.Item.StringId + "|" + (element.ItemModifier != null ? element.ItemModifier.StringId : string.Empty);
        }

        /// <summary>Expected gear snapshot: one row per listed item (a repeated item adds up).</summary>
        private static Dictionary<string, int> Exp(params ItemObject[] items)
        {
            var rows = new Dictionary<string, int>();
            foreach (ItemObject item in items)
            {
                rows[Key(item)] = Get(rows, Key(item)) + 1;
            }

            return rows;
        }

        private static Dictionary<string, int> Snapshot(ItemRoster roster, Dictionary<string, EquipmentElement> elements)
        {
            return SnapshotWhere(roster, elements, x => true);
        }

        private static Dictionary<string, int> SnapshotGear(ItemRoster roster)
        {
            return SnapshotWhere(roster, null, IsGear);
        }

        private static Dictionary<string, int> SnapshotWhere(ItemRoster roster, Dictionary<string, EquipmentElement> elements, Func<ItemObject, bool> accept)
        {
            var rows = new Dictionary<string, int>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0 && accept(row.EquipmentElement.Item))
                {
                    string key = Key(row.EquipmentElement);
                    rows[key] = Get(rows, key) + row.Amount;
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
            int amount;
            return rows.TryGetValue(key, out amount) ? amount : 0;
        }

        private static bool Same(Dictionary<string, int> x, Dictionary<string, int> y)
        {
            return x.Count == y.Count && x.All(pair => Get(y, pair.Key) == pair.Value);
        }

        private static string Describe(Dictionary<string, int> rows)
        {
            return rows.Count == 0 ? "(none)" : string.Join(", ", rows.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key.TrimEnd('|') + " x" + p.Value));
        }

        private static List<KeyValuePair<EquipmentElement, int>> ParkGear(ItemRoster roster)
        {
            var parked = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.Amount > 0 && IsGear(row.EquipmentElement.Item))
                {
                    parked.Add(new KeyValuePair<EquipmentElement, int>(row.EquipmentElement, row.Amount));
                }
            }

            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                roster.AddToCounts(entry.Key, -entry.Value);
            }

            return parked;
        }

        private static void ClearGear(ItemRoster roster)
        {
            ParkGear(roster);
        }

        /// <summary>Removes the town's gear stock; the baseline restore in the finally puts it back.</summary>
        private static void ParkTownGear(ItemRoster roster)
        {
            ParkGear(roster);
        }

        private static int CountGear(ItemRoster roster)
        {
            int rows = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.Amount > 0 && IsGear(row.EquipmentElement.Item))
                {
                    rows++;
                }
            }

            return rows;
        }

        #endregion
    }
}
