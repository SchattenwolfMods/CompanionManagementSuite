# Allowance & Muster - Spec

Feature spec for the Companion Management Suite (game v1.5.7 + War Sails/NavalDLC v1.3.7).
Ticket: T-0590 (agent vault). Architecture baseline: `SPEC.md`. Public repo -> English only.

Provenance: the feature *ideas* come from a third-party Workshop mod that has no published source
and no license. Nothing is copied from it - no code, no texts, no art, no name. Everything below is an
own design on vanilla anchors (workspace fork gate).

Working names (own): **Allowance** = per-leader shopping budget; **Muster plan** = per-leader troop
composition target; **Muster window** = the per-leader dashboard screen.

## Problem

Companions and family members who lead their own clan party are frozen in time. Vanilla never improves
a hero's gear after creation (no behavior buys or swaps hero equipment; verified by decompile, see
Kontext), and the suite's Auto-Equip deliberately skips heroes outside the main party. Their troops
grow by a weighted-random upgrade pick and by recruiting whatever volunteers happen to be in the next
settlement, so the player cannot shape an army the leader keeps. The only remedy today is
micromanagement: call the party back, re-equip by hand, swap troops in the party screen. The player
(The maintainer) wants these leaders to look after themselves with a budget the player controls, shaped by a
per-leader plan, and wants that control in polished in-game dashboards (Gauntlet), not MCM lists.

## Kontext

Read before writing (file:line verified in this repo at `119cd6e`, vanilla facts verified by ilspycmd
against the 1.5.7 DLLs).

Suite code:
- Auto-Equip selection core is engine-free and source-agnostic but has no price: `ItemView`
  (`src/Equip/ItemView.cs:9`), `IArmorSelector.SelectArmor` (`src/Equip/ArmorSelector.cs:14`),
  `IWeaponSelector.SelectWeapons` (`src/Equip/WeaponSelector.cs:17`, max 4 slots), ranking
  `ItemRanking.IsBetter` (`src/Equip/ItemRanking.cs:13`), skill gate `ArmorSelector.IsUsable`
  (`src/Equip/ArmorSelector.cs:83`), mount only for Cavalry/HorseArcher (`ArmorSelector.cs:25,35-42`).
- The applier is hard-wired to the main party roster: `EquipApplier.EquipHero`
  (`src/Integration/EquipApplier.cs:40-42`), swap with roster bookkeeping `TrySwapSlot` (`:172`),
  worn items as candidates (`:121`).
- Heroes with their own party are excluded on purpose: `AutoEquipService` (`src/Integration/AutoEquipService.cs:54,85`),
  `PartyRoleService.Heroes()` (`src/Integration/PartyRoleService.cs:152`), `HeroEligibility.IsInMainParty`
  (`src/Integration/HeroEligibility.cs:27`).
- Party creation exists, management of existing parties does not: `ClanPartyService.CreatePartyFor`
  (`src/Integration/ClanPartyService.cs:86`).
- UI: own Gauntlet screen pattern `RosterGauntletScreen` (`src/UI/Gauntlet/RosterGauntletScreen.cs:16-62`),
  Alt+A hotkey polling (`src/CompanionSuiteSubModule.cs:72-90`), prefab `GUI/Prefabs/CompanionSuiteRoster.xml`
  (plain widgets, no vanilla brushes). UIExtenderEx is optional and used only for a VM mixin
  (`src/UI/ClanLordRoleBadgeMixin.cs:19`, `src/UI/UiExtensionBridge.cs:17-31`); no prefab extension yet.
- Config: MCM `AttributeGlobalSettings`, groups 1-5 (`src/Config/CompanionSuiteMcmSettings.cs:16-20`),
  bridged by `SettingsBridge.Apply` (`src/Config/SettingsBridge.cs:14`). MCM and UIExtenderEx are
  `Optional="true"` (`src/SubModule.xml:14-15`). No Harmony, no ButterLib in the project.
- Persistence: `CompanionSuiteSaveDefiner` base id `5_713_100`, class id 1 used
  (`src/Persistence/CompanionSuiteSaveDefiner.cs:15,21`); `CompanionSuiteBehavior.SyncData`
  (`src/Persistence/CompanionSuiteBehavior.cs:26`) registers only `OnSessionLaunchedEvent` (`:21-24`).
- Tests: xUnit net10.0 links `src/{Core,Suitability,Equip,PartyRoles,Development,Assignments,Lords,Building}/*.cs`
  (`tests/CompanionSuite.Tests/CompanionSuite.Tests.csproj:23-30`); 131 tests. In-game scenarios
  in `tests/InGame/CompanionManagementSuite.Scenarios/` (`IScenario`, `ctx.Check`, `CompanionFixture`).
- csproj: .NET Framework 4.8, LangVersion 7.3; new source folders need a `<Compile Include>`
  (`src/CompanionSuite.csproj:112-126`).

Vanilla anchors (decompiled, 1.5.7):
- **Party money = leader's gold.** `MobileParty.PartyTradeGold` returns/sets `LeaderHero.Gold` for lord
  parties. `DefaultClanFinanceModel.AddPartyExpense` pays wages from it daily and tops it up from the
  clan to `ClanFinanceModel.PartyGoldLowerThreshold` (5000) for every war party whose leader is not
  the clan leader. On death `KillCharacterAction` gives the victim's gold to the clan leader.
- Wage limit: `MobileParty.PaymentLimit`, `SetWagePaymentLimit(int)`, unlimited = 10000; slider VM
  `ClanFinanceExpenseItemVM` (max 2000 in UI).
- Clan > Parties: VM `ClanPartiesVM.CurrentSelectedParty : ClanPartyItemVM` (abstract, `Hero Leader`);
  prefab `Modules/SandBox/GUI/Prefabs/Clan/ClanPartiesRightPanel.xml`, wage block anchored on
  `Widget Id="PartiesWageCapParent"`; NavalDLC ships an overriding `ClanPartiesRightPanel.xml` with
  the same anchor.
- Market: stock in `Settlement.ItemRoster` (= `town.Owner.ItemRoster`), price
  `Town.GetItemPrice(EquipmentElement, MobileParty, bool isSelling)`, transfer
  `SellItemsAction.Apply(sellerParty, buyerParty, ItemRosterElement, int, Settlement)` (used by vanilla
  AI in both directions), gold `GiveGoldAction.ApplyBetweenCharacters(Hero, Hero, int, bool)`.
  Items come from `MBObjectManager` -> modded items included.
- Troop upgrades: `PartyUpgraderCampaignBehavior.UpgradeReadyTroops` runs daily and after map events
  for every non-main party (companion parties included); target pick weighted by
  `PartyTroopUpgradeModel.GetUpgradeChanceForTroopUpgrade`. NavalDLC overrides the upgrade model
  (`NavalDLCPartyTroopUpgradeModel`, gold cost only).
- Recruitment: `RecruitmentCampaignBehavior.OnBeforeSettlementEntered` -> `CheckRecruiting` for every
  lord party (companion parties included), index cap from
  `VolunteerModel.MaximumIndexHeroCanRecruitFromHero`, cost `PartyWageModel.GetTroopRecruitmentCost`,
  paid from leader gold. Apply logic is private.
- Troop tree: `CultureObject.BasicTroop/EliteBasicTroop` + `CharacterObject.UpgradeTargets` (works for
  modded cultures); class via `CharacterObject.GetFormationClass()`/`IsMounted`/`IsRanged`.
- Party AI: `MobileParty.SetMoveGoToSettlement(Settlement, NavigationType, bool)`,
  `MobilePartyAi.RethinkAtNextHourlyTick`, `CampaignEvents.AiHourlyTickEvent` with `PartyThinkParams.AddBehaviorScore`; state `Army`, `MapEvent`,
  `SiegeEvent`, `BesiegedSettlement`, `Settlement.IsUnderSiege`, `FactionManager.IsAtWarAgainstFaction`.
  Events: `WeeklyTickEvent`, `SettlementEntered`, `HourlyTickPartyEvent`, `OnSiegeEventStartedEvent`,
  `WarDeclared`, `HeroKilledEvent`.
- Dialog: player lines attach to `hero_main_options` (vanilla `CompanionRolesCampaignBehavior` does
  this). No remote talk in vanilla - only meeting on the map or in the same settlement.

## Decisions

Each decision has a recommended option (**bold**). The maintainer confirms or overrides them at Gate 2.

| # | Question | Options | Recommendation and why |
|---|----------|---------|------------------------|
| D1 | Where does the allowance live? | (a) **virtual ledger**: the mod tracks a per-leader balance, gold stays with the player until the moment of a purchase; (b) real gold moved weekly into the leader's `Hero.Gold` | **(a).** `Hero.Gold` is the party's wage purse and vanilla refills it to 5000 from the clan daily; real allowance gold there would be eaten by wages and vanilla recruiting, and the balance shown would be meaningless. The ledger is exact, nothing is stranded if the mod is removed, and "give it back" is instant. Trade-off: the player can spend the gold in the meantime; the purchase then stops at the player's minimum reserve and says so. |
| D2 | Who is managed? | (a) **every clan party leader except the player** (companions and family); (b) wanderer companions only | **(a).** SPEC.md treats family and companions the same (decision 8); the vanilla gap is identical. |
| D3 | Opt-in for spending player gold | (a) **allowance starts at 0 per leader; setting an amount or "unlimited" in the panel is the opt-in**; (b) an MCM default allowance applied to all leaders | **(a).** Spending gold is irreversible; the workspace rule wants irreversible automation behind an explicit choice. MCM still offers a default for newly created parties, shipped as 0. |
| D4 | Relation to the existing Auto-Equip | (a) **shared selection core, separate trigger and source**: market shopping reuses `ArmorSelector`/`WeaponSelector`/`ItemRanking` through a new price-aware planner; Auto-Equip stays as is for the main party; (b) replace Auto-Equip with one shopping engine for everyone; (c) fully separate code | **(a).** One "brain" for what fits a hero (archetype, skill gate, ammo pairing), no duplicate logic, no behavior change for the main party. A leader who rejoins the main party is handled by the existing Auto-Equip as before. |
| D5 | Relation to party support roles | (a) **unchanged and separate**; (b) extend roles to companion parties | **(a).** A companion party usually has one hero, the leader, who already holds every role in vanilla. Extending roles is a separate feature -> backlog if wanted. |
| D6 | Who pays for troops? | (a) **the party's own gold as in vanilla** (clan-refilled `PartyTradeGold`); the allowance pays for gear only; (b) an equipment/troop share of the allowance like the reference | **(a).** Vanilla already pays every recruit and upgrade of these parties from the clan via the daily refill. A troop share would create a second pocket for the same costs and need vanilla's own spending switched off. The muster plan steers *what* is bought, not *who* pays. The "equipment/troop share" settings are therefore dropped. |
| D7 | How are upgrades steered toward the plan? | (a) **GameModel decorator** around the active `PartyTroopUpgradeModel` (wraps NavalDLC's model, changes only target choice for plan-managed parties); (b) Harmony patch on `UpgradeReadyTroops`; (c) own upgrade engine | **(a).** Patch-free, keeps vanilla costs, XP rules and NavalDLC perks; parties without a plan are untouched. |
| D8 | How is recruiting steered? | (a) **plan-managed parties skip vanilla recruiting; an own recruiter on settlement entry buys only troops that lead to the plan, paid like vanilla**; (b) let vanilla recruit and release unwanted troops afterwards | **(a).** (b) wastes the clan's gold on troops that are thrown away. Mechanism: decorator on `VolunteerModel` if its callers allow it ([OPEN] O3), otherwise an isolated Harmony prefix on `CheckRecruiting` (requires adding Harmony). |
| D9 | Releasing unwanted troops | (a) **MCM switch, default off; when on: only if the party is at its size limit, at most N per week, lowest tier first**; (b) always on | **(a).** Releasing troops is irreversible. |
| D10 | How are orders given? | (a) **dialog lines when the player meets the leader + the same commands as buttons in the Clan panel**; (b) dialog only | **(a).** Vanilla has no remote talk, so a dialog-only order needs a meeting on the map; the panel button makes the feature usable from anywhere. Both call the same command. |
| D11 | UI layout | (a) **compact panel in Clan > Parties below the wage control (allowance slider, balance, unlimited, self-shopping toggle, "Send to market", "Muster plan...") + one own Muster window per leader (allowance details, last purchases, troop plan); window also reachable from the Alt+A roster**; (b) everything in the Clan panel; (c) everything in an own window | **(a).** The panel gives one-glance control where the wage already lives; the window has room for the troop table. UIExtenderEx stays optional: without it the window is still reachable via Alt+A. |
| D12 | Visual standard | (a) **native look: vanilla brushes, sprites and widget templates (Clan screen frames, sliders, toggles, troop portraits), no own textures**; (b) own art | **(a).** Looks like part of the game, survives theme-independent, no art assets to maintain. The existing roster prefab is plain widgets; restyling it is a follow-up, not in scope. |
| D13 | Muster presets across saves | (a) **text file in the Bannerlord `Configs` folder, engine-free format**; (b) MCM preset storage | **(a).** Saves are per campaign; presets must outlive them. Format is engine-free and unit-tested. |
| D14 | Refund on death | (a) **dropped as a setting** | With the ledger (D1) no allowance gold ever sits with the leader; vanilla already gives a dead leader's gold to the clan leader. |
| D15 | Languages | (a) **English with `{=id}` text keys; translations out of scope** | Keys make later translations possible without code changes. |
| D16 | SPEC.md locked decision "Troops: out of scope" | (a) **reopened for leaders of own parties only** (main-party troops stay out of scope) | This feature cannot exist otherwise; the maintainer decides at Gate 2. |
| D17 | Hand-over with SmithingSuite smelting | (a) **no shared interface; invariant: shopping never routes an item through the player's inventory** - bought items go from the town roster straight onto the leader, replaced items go straight back to the town, own-loot items come from the leader's party roster; (b) a reservation list the CompanionSuite publishes and SmithingSuite honours | **(a).** SmithingSuite smelts only from `PartyBase.MainParty.MobileParty.ItemRoster` (`BannerlordSmithingSuite/src/Integration/SmithingConnector.cs:89,112,202`), which the new feature never touches, so nothing it buys or plans to buy can be smelted. Item locks are no reservation (Auto-Equip skips locked items, `src/Integration/EquipApplier.cs:401-419`). The remaining overlap is pre-existing: the main-party Auto-Equip and smelting compete for the player's weapons; SmithingSuite's own protection rules (never player-forged, never quality "Fine" or better, optional value limit; built in session "SmithingSuite: Paket S-A") cover that. (b) couples two mods through load order and a shared contract for a conflict the invariant already removes; revisit only if Auto-Equip losses show up in play. |
| D18 | **OPEN - not covered by the Gate 2 approval, the maintainer decides later.** Companion hub: replace the five inquiry-popup screens (`src/UI/ClanPartiesScreen.cs`, `GovernorsScreen.cs`, `HeroScreen.cs`, `PartyRolesScreen.cs`, `RosterScreen.cs`) with one Gauntlet window | (a) own later slice after M2, same native look and UI principles as the Muster window; (b) not at all | Recommendation (a) as a separate follow-up spec, not part of slices A1-M2. Reason: the workspace UI standard is now "Workshop-level in-game UI"; the popups are the suite's weakest surface. Use the workspace UI principles (`Modding/docs/design/PRINZIPIEN.md`, in progress) and the rig screenshot proof once available. |

### Decisions after Gate 2 (decided by coordinator under the maintainer's standing approval, 2026-12-14)

Product direction from the maintainer: "say the loadout and the training direction once, the companion does the rest; no
single perk picking". Checked against slices A2-M2; gaps G1-G5 decided as follows (order: A2/A3/M1, then G1+G2+G5,
then M2, then G3, then G4):

| # | Decision |
|---|----------|
| G1 | Archetype and development automation level become selectors in the per-leader Muster window, so a leader is set up in one place. |
| G2 | Muster plan default = composition shares per troop class + culture; the planner picks the troop lines itself. Per-troop counts stay as "advanced". Built as its own slice on top of M1; `MusterPlanData` reserves the fields now (no later save migration). Design: section "G2 composition shares". |
| G3 | Later slice after M1: light loadout preferences per hero on top of the archetype (shield vs two-hander, polearm yes/no, armor light/medium/heavy). Ticket T-0598. Design: section "G3 loadout preferences". |
| G4 | Later slice: main-party companions also re-equip autonomously from a per-hero allowance, same mechanism as A2 (never through the player's inventory, D17); default off per hero. Ticket T-0599. **Superseded by D19** (default on, see "D19 main-party shopping"). |
| G5 | One-step opt-in: an "Autonomous" toggle per companion turns on allowance (sensible default amount), development Auto and self-shopping together; the global irreversible-automation switch still asks once via MCM. Built with G1. |
| D18 | Companion hub: adopted as recommended (a), a separate slice after M2 with its own spec. |
| A3 steering | AI behaviour score via `AiHourlyTickEvent` instead of the `DoNotMakeNewDecisions` lock (keeps flee/avoid, nothing locked is ever saved) - adopted per standing approval after the A3 review. |

Localisation (owner, adopted per standing approval; supersedes D15 for new UI): the workspace UI principles
(`Modding/docs/design/PRINZIPIEN.md` §7) require English and German in-game text. Source code and prefabs stay
English only: every visible string is a `TextObject` `{=CMS_<Area>_<Key>}English text`; German lives only in the
translation file `ModuleData/Languages/DE/CompanionSuite_strings_de.xml`; a unit test checks every `CMS_` key has a
German entry. Started with the Muster window (M1); older A1/A2 strings are converted in the G1 slice.

Implementation decision (owner, M1 #14): a lower-tier troop that can reach several planned troops is allocated
once (greedy: tier descending, then ordinal id, to the planned troop with the largest remaining deficit), not counted
for every branch; otherwise a 10 + 10 plan would stop recruiting after 10 shared recruits.

### Equipment autonomy queue (coordinator, adopted per standing approval, 2026-12-15)

Background: in the maintainer's first session every companion was at the default Off, so the inventory-open pass ran
134 times with 0 changes - working as designed, but the companions never acted on their own. Order after the joint
T-0637/T-0638 merge (Q4 moved ahead of Q3 because it is what the maintainer feels in play): Q4a (auto defaults for
never-touched companions) -> Q4b+ -> Q3 -> E-away -> T-0630 -> D19 -> rest. If T-0638 takes long, Q4a runs in
parallel in its own worktree based on main.

| # | Decision |
|---|----------|
| Q4b+ | In addition to Q4b: an automatic equip pass daily or on an inventory change (debounced), not only when the inventory screen opens; at most one summary chat line per day. |
| D19 | Companions in the main party shop for themselves on town entry: inventory first, then the market, from their own allowance; on by default for never-touched companions. Details: "D19 main-party shopping". |
| E-away (a) | Governors buy at the market of the town they govern, paid from their allowance. |
| E-away (b) | Companions who are members (not leaders) of another clan party equip from that party's roster. |
| E-away (c) | Party leaders also get a daily loot-only pass, not only on town entry. |
| E-away (d) | Check the no-downgrade rule on the leader path. |

Rules for every equip path: inventory first, buying only as the addition (D19); never take locked items or the items
the player is wearing; never downgrade.

### S1 session start (adopted per standing approval, 2026-12-16)

After a save is loaded the automation no longer waits for the next daily tick: at the first application tick with the
campaign on the map (character creation finished, `MapState` active; once per session, a plain non-serialized flag,
no save data) the suite runs the same round as the daily tick (catch-up defaults, suggestions, main-party and away
equip pass) through one shared method, recorded in the same daily summary so a day still gets one equip line. It also
writes one chat line when the clan has a managed companion ("auto-equip on for X of Y heroes, party roles on for Z,
Alt+A opens the companion window") and two proof lines (`session-start round`, `session-chat clan`). The application
tick was chosen over an hourly campaign tick because it also fires while the game is paused, as a save usually opens.
Governor market shopping is excluded at session start (the round passes `allowShopping = false`; loot and roster
equipping still run): the governor cadence (`AwayCadence.IsDue`) is stateless per day number, so a save plus reload on a
due day would otherwise let a governor spend the allowance twice. The daily tick keeps doing the shopping.
The chat line counts all managed heroes (companions plus manageable family), hence "heroes".
Q3 (done here): the roster dump and the player clan line moved from the session-launched event, where a new campaign
still has a placeholder hero and clan, to this map-ready point.

### M2 design (O3/O4 closed by decompiling 1.5.7 + NavalDLC; adopted per standing approval, 2026-12-21, ticket T-0691)

A party is *plan-managed* when its leader is an own-party leader of the player clan (not the player) with a non-empty
muster plan. Every hook passes through unchanged for the main party, `Hero.MainHero`, garrisons and parties without a plan.

- **Model chaining.** `CampaignGameStarter.AddModel<T>(MBGameModel<T>)` calls `Initialize(previous model)`, so a
  decorator subclasses the abstract model directly and delegates every member to `BaseModel`. NavalDLC registers its
  own `internal` `NavalDLCPartyTroopUpgradeModel` the same way; `SubModule.xml` gains an optional `NavalDLC` dependency so
  the suite loads after it and wraps it. The rig logs the wrapped type.
- **Upgrades (D7, `PlanAwareTroopUpgradeModel`).** Vanilla `PartyUpgraderCampaignBehavior.UpgradeReadyTroops` (daily and
  after battles, skips the main party) asks `IsTroopUpgradeable`, builds the candidates over `UpgradeTargets` (XP, wage
  limit and trade-gold filters; a candidate with chance 0 still stays in the list) and picks weighted by
  `GetUpgradeChanceForTroopUpgrade`; a single candidate always wins and all-zero weights pick the first. Hence:
  - `GetUpgradeChanceForTroopUpgrade` (AI-only caller): the planned branch (`MusterPlanner.ChooseUpgradeTarget`) keeps the
    base chance, every other branch gets 0.
  - `IsTroopUpgradeable` returns false for a plan-managed party when no branch leads to the plan, or when the planned
    branch would be dropped by the vanilla filters (then an unplanned sibling would win by default). The filter math is an
    engine-free function mirroring vanilla's four candidate filters (xp, wage limit, trade gold, bandit rules), unit-tested.
  - Main party: `IsTroopUpgradeable`/`CanPartyUpgradeTroopToTarget` are also used by the player's party screen, so they
    pass through for `PartyBase.MainParty`.
  - Known limits: vanilla moves all ready units of a troop into the chosen branch at once, so a deficit can be overshot
    (the extra units are still the planned branch). The proof log writes one redirect line per party+troop per day (they match real upgrades) and one blocked line per party+troop only when the blocking reason changes (the entry is forgotten once the troop is no longer blocked).
- **Recruit control (D8, `PlanAwareVolunteerModel`).** `MaximumIndexHeroCanRecruitFromHero` returns -1 when the buyer is
  the leader of a plan-managed party, so vanilla `RecruitVolunteersFromNotable` takes nobody; the player's recruitment
  screen (buyer `Hero.MainHero`) is unaffected. Tavern mercenaries are not gated by this model; steering them needs a
  Harmony patch, so they stay vanilla (documented limit; the optional release, D9, catches unwanted ones). The gate
  applies only while the buyer's party is in the notable's settlement, which tells it from garrison recruiting (buyer =
  garrison owner). Remaining theoretical case: a garrison owner who leads a plan-managed party in that same settlement
  is gated too (player-clan garrisons are owned by the player, so it does not occur).
- **Recruiter (`MusterRecruiter`).** On settlement entry of a plan-managed party and daily while it stays in a
  settlement (vanilla recruits hourly while inside; no buying while the party is starving, as in vanilla): per notable, the volunteers below the
  base model's index limit form the offer, `MusterPlanner.RecruitList` picks, and each pick replays vanilla's AI sequence:
  cost from `PartyWageModel.GetTroopRecruitmentCost`, the same pre-checks (trade gold, wage budget, size and wage limit,
  notable alive), `GiveGoldAction.ApplyBetweenCharacters(leader, null, cost)`, `VolunteerTypes[i] = null`,
  `AddElementToMemberRoster`, `CampaignEventDispatcher.OnTroopRecruited`. Paid from the party's gold (D6).
- **Recruitment trips.** The daily trip pass also starts a `TripPurpose.Recruitment` trip (MCM "recruitment trips", on)
  for a plan-managed party with an open deficit, no active trip and no recruit for N days (MCM, default 7; the clock
  starts at the first daily pass that sees the deficit); target via `TripPlanner.ChooseTown` with the plan culture. On
  arrival the recruiter runs and the trip ends. Preconditions (the "wanted" test, `TripPlanner.RecruitTripWanted`): open deficit, room
  (`NumberOfAllMembers < PartySizeLimit`), leader gold > 0 and the party not starving (as the recruiter). A deficit the party cannot act on
  counts like no deficit for the clock: it stays stopped (0) and starts at the first pass where a trip would be possible. Recruitment trips
  depend on the allowance master switch (off: no trips, clocks stopped). The clock is also stopped whenever the check is skipped for a leader
  with an account (no plan, not plan-managed, recruitment trips switched off, allowance off) and for an account hero who no longer leads a
  party (`TripService.ResetRecruitClocksOutside`), so switching things back on starts it fresh and
  cannot fire a trip at once. The clock restarts on a refused trip start as well, on purpose, so a refusal does not retry every day. A
  recruitment trip's start does not count as a purchase day for the 14-day automatic shopping trigger (`TripPlanner.ShoppingReferenceDay`);
  its cancel message says "recruitment trip" (`CMS_Trip_CancelledRecruit`).
- **Release (D9).** `MusterPlanner.ReleaseList` weekly, executed like vanilla desertion
  (`MemberRoster.AddToCounts(troop, -n, false, -wounded)` + `CampaignEventDispatcher.OnTroopsDeserted`); MCM off by default.
  Built as `MusterReleaser` (weekly tick of `AllowanceBehavior`; refreshes the MCM values first; skips a party in a battle, a siege or a besieging camp; forgets the counts of parties that no longer exist): healthy units go first (`MusterPlanner.WoundedPartOfRelease`),
  the per-party weekly count is kept in memory by campaign week and not saved (a reload inside the same week lets a party release up to the cap once more).
- **M2c persistence (built).** No save-definer change: `AllowanceData` (class id 2) gained `[SaveableField(11)] TripPurposeId` (0 = Shopping,
  so older saves read as shopping trips) and `[SaveableField(12)] RecruitClockDay` (0 = not running), the same entry that holds the trip state and
  `LastPurchaseDay`. A recruitment trip therefore needs an allowance entry for the leader but not its shopping switch. The clock starts at the first
  daily pass that sees a deficit, stops (0) while there is none, and restarts on every recruit and on every recruitment trip started (a shopping trip does not touch it). Arrival ends a recruitment
  trip Done without shopping; the visit then goes on as a normal town entry (shopping, recruiter).
- **Proof log.** One line per redirected upgrade, blocked upgrade (reason), recruit, skipped volunteer reason summary,
  trip start and release.
- **Build order.** M2a upgrades + AC9, M2b recruit control + recruiter + AC10, M2c trips + release + MCM + docs.

### G2 composition shares (design; adopted per standing approval, 2026-12-21, ticket T-0713)

Maintainer direction (G2): "say the loadout and the training direction once, the companion does the rest". A muster plan
gets a second form next to per-troop counts: **composition shares** = a culture plus one weight per troop class. The
planner turns them into an ordinary per-troop `MusterPlan` on demand, so M2 (upgrade decorator, recruit control,
recruiter, trips, release) runs on the result unchanged. Per-troop counts stay as the "advanced" mode. No save
migration: `MusterPlanData` fields 4 (`Mode`) and 5 (`Shares`) were reserved by M1 and are used as they are.

**Facts behind the design** (measured on 2026-12-21; XML facts are from the installed `SandBoxCore/spnpccharacters.xml`
with `NavalDLC/naval_characters.xml` merged, so they are "what the game ships", not what a modded tree may look like):

- [V-BIN] The classes the planner can tell apart are the four default `FormationClass` values Infantry, Ranged, Cavalry,
  HorseArcher. `TroopClassExtensions.IsRanged()`/`IsMounted()` fold the modded values (Skirmisher, HeavyInfantry,
  LightCavalry, HeavyCavalry, ...) into those four, and `CultureTroopTree.ClassOf` already uses exactly these two
  predicates, so the existing four-value `TroopClass` is complete by construction.
- Vanilla troop XML uses only those four `default_group` values (soldier counts 98 / 54 / 40 / 15). Javelin skirmishers
  (Battanian Wildling, ...) are Infantry, the Aserai Light Archer is Ranged; a skirmisher class would need equipment
  inspection and is not part of G2 (backlog).
- Fully trained troops ("leaves", no upgrade target) per culture and class, counting the NavalDLC marine branches
  (`*_marine_t5`, 5 of 6 cultures, as extra Infantry or Ranged leaves; not Khuzait):

  | Culture | Infantry | Ranged | Cavalry | HorseArcher |
  |---------|----------|--------|---------|-------------|
  | empire | 3 | 2 | 1 | 1 |
  | aserai | 2 | 2 | 1 | 1 |
  | battania | 4 | 1 | 2 | 0 |
  | khuzait | 1 | 1 | 1 | 2 |
  | sturgia | 4 | 1 | 2 | 0 |
  | vlandia | 3 | 2 | 2 | 0 |

  Leaf tiers are 5 or 6. Battania, Sturgia and Vlandia have no horse archer at all. Lines cross classes: the Vlandian
  Footman line ends in the Cavalry leaf Vanguard, the Empire Veteran Archer line ends in a Ranged leaf (Palatine Guard) or
  the HorseArcher leaf (Bucellarii), the Aserai Mamluke Regular (Cavalry) leads to the HorseArcher leaf Mameluke
  Cavalry. So a class is a property of the leaf, not of the line.
- [V-BIN] `CharacterObject.IsMariner` is `GetTraitLevel(NavalSoldier) != 0`, so a marine flag is available if wanted (D-G2-9).
- [V-BIN] Tier = clamp(ceil((Level - 5) / 5), 0, max tier) (`DefaultCharacterStatsModel.GetTier`), already how `TroopNode.Tier` is built.
- M2 contract (read from `MusterPlanner.cs` and the M2 section): every M2 consumer gets its plan through
  `MusterService.TryGetPlan(leader, out MusterPlan)` and then only calls `Deficits`, `ChooseUpgradeTarget`, `RecruitList`,
  `ReleaseList` on the per-troop `Targets`. That single funnel is where G2 plugs in. Callers: `PlanAwareTroopUpgradeModel`,
  `PlanAwareVolunteerModel.TryGetManaged` (also used by `MusterRecruiter`), `MusterReleaser`, `TripService` (recruit-trip
  "wanted" test).

**Design in one paragraph.** Stored form: `Mode` 1 + `Shares` (e.g. `Infantry=50;Ranged=30;Cavalry=20`) + culture. Live
form: `ShareResolver` (engine-free) maps (tree, culture, shares, plan size T) to a `MusterPlan`: classes the culture lacks
are dropped, T is split over the remaining classes by integer largest-remainder, each class total is split equally over the
class's fully trained leaves, intermediate troops need nothing (M2 already lets lower-tier troops on a path fill deficits).
T = party size limit minus the heroes in the party. The result depends only on (tree, culture, shares, T), never on the
current roster, so it is stable and cacheable; when the limit changes the next `TryGetPlan` returns new targets and M2
follows at its next hook.

#### Data model and codec

- **`Shares` string** (`MusterPlanData` field 5): `Class=weight` entries joined by `;`, in the fixed order Infantry,
  Ranged, Cavalry, HorseArcher, class names exactly as the `TroopClass` enum, weight an integer 1..100, zero weights omitted
  (same habit as `Targets`): `Infantry=50;Ranged=30;Cavalry=20`. Weights are relative, not percentages: they are normalised
  at resolve time, the UI shows the effective percentage next to them.
- **Decode** (new `ClassSharesCodec` in `src/Muster/`): unknown keys are ignored (forward compatible), an empty string is the
  empty value; a malformed entry (non-integer, negative or above 100, a duplicate key, a key without `=`) makes the whole
  string decode as empty, the same stance as `MusterPlanCodec.Decode` for broken targets (an empty result means "no plan",
  never a crash). Reserved but not shipped keys for later, which the current decoder simply ignores: `size=<percent of the limit>`
  and `maxtier=<n>`.
- **Value type**: new immutable `ClassShares` (weights per `TroopClass`, `IsEmpty`, `Weight(class)`), plus
  `ClassShares.FromTargets(tree, cultureId, targets)` for the advanced-to-shares conversion (class distribution of the
  per-troop counts, rounded to integers that sum to 100 by largest remainder; troop ids unknown to the tree ignored).
- **`Mode`**: 0 = per-troop (today), 1 = shares. Any other value reads as 0, so a future mode in a newer save degrades to
  the stored `Targets` instead of failing.
- **`Targets` in Mode 1 is a snapshot**: when the window's Done stores a shares plan, it also writes the targets that the
  plan resolved to at that moment into `Targets`. Nothing in Mode 1 ever reads them (live resolution wins); they exist so
  that (a) a build or a rollback without G2 still finds a working per-troop plan and (b) the advanced conversion has a
  starting point. Mode-0 plans are not touched at all: their `Targets` are exactly what M1 stored, `Shares` stays whatever
  it was (empty for every existing save).
- **Codec/behavior changes**: `MusterPlanCodec.WithPlan` (per-troop edit) now also sets `Mode` to 0 and still keeps `Shares`
  (so the last shares survive a detour into advanced); new `WithShares(existing, cultureId, sharesText, snapshot targets,
  version)` sets `Mode` 1. `AllowanceBehavior` gets `SetSharesPlan(hero, cultureId, shares, snapshot)` next to `SetPlan`;
  `PruneDeadMusterPlans` and the save definer are untouched. The M1 rig check `persist.mode-shares-survive` asserted that
  `SetPlan` keeps Mode 1; that was the M1 reservation and changes to "SetPlan sets Mode 0 and keeps the Shares text" (see rig).
- `MusterPlanData.CurrentVersion` stays 1: no field is added, nothing is renamed.

#### Planner: shares to per-troop targets (`ShareResolver`, `src/Muster/ShareResolver.cs`)

Inputs: `ITroopTree`, culture id, `ClassShares`, plan size T (integer, may be 0). Output: `ShareResolution` = the `MusterPlan`,
the effective percentage per class, class totals, lines per class (leaf id + target), dropped classes, an empty-reason and
the explanation lines for the proof log. Pure function, no clock, no randomness, no dictionary-order dependence.

1. **Plan size.** `T = max(0, PartySizeLimit - heroes in the party's member roster)`. Heroes (leader, companions, family) take
   party slots, the recruiter already compares `NumberOfAllMembers` with `PartySizeLimit`, so troops-only room is limit minus
   heroes. The plan is the full party: no fill-percentage control in G2 (D-G2-5). The hero count is
   `MemberRoster.TotalHeroes` [V-BIN, closed in G2b]; vanilla compares `NumberOfAllMembers` (heroes included) with the
   limit, the same arithmetic.
2. **Lines per class = all fully trained leaves.** Collect the culture's troops (`TroopLines.Collect`), keep those without an
   upgrade target ("leaves", any tier, so a modded t7 leaf or a one-troop culture also works), group by the leaf's own
   `TroopClass`. A class with no leaf in the culture is *unavailable*.
   Rejected alternatives: one "best" leaf per class (every other fully trained troop of that class would become "unwanted"
   in M2 and releasable, and the choice would be arbitrary), highest-tier leaves only (an Empire Ranged plan would shrink to
   one troop and surprise the player), per-class pins in the UI (advanced mode is the override).
3. **Effective weights.** Weights of unavailable classes are dropped (reported as dropped), the rest renormalised. If no
   weight remains (all zero, or only classes this culture lacks) or T = 0 the result is the empty plan with a reason; the
   leader is then unmanaged (vanilla behaviour) and the window says why. Stored shares are never rewritten because of a
   culture switch.
4. **Class totals.** Integer largest-remainder apportionment of T over the remaining weights (exact integer arithmetic,
   no floating point): floor of `T * w / W`, the leftover units go to the largest fractional remainders, ties broken by
   class order Infantry, Ranged, Cavalry, HorseArcher. Totals always sum to T.
5. **Leaf split.** A class total n over L leaves: every leaf gets n div L, the first n mod L leaves in the order "tier
   descending, then ordinal troop id" get one more. Leaves with 0 are simply absent from the plan (`MusterPlan` already drops
   them). The leaf targets sum to T.
6. **No floor.** There is no "at least 1 per leaf" rule: it would make the sum exceed T and the order rule above already is
   deterministic. Consequence: when a class total is smaller than its leaf count (e.g. 10 percent of 30 troops over 4
   infantry leaves) some leaves have no target; with the optional weekly release switched on, units of such a leaf are
   treated as unwanted by M2. The resolver logs it (D-G2-4).
7. **Intermediate troops, tier choice, mixed rosters.** Not part of the resolver, M2 handles them:
   lower-tier troops on a path to a planned leaf fill that leaf's deficit (greedy order from `MusterPlanner.Allocate`: fewest
   reachable planned troops first, so a cross-class troop such as the Footman fills the leaf that only it can reach before
   the one other lines can also reach). Troops on no path to a target are "unwanted": never fill, never upgraded, only
   removed by the optional weekly release (MCM, off by default). Units of a planned leaf above its target are surplus, not
   unwanted. The plan therefore pulls the party towards fully trained troops of the wanted classes; the "training direction"
   is the class mix, the depth is "to the end of the line". A tier cap ("train up to tier N") is not in G2; the reserved
   `maxtier=` key keeps it migration free.
8. **Worked examples.** Empire, T = 60, weights Infantry 50 / Ranged 30 / Cavalry 20: class totals 30 / 18 / 12; Infantry has
   3 leaves (10 each), Ranged 2 leaves (9 each), Cavalry 1 leaf (12); sum 60. Battania, T = 50, weights Infantry 40 and
   HorseArcher 60: HorseArcher is dropped (Battania has none), Infantry gets all 50 over 4 leaves (13, 13, 12, 12 in the
   order of rule 5); the window shows "Horse archers: none in this culture" and Infantry at 100 percent.

**Hooks and caching.** `MusterService.TryGetPlan(hero, out plan)` reads the stored fields; Mode 0 follows today's code path
byte for byte; Mode 1 asks a new engine-free `ShareResolutionCache` (`src/Muster/ShareResolutionCache.cs`) for the resolution
of (culture, shares text, T, tree instance) and returns its plan; the cache holds the last resolution per leader, so the
hot calls (per roster element and per volunteer) cost a key comparison and return the same immutable `MusterPlan`
instance. T is read from the leader's party on every call (limit and hero count, both engine properties; O-G2-1 closed
[V-BIN]: `PartyBase.PartySizeLimit` is cached by the engine, so no own cache of T). A leader without
a party gets `false`, like a leader without a plan. A resolution that is empty (see rule 3) is returned as an empty plan, like an M1 plan
whose troops are all unknown; every M2 consumer already treats an empty plan as unmanaged (`TryGetManaged` checks non-empty).
M2 files that change: none. The existing `PlanAwareTroopUpgradeModel.LogBlocked` change stamp
(`MusterPlanCodec.EncodeTargets(plan)`) now also changes when T changes, which re-logs a blocked reason once; that is the
intended, correct behaviour. `TryGetStoredPlan` keeps meaning "the stored per-troop targets" (the window uses it for the
advanced side); a new `TryGetStoredShares` returns mode, culture and shares for the window.

#### Presets (M1 presets file)

The presets file line grammar is `name|cultureId|troopId=count;...` and its parser rejects every line without exactly 3
fields; `MusterPresetFile.Upsert/Delete` find a preset line by parsing it alone and keep every other line byte for byte.

- **Line for a shares preset:** `name|cultureId||shares:Infantry=50;Ranged=30` (4 fields, the third - per-troop - field empty,
  the fourth starts with `shares:`). A per-troop preset stays a 3-field line exactly as today, so every existing file stays
  valid and is written back unchanged. The header comment line stays `# CompanionSuite muster presets v1` (it is a comment;
  a header bump would change the serialised output of every per-troop-only file for no reader benefit).
- **Old builds:** a build without G2 rejects the 4-field line as malformed (counted, not mis-parsed) and keeps it when it
  rewrites other presets, because its `SameName` does not recognise the line as a preset. A downgrade therefore loses nothing.
- **Parse/serialize:** `MusterPresetFormat.ParseLine` accepts 3 fields, or 4 fields whose fourth starts with `shares:` and
  whose third is empty; any other combination, an undecodable shares part or an empty shares value is rejected as a whole.
  `MusterPreset` gets an optional `Shares` (`ClassShares`, null for a per-troop preset) next to `Plan` (culture id and, for
  per-troop presets, targets), so code that only reads `preset.Plan.CultureId` keeps working. `MusterPresetFile.SameName`
  needs no logic change because it already goes through `MusterPresetFormat.Parse`, but its tests must cover 4-field lines.
- **A shares preset is size independent:** it carries weights, not troop counts, so it fits any leader with any party limit.
  Loading applies the preset's own mode (a shares preset switches the window to Shares, a per-troop preset to Advanced; no
  silent conversion) and its culture, with M1's refusal when the preset's culture is unavailable.
- `CanSavePreset` is true when the active mode's plan is non-empty (Shares mode: at least one non-zero weight). The preset
  selector shows the kind in its label text, e.g. `Name (shares)` / `Name (per troop)`, from the keys below (one text binding,
  no new widget in the right column).

#### UI (`src/UI/Gauntlet/MusterVM*.cs`, `GUI/Prefabs/CompanionSuiteMuster.xml`)

Vanilla brushes and sprites only, no new game-menu entry, nothing opens by itself. The popup keeps its fixed 1604x1000
size (centred, so the 5120x1440 case stays the existing one) and all new widgets live inside the 1124 px left column.

- **Mode switch** (`MusterModeSwitch`): two toggle buttons "Shares" / "Per troop" at the right end of `MusterCultureRow`, same
  brush and selected-state behaviour as the existing `MusterAutonomousToggle`; hint texts say what each mode is. A new plan
  (no stored plan) opens in Shares; a stored plan opens in its stored mode (all existing plans: Per troop).
- **Shares panel** (`MusterSharesPanel`, visible in Shares mode, same slot as `TroopScroll`, which is hidden then): a header
  line, four fixed-height share rows (60 px, like a troop row) and a note row (fixed 56 px), about 340 px in total, less
  than the slot the troop table has even with every optional row shown. One row per class (`MusterShareRowVM`): class name
  (reuses `CMS_Muster_ClassInfantry/Ranged/Cavalry/ClassHorseArcher`), the same -10 / - / value / + / +10 stepper as a troop
  row (value 0..100 = weight), the effective percentage (exact, sums to 100), the in-party count of that class (from
  `GetPartyCounts` and the tree), and the resolved troop names ("Legionary, Elite Menavliaton, Imperial Marine", cut at
  3 names with "+N more", the full list in a vanilla `HintViewModel`) so the player sees what the companion will aim for.
  A class the culture lacks shows "none in this culture" instead of a percentage.
- **Note row**: "Plan size 78 = party limit 88 minus 10 heroes." and, when it applies, the dropped-class and nothing-to-plan
  messages; the existing summary row below shows the resolved total and number of lines.
- **Composition bars** (right column) stay as they are: target = the resolved targets' class distribution (in Shares mode
  this equals the effective percentages), current = the party; presets selector and Save button unchanged.
- **Advanced** (Per troop) = today's table, unchanged. Both modes share the culture row and the `Cancel`/`Done` semantics
  (Done without any edit equals Cancel). An edit is a changed weight or count, a loaded preset or, in Shares mode with
  non-empty weights, another culture than at opening. Switching mode alone is not an edit (adopted per standing approval):
  opening a per-troop plan, clicking Shares (weights merely derived) and pressing Done leaves the stored plan unchanged,
  and the same holds for the opposite direction. Browsing cultures per troop is not an edit.
- **Switching modes converts the plan on screen, without a dialog:**
  - Shares to Per troop: the working per-troop counts become the resolved targets of the current weights (when the weights
    are non-empty), so "start from what the shares would do, then tweak".
  - Per troop to Shares: the working weights become the class distribution of the working per-troop counts (when those are
    non-empty); per-troop detail is lost on purpose, the switch hint says so.
  - A copy is only overwritten when the other copy changed since the last time the two were in sync (a conversion makes
    them in sync); switching there and back without an edit therefore changes nothing and cannot drift by rounding.
    The weights also overwrite the per-troop counts when the shown culture differs from the one of the last conversion,
    unless the counts are newer than the weights. Browsing cultures and coming back changes nothing. A loaded preset is
    the newer side.
  - After an edit, what Done stores follows the active mode: Per troop -> `SetPlan` (Mode 0, `Shares` kept); Shares -> `SetSharesPlan`
    (Mode 1, weights, snapshot). Empty weights -> `RemovePlan` like an empty M1 plan.
- A culture switch in Shares mode only re-resolves the preview (weights are culture independent); Advanced keeps M1's
  behaviour of one working copy across cultures.
- **New strings** (`{=CMS_Muster_<Key>}English`, each with a German entry in
  `ModuleData/Languages/DE/CompanionSuite_strings_de.xml`; the existing unit test over CMS_ keys covers both):
  `ModeShares` "Shares", `ModeAdvanced` "Per troop", `ModeSharesHint`, `ModeAdvancedHint`, `SwitchToAdvancedHint`,
  `SwitchToSharesHint`, `SharesHeader`, `ShareNone` "none in this culture", `ShareLines` "Trains: {LINES}", `ShareMore`
  "+{COUNT} more", `SharesNote` "Plan size {SIZE} = party limit {LIMIT} minus {HEROES} heroes.", `SharesNoteDropped`,
  `SharesNoteEmpty`, `SummaryShares`, `PresetTagShares` "shares", `PresetTagTroops` "per troop".
- **Layout proof.** `PrefabCoverStretchTests` lints the prefab file already, so the new block follows its rules (no
  `CoverChildren` widget holding a stretching child on the same axis); fixed widths for the share row cells as in
  `TroopRow`; the longest German strings are checked by the DE pass below.

#### Proof log

All through `SuiteLog.Decision` like the M2 lines; resolution lines are written when the cache key changes (first use after a
load, shares/culture edit, limit or hero-count change), never per call:

- `muster shares resolved: <leader> culture=<id> shares=<text> size=<T> (limit <L> - heroes <H>) reason=<first|shares|culture|size|tree> classes=<Infantry:30,Ranged:18,...> targets=<troopId=n;...>`
- `muster shares: dropped <Class> weight <w>: culture <id> has no <Class> troop`
- `muster shares: <Class> total <n> is below its <k> lines, no target for <troopIds>`
- `muster shares: nothing to plan for <leader> (<all weights 0 | no usable class | plan size 0>), party stays vanilla`
- Window: the existing "player edit in muster window" line gains `mode=shares|troops` (and the weights); new lines for a mode
  switch (`copied N troops` / `derived shares <text>`) and for preset save/load with `kind=shares|troops`.
- M2's redirect, blocked, recruit, trip and release lines stay as they are and now describe the resolved targets.

#### Tests

Unit (`tests/CompanionSuite.Tests`, engine-free; new files under `src/Muster/` are picked up by the existing
`src\Muster\*.cs` link, so the test csproj needs no change):

- `ClassSharesCodecTests`: round trip, fixed class order, zero weights omitted, unknown keys ignored, malformed (negative,
  above 100, duplicate, no `=`, non-integer) gives empty, empty string, case-sensitive class names, `FromTargets` (sums to
  100, ignores unknown ids, empty targets give empty shares, rounding by largest remainder).
- `ShareResolverTests` (uses `MusterTestTree` with new fixtures: multi-leaf lines, a line that ends in a leaf of another
  class, a culture without HorseArcher, a one-leaf culture, a root that is itself a leaf, a marine-like extra leaf): sum
  of targets equals T for a grid of T and weights; the worked examples of this section; largest-remainder tie order; leaf
  order "tier desc, id"; dropped class renormalised; all-dropped, all-zero and T = 0 give an empty plan with the right
  reason; class total below the leaf count leaves leaves without target and says so; result independent of input order and
  repeatable; per-troop cap `MusterPlan.MaxTarget`; plan-size helper (negative becomes 0).
- `ShareResolutionCacheTests`: same key returns the same instance, a change of T, shares text, culture or tree instance
  recomputes, two leaders do not share entries.
- `MusterPlanCodecTests` additions: `WithPlan` sets Mode 0 and keeps `Shares`; `WithShares` sets Mode 1 with snapshot; an
  unknown Mode value reads as per-troop; existing tests unchanged and green (Mode-0 plans untouched).
- `MusterPresetFormatTests`/`MusterPresetFileTests`/new `MusterPresetTests`: 3-field lines serialise byte for byte as before;
  shares line round trip; malformed 4-field lines (third field not empty, fourth without `shares:`, undecodable or empty
  shares) rejected and counted; `Upsert` replacing a per-troop line by a shares line of the same name and back; `Delete` of
  a shares line; unknown and malformed lines preserved.
- Automatic: `PrefabCoverStretchTests` (new prefab block), the CMS_ key / German entry test, the `NoKeyWithoutUnderscoreForm` rule.

Rig (probe build, CS suite scenarios; no battle scenario):

- `companion.muster-window` (`MusterWindowScenario.cs`) gets a Shares block after the M1 checks, check ids `shares.*`:
  `shares.default-mode` (a leader without a plan opens in Shares: panel visible, `TroopScroll` hidden, four rows),
  `shares.rows-from-tree` (the class rows show the leaves the live tree has; a `tree.leaves` log line per main culture next to
  the existing `tree.main-cultures` log), `shares.resolve` (set weights through the row stepper commands; the VM's resolved
  targets sum to `PartySizeLimit - heroes` of the live party and equal what `ShareResolver` gives on the live tree),
  `shares.persist` (Done: `TryGetPlanData` shows Mode 1, the Shares text and a snapshot equal to the resolved targets;
  `service.TryGetPlan` returns the plan the resolver gives for the live T), `shares.mode-switch` (to Per troop copies the
  resolved counts, back to Shares changes nothing without an edit, an edited count re-derives the weights), `shares.culture-browse` and
  `shares.switch-done` / `shares.switch-done-shares` (browsing cultures in Shares keeps the per-troop counts; switching mode
  and Done without an edit leaves the stored plan unchanged),
  `shares.missing-class` (a culture without horse archers: effective share 0, note visible, other classes renormalised),
  `shares.preset` (save a shares preset, the file line has the `shares:` field, load it into a fresh window; a per-troop preset
  still loads as before), `shares.limit-change` (change the leader's party size limit by adding a hero or another lever the rig
  already has, and check `TryGetPlan` returns new targets without opening the window). The M1 check
  `persist.mode-shares-survive` is rewritten to the new `SetPlan` meaning.
- Geometry: `GeometryElements` gains `mode-switch` (`MusterModeSwitch`) and `shares-panel` (`MusterSharesPanel`); a
  `CheckShareRowGeometry` next to `CheckRowGeometry` checks, at the worst case (weight 100, three-digit party count, longest
  resolved-lines text), that class name, stepper labels, percentage, count and lines text stay inside their row and do not
  overlap, and that every row lies inside the panel. The `all-rows-shown` pass runs with the panel visible too (the existing
  Cover/Stretch lint stays the unit test above; the geometry checks are the layout proof at run time).
- German: one extra geometry pass of the muster window in German without a screenshot, reusing the language switch of
  `DetailDeScenario` (D-G2-11); the muster window has no German pass today.
- `companion.muster-upgrade` and `companion.muster-recruit` each get one phase with a Mode-1 plan set through
  `SetSharesPlan`: the party is plan-managed, the upgrade/recruit goes to a leaf of a wanted class and never to an unwanted
  one, using the same assertion helpers as the Mode-0 phases (this proves "M2 unchanged on resolved targets"). No new
  scenario file.
- **Screenshot budget.** Counting the `ctx.Screenshot` call sites under `tests/InGame` gives about 20 shots for the CS suite,
  at the cap of 20 (the exact figure is the rig's own report; the implementer counts it before the first run). G2 adds none:
  the existing `muster-window` shot moves from the opening state to the moment after the weights are set, so that the one
  shot shows the new default (Shares panel with resolved lines). The Per troop table is unchanged M1 code that was shot
  already and stays covered by widget and geometry checks.

#### Risks and open points

1. **Resolver cost and limit changes (O-G2-1, closed).** `TryGetPlan` is hot. The cache makes resolution a key comparison,
   and `PartyBase.PartySizeLimit` is engine-cached [V-BIN], so the per-call read needs no own cache or hourly refresh.
2. **Marines.** Fully trained NavalDLC marines are ordinary Infantry/Ranged leaves and receive their equal share (a third to
   a half of a class in five cultures). They are regular troops on land; if the player dislikes it, D-G2-9 is a
   resolver-only change.
3. **Drift of the existing roster.** A new leader's starting party or troops of other cultures/classes are "unwanted" in M2
   and occupy slots; with the release off (default) a full party of unwanted troops cannot recruit. Same as M2 per-troop,
   but more visible with a full-party plan. The window's summary may say "N troops outside the plan" (cheap, optional).
4. **Wage and upgrade cost.** A plan of fully trained troops costs more wages than a mixed-tier party; the existing wage
   budget gates in `RecruitBuyList` and the vanilla upgrade filters (`UpgradeFeasibility`) still apply. O-G2-2 closed
   [V-BIN]: the AI upgrade path checks upgrade item requirements (horses) only for bandit troops, so a cavalry share of
   regular troops is not stalled by them.
5. **Zero-target leaves** (rule 6) with the release switched on. Documented, logged, off by default.
6. **Modded trees.** Mods that add leaves change the targets silently; the log line and the resolved-lines text show it.
7. **Two stored representations.** Mode 1 stores shares and a snapshot; only `MusterService.TryGetPlan` may interpret them.
   Reviewers check that no other code reads `Targets` of a stored plan to act on it (today only the window and tests do).
8. **UI size.** `MusterVM.cs` is already 1237 lines; the shares state goes into a new `MusterSharesVM` (working weights,
   resolution preview, rows, note) plus `MusterShareRowVM`, and `MusterVM` only owns the mode and Done/Cancel.

#### Reversibility and blast radius

- Save data: no new field, no definer change; Mode-1 saves still contain a valid per-troop snapshot, so removing the G2
  code (or running an older build) leaves a working per-troop plan; removing the whole mod removes all muster data as
  before. A normal reversible slice, not an escalation item.
- Behaviour: one funnel (`MusterService.TryGetPlan`) decides; Mode 0 plans execute exactly as in M2. A resolver bug is
  contained to leaders whose stored Mode is 1.
- Files: the presets file gains one optional 4-field line type that old builds ignore and preserve.
- Known limit of a downgrade: an older build editing a Mode-1 save writes the per-troop targets but keeps Mode=1, so the G2
  build ignores that edit and uses the shares.
- Known limit of a downgrade: an older build saving a preset under the name of a shares preset appends a second line with
  that name (it does not recognise the shares line); Delete in the G2 build removes both.
- UI: confined to the muster window prefab and VMs.

#### Decision points (all adopted as recommended per standing approval)

| # | Question | Options | Recommendation |
|---|----------|---------|----------------|
| D-G2-1 | Class set | four default classes Infantry/Ranged/Cavalry/HorseArcher; or add Skirmisher / heavy and light variants | four classes (recommended): the planner and `FormationClass` cannot tell more apart without equipment inspection; a skirmisher class stays in the backlog |
| D-G2-2 | Default mode for a new plan | Shares; Per troop | Shares (recommended); existing plans keep Per troop |
| D-G2-3 | Troop lines per class | all fully trained leaves, equal split; one best leaf; highest-tier leaves only; per-class pins | all leaves, equal split (recommended); advanced mode is the override, pins deferred |
| D-G2-4 | Rounding at small totals | exact sum T, no floor; at least 1 per leaf (sum may exceed T) | exact sum, no floor (recommended); zero-target leaves are logged |
| D-G2-5 | Plan size | full limit minus heroes; adjustable fill percentage; absolute number | full limit minus heroes (recommended); the reserved `size=` key allows a later control without migration |
| D-G2-6 | Weight input | independent weights 0..100 with the effective percentage shown; percentages forced to 100 with auto-rebalancing | independent weights (recommended): no hidden rebalancing, stable under per-class edits |
| D-G2-7 | Class the culture lacks | drop and renormalise with a visible note; block the stepper; substitute another class | drop and renormalise (recommended); stored weights untouched |
| D-G2-8 | `Targets` while Mode 1 | write a resolved snapshot on Done; leave untouched | snapshot (recommended): rollback safety and conversion start point; never read in Mode 1 |
| D-G2-9 | NavalDLC marines | ordinary leaves; exclude `IsMariner` leaves while the class has another leaf (needs a `TroopNode.IsMariner` flag set in `CultureTroopTree`) | ordinary leaves (recommended, simplest, vanilla-like); the exclusion is a resolver-only follow-up if wanted |
| D-G2-10 | Presets | shares presets as a 4th-field line, loading applies the preset's own mode; convert on load; per-troop presets only | 4th-field line, own mode (recommended) |
| D-G2-11 | German geometry check of the muster window | one DE pass without screenshot; none | one DE pass (recommended): the new texts are long in German and the window has no DE check today |
| D-G2-12 | Foreign-culture and wrong-class troops already in the party | leave to M2 semantics (unwanted unless on a path); class-aware counting (an M2 change) | M2 semantics (recommended), M2 stays unchanged |
| D-G2-13 | Initial weights of a new plan | all zero; start from the party's current class mix | all zero (recommended): nothing is managed before the player says so; Done without an edit stores nothing |
| D-G2-14 | Screenshot | move the existing `muster-window` shot; add a shot | move it (recommended): the CS suite is at the cap |

#### Acceptance (G2)

- [x] G2-AC1 Unit tests of this section green; Mode-0 plans, presets files and M1/M2 tests unchanged and green.
- [x] G2-AC2 `companion.muster-window` `shares.*` and geometry checks green (EN and DE pass), `companion.muster-upgrade` and
  `companion.muster-recruit` Mode-1 phases green, proof-log lines present.
- [ ] G2-AC3 A Mode-1 plan keeps working after a reload and after a party-limit change (targets follow T). Limit change
  proven in the rig (`shares.limit-change`); a save and reload has not been run.
- [ ] G2-AC4 Maintainer sign-off on the Shares panel look at 5120x1440 (visual, in play). Open.

#### Build order and files

- **G2a engine-free** (no game change): `src/Muster/ClassShares.cs`, `ClassSharesCodec.cs`, `ShareResolver.cs`,
  `ShareResolution.cs`, `ShareResolutionCache.cs`; edits to `MusterPlanCodec.cs`, `MusterPreset.cs`, `MusterPresetFormat.cs`;
  tests as listed. Verify: unit suite green.
- **G2b integration**: `src/Integration/MusterService.cs` (hook, `TryGetStoredShares`, preset kind), `AllowanceBehavior.cs`
  (`SetSharesPlan`, `SetPlan` sets Mode 0), `MusterPresetStore.cs` where it builds presets from plans; proof-log lines; rig
  phases in `MusterUpgradeScenario.cs`, `MusterRecruitScenario.cs` and the persistence part of `MusterWindowScenario.cs`.
  Verify: rig run.
- **G2c UI**: `src/UI/Gauntlet/MusterSharesVM.cs`, `MusterShareRowVM.cs`, `MusterVM.cs`,
  `GUI/Prefabs/CompanionSuiteMuster.xml`, `ModuleData/Languages/DE/CompanionSuite_strings_de.xml`, the `shares.*`, geometry
  and DE checks in `MusterWindowScenario.cs`. Verify: unit suite (lint + keys), rig run, then the maintainer's visual check
  (G2-AC4).

### G3 loadout preferences (design; adopted per standing approval, 2026-12-22, ticket T-0598)

The player states once per hero what the combat role does not say. Three independent axes, each defaulting to **Auto**:

| Axis | Values |
|---|---|
| Melee style | Auto, One-handed + shield, Two-handed |
| Polearm | Auto, Yes, No |
| Armor | Auto, Light, Medium, Heavy |

All-Auto is exactly today's behaviour: same picks, same purchases, no extra log lines. Preferences never change the role,
mount, harness, ranged weapon, ammunition or training. The player hero and AI lords are not affected.

#### Facts
- [V-BIN] `ItemObject.CalculateEffectiveness` computes armor effectiveness from the four armor values only, not weight.
- [V-BIN] `ItemObject.Weight` exists. `ArmorComponent.MaterialType` is None/Cloth/Leather/Chainmail/Plate.
- Material is a poor weight proxy (SandBoxCore/NavalDLC XML), so the armor axis uses item weight.
- [A] A modifier does not change the item weight. [A] An older build ignores unknown saveable fields.

#### Model (engine-free, `src/Core/LoadoutPreference.cs`)
Immutable `LoadoutPreference(MeleeStyle, PolearmPreference, ArmorWeight)` with `Default`, plus the rules below. `ItemView`
gets an optional `float Weight` (default 0), filled by `ItemViewMapper`.

Armor weight bands (item weight, upper bounds inclusive):

| Slot | Light | Medium | Heavy |
|---|---|---|---|
| Body | <= 8 | <= 18 | above |
| Head | <= 1.5 | <= 3 | above |
| Leg | <= 1 | <= 2 | above |
| Gloves | <= 0.7 | <= 1.4 | above |
| Cape | <= 2 | <= 5 | above |

`ArmorDistance(pref, item)` is the number of bands between the item and the wanted band (0 to 2); 0 for Auto, mount and
harness.

#### Rules
**Armor.** Pick by (distance ascending, then the existing `ItemRanking`). If nothing in the wanted band is usable, the
nearest band wins, so a preference never leaves a slot empty. A closer band replaces a worn piece even with lower
effectiveness. A farther band never replaces a worn piece.

**Weapons.** A want applies only if it can be met from the usable candidates (worn pieces included); otherwise that axis
behaves as Auto for this pass.

| Want | Applies when | Effect on the kit |
|---|---|---|
| One-handed + shield | a usable one-hander exists | No two-handers. Primary and sidearm prefer one-handed. A shield is taken if there is one. |
| Two-handed | a usable two-hander exists | No shield. Primary and sidearm prefer two-handed. An extra backup weapon prefers one-handed. |
| Polearm Yes | a usable polearm exists | The kit holds at least one polearm. |
| Polearm No | a usable non-polearm melee weapon exists | No polearm (Cavalry then leads with a one-hander). |

**Slot conflicts (4 slots).** To add a wanted polearm to a full kit, remove the first of: second thrown stack, extra melee
weapon, shield that was not explicitly asked for. Never remove the ranged weapon, its ammunition, the first thrown stack,
the primary melee weapon, or the pieces of an explicit melee style. If nothing is removable, the polearm is dropped and
logged. For Cavalry the lance stays primary under "Two-handed" and "One-handed + shield" unless polearm is No.

**Equip path (`EquipApplier`).** After slot assignment, a worn weapon that violates an applied want and is not in the kit
goes back to the source roster. This runs only if the kit really contains the wanted thing, and stays inventory-neutral.

**Market path (`ShoppingPlanner`).**
- Armor, slot filled: an offer qualifies if its distance is smaller than the worn one (no improvement margin), or equal and
  it passes `BeatsWorn`. A larger distance never qualifies.
- Armor, empty slot: any affordable offer qualifies, and the selector takes the closest band.
- `SameRank` also compares the weight band.
- Weapons: count the unmet applied wants for the worn set and for the target set. Fewer: accept without the margin. More:
  reject. Equal: today's rule.
- A weapon violating an applied want is offered only to a hero wearing no melee weapon. A want that the affordable offers
  and worn pieces cannot meet is not applied: that axis behaves as Auto, as on the equip path (AC5). Once it becomes
  affordable, meeting it needs no margin, and afterwards the violating weapon is blocked, so nothing is bought back.
- Replaced pieces are sold and credited as today, forged pieces are kept (T-0687). A preference change can therefore sell
  worn gear at the next town, with one exception:
- **No automatic swap sells a piece worth more than its replacement** (T-0598, `ReplacedGearRule.KeepsForValue`),
  whatever triggered it (preference, pure effectiveness upgrade, armor, weapons, banner, horse, harness). Measure: the
  item value including the modifier (`EquipmentElement.ItemValue`), the same for both and independent of any town;
  compared with its successor (`ReplacedGearRule.SuccessorValues`): one new piece replaces exactly one old piece. Per
  kind (one-handed, two-handed and polearm are one kind, so are bow, crossbow and thrown, and arrows and bolts; shield,
  banner and each armor slot stand alone) the pieces taken off and those acquired are sorted by value and paired in
  order; old pieces left over (the dearest) have successor value 0 and are kept (e.g. a shield dropped for a
  two-hander, or the dearer of two one-handers replaced by one). The equip pass judges this once, over everything it took off and newly put on. The piece
  goes to the player's inventory (never a lord party's roster, which vanilla sells), no gold is credited to hero or
  pool share, the planner counts no resale for it (so it makes neither a purchase nor a weapon want affordable), the
  fault recovery does not sell it either, and one proof line "kept valuable item ..." is written. No new save data.

**Locks** win over preferences: a locked inventory item is never taken, a locked worn item keeps its slot even if it
violates a want. In the market path a locked worn weapon still blocks all weapon purchases and a locked armor piece blocks
its category.

**Role and mount.** Preferences persist across role changes and are re-evaluated against the current role. The role-mount
move (T-0705) is unchanged.

**Timing.** Changing a preference moves no item. It acts at the next pass (Equip now, daily pass, inventory open, town
visit). It does not switch automation on and does not count as "touched" for the auto defaults. All paths use the hero's
stored preference.

#### UI (hero detail, view C, `HeroDetailVM` and `CompanionSuiteRoster.xml`)
One row of three cycle buttons directly under the equipment buttons, in the 405 px column (about 129 x 44, 4 px gaps,
vanilla `ButtonBrush2`), two text lines each (axis, value), `IsSelected` when not Auto, each with a tooltip (what it does,
applies at the next equip or town visit, may sell the replaced piece but never one worth more than its replacement). A click cycles the values in table order. Hidden for
the player and while Develop is armed. No new window or menu entry; the window stays 1200x860 without new stretch or Cover
sprites. Strings `CMS_Loadout_*`, English plus German.

#### Persistence
`CompanionProfile.Loadout` is stored in three new fields on `CompanionProfileData`: `SaveableField(10) MeleeStyle`,
`(11) Polearm`, `(12) ArmorWeight` (int, 0 = Auto). Unknown values read as Auto. No new saveable type, `SyncData` key or
migration; `CurrentVersion` stays 1. `Rehydrate` and `FromDomain` must carry the value, or a later `SetProfile` erases it.

#### Proof log
On click: `loadout <hero>: <axis> old -> new`. Per pass, only for a non-default preference: `loadout <hero>: melee=...,
polearm=..., armor=...`, plus one deduplicated reason line per unmet or dropped want (no usable two-hander; no light body
armor, using medium; polearm dropped: no free slot; shield locked). `equip` and `shopping` change lines name the preference
when it decided the pick; each unequipped violating item gets its own `equip` line.

#### Decisions (all adopted per standing approval)
| # | Question | Options | Adopted |
|---|---|---|---|
| D-G3-1 | How preferences act | score multiplier; hard filter; match first then effectiveness with fallback; infer from worn gear | match first, then effectiveness, with fallback (a multiplier guarantees nothing, a filter can disarm) |
| D-G3-2 | Armor weight criterion | weight; material; tier | weight with fixed per-slot bands |
| D-G3-3 | No-downgrade versus preference | keep strict; preference gain overrides | gain overrides, in one direction only, so it cannot oscillate |
| D-G3-4 | "Light" may take a much weaker piece | obey; effectiveness floor | obey |
| D-G3-5 | Unobtainable want | leave slot empty; fall back | fall back |
| D-G3-6 | Where to set it | hero detail; muster window too | hero detail only |
| D-G3-7 | Player hero | include; exclude | exclude |
| D-G3-8 | Storage | three int fields; packed int; string key | three fields |

#### Tests (xUnit)
Default preference gives identical results (existing tests unchanged); every band boundary; closer band beats higher
effectiveness, nearest-band fallback, skill gate; each want for all seven roles with fallbacks, eviction order, never more
than 4, ranged weapon and ammunition never evicted; planner switch without margin, never farther, no second purchase when
replanned with the result worn, unaffordable match, violating offer not bought, locks; unequip rule; persistence round-trip,
old and unknown values read Auto, preference survives an unrelated profile write; key and prefab tests cover the strings.

#### Rig checks
Set the three axes by clicking in view C (labels, stored values); Equip now with a prepared inventory (worn slots, shield
back in the inventory, item counts conserved); town visit for a main-party companion and a leader (purchase follows the
preference, second visit buys nothing); save and reload if the harness can; screenshot EN and DE (row inside the window, no
clipped text, column bottom inside the 860 px window with the shopping row visible).

#### Acceptance (G3)
- [x] G3-AC1 All-Auto yields the same picks and purchases as before; old saves load as all-Auto.
- [x] G3-AC2 "Two-handed" with a usable two-hander: it is worn and no unlocked shield. "One-handed + shield": no unlocked
  two-hander.
- [x] G3-AC3 Polearm Yes gives a polearm when one is usable and a slot can be freed; No removes unlocked polearms when
  another melee weapon exists.
- [x] G3-AC4 The armor preference selects the closest available band and never moves away from it.
- [x] G3-AC5 No preference leaves a slot empty that Auto would fill, or disarms a hero.
- [x] G3-AC6 Auto-equip and all shopping paths honour it; repeated passes change nothing.
- [x] G3-AC7 Locks, role mount, ranged weapon and ammunition behave as before.
- [ ] G3-AC8 Settable in view C, persisted, EN and DE, fits at 5120x1440.
- [x] G3-AC9 Every change and every unmet want has a proof log line.

#### Build slices
- **G3a logic:** `src/Core/LoadoutPreference.cs`, `CompanionProfile.cs`, `src/Persistence/CompanionProfileData.cs`,
  `src/Equip/ItemView.cs`, `ArmorSelector.cs`, `WeaponSelector.cs` and their interfaces, `src/Shopping/ShoppingRequest.cs`,
  `ShoppingPlanner.cs`; tests.
- **G3b integration:** `ItemViewMapper.cs` (weight in both `ToView` variants), `EquipApplier.cs` (preference a required
  argument of `EquipHero`; unequip step; logs), `AutoEquipService.cs`, `AwayEquipService.cs`, `LeaderShoppingService.cs`.
- **G3c UI and proof:** `HeroDetailVM.cs`, `CompanionSuiteRoster.xml`, DE strings, rig scenario, README, status here.

Status (2026-12-22): G3a, G3b and G3c are done; 1224 unit tests pass. In the rig every one of the 20 CS scenarios passed
with the final product code, split over two runs: run 20261222-075049-402b passed 19 (muster-upgrade failed on a tied
test setup, fixed afterwards) and run 20261222-075955-3498 passed muster-upgrade (its geometry checks failed because the
rig display had changed to a 1707x480 screen). AC3, AC5 and AC7 rest on unit tests; the rig only clicks through the
polearm choice. Not run: a rig check of the leader's market purchase, a save and reload, and the visual check at
5120x1440 (AC8, open).

## Ansatz + Architektur

Same Logic + Connector split as the rest of the suite. All decisions above are engine-free and
unit-tested; the connector layer only reads/writes the game.

New engine-free folders (linked into the test project):
- `src/Allowance/` - `AllowanceAccount` (weekly credit, cap, unlimited, available budget given player
  gold and reserve, withdraw/refund, hand back), `AllowanceSettings`.
- `src/Shopping/` - `MarketOffer` (`ItemView` + buy price), `ShoppingRequest`/`ShoppingPlan`/`Purchase`,
  `ShoppingPlanner` (priority order Body -> Weapons -> Head -> Leg -> Gloves -> Cape -> Horse ->
  Harness; per step: best affordable usable item via the existing selectors; net cost = buy price -
  resale of the replaced item; improvement margin; max share per item; ranged weapons bought only
  with matching ammo as one step; first horse when Riding >= threshold).
- `src/Muster/` - `TroopNode`/`ITroopTree` (id, tier, class, upgrade targets), `MusterPlan`
  (targets per troop id, culture id), `MusterPlanner` (composition shares target vs current, deficits
  counting troops already on a path, upgrade target choice, recruit list, release list),
  `MusterPresetFormat` (serialize/parse).
- `src/Trips/` - `TripPlanner` (choose nearest eligible town: friendly, not besieged, has market or
  right culture for recruiting) and `TripState` (Idle -> Travelling -> Arrived -> Done/Cancelled with
  reason; max duration watchdog).

Connector layer (`src/Integration/`):
- `AllowanceBehavior : CampaignBehaviorBase` - weekly payday, `SettlementEntered` shopping/recruiting
  hook, hourly trip watchdog, `SyncData` for allowance, plan and trip state.
- `MarketGateway` - reads town stock and prices, executes buy/sell with gold flowing player -> leader
  -> town and back so the leader's `Hero.Gold` is net unchanged; reconciles with the leader's actual
  gold delta (prices move per unit).
- `LeaderEquipApplier` - writes the chosen items into the leader's `BattleEquipment` (reusing the
  existing `ItemViewMapper` and slot mapping).
- `PartyTripController` - one `SetMoveGoToSettlement` + rethink at trip start; while the trip is
  Travelling an `AiHourlyTickEvent` listener adds a high-scoring `GoToSettlement` behaviour for the town
  (score 10, like vanilla `AiVisitSettlementBehavior`); restore = rethink on arrival or cancel (army,
  battle, siege, war, timeout, leader lost). The AI is never locked, so fleeing and avoiding enemies keep
  working and no AI lock is ever saved.
- `PlanAwareTroopUpgradeModel` (decorator, D7), recruit control (D8), `MusterRecruiter`.
- `CultureTroopTree` - builds `ITroopTree` from a culture (incl. modded).
- `MusterPresetStore` - file IO for D13.

UI (`src/UI/`, `GUI/Prefabs/`):
- `ClanPartyAllowanceMixin` (VM mixin on the Clan party item) + `ClanPartyAllowancePanelPatch`
  (UIExtenderEx prefab extension after `PartiesWageCapParent`).
- `MusterGauntletScreen` + `MusterVM`/`MusterTroopRowVM`/`CompositionBarVM` + `CompanionSuiteMuster.xml`.
- `LeaderDialogs` - three player lines on `hero_main_options`: ask about the allowance, send to market,
  hand back the remaining allowance (hand back = ledger to 0; gold never left the player).
- Messages via one small helper (`PlayerMessages`) so payday and purchase lines are uniform and can
  be muted (MCM).

Persistence: new saveable classes `AllowanceData` (class id 2) and `MusterPlanData` (class id 3) in
their own dictionaries `Dictionary<Hero, AllowanceData>` / `Dictionary<Hero, MusterPlanData>`, new
`SyncData` keys; plan targets stored as one string (`troopId=count;...`) to avoid extra container
definitions. Additive, `Version` field, null guards, pruned on death.

MCM (globals only; new groups after the existing five):
- `6. Allowance`: master switch (on), default weekly allowance for new party leaders (0, 0-50,000),
  allowance cap (30,000; 0 = none), player minimum reserve (5,000), payday/purchase messages (on).
- `7. Shopping`: max share per item (40 % of available budget), improvement margin (10 %), buy a horse
  if none (on), minimum Riding for a first horse (30), use own party loot first (on).
- `8. Muster & trips`: automatic shopping trips (on), days without purchase before a trip (14),
  minimum budget for a trip (3,000), maximum trip duration (10 days), recruitment trips (on), release
  unwanted troops (off), max released per week (5).

### Slices (vertical tracer bullets)

| Slice | Delivers (end to end) | Depends on |
|-------|-----------------------|------------|
| A1 Allowance | account logic + persistence + weekly payday + messages + MCM group 6 + Clan panel (slider, balance, unlimited, self-shopping toggle) | - |
| A2 Market shopping | planner + market gateway + equip on settlement entry + sell-back + messages + MCM group 7 | A1 |
| A3 Orders & trips | trip planner/controller + automatic trips + cancel rules + dialog lines + panel button "Send to market" | A2 |
| M1 Muster plan | troop tree + plan + composition + presets + Muster window (+ allowance section) + panel button | A1 |
| M2 Muster execution | upgrade decorator + recruit control + recruiter + recruitment trips + optional release + MCM group 8 | A3, M1 |
| G2 Composition shares | class shares + planner (shares to per-troop targets) + Shares/Advanced mode in the Muster window + shares presets; M2 unchanged | M1, M2 |

A2 and M1 can run in parallel after A1 (different files).

## Scope

In:
- Allowance per clan party leader (not the player): weekly amount 0-50,000 or unlimited treasury
  access, savings carry over, cap, never below the player's minimum reserve, hand back.
- Shopping on entering a friendly town: best affordable item per slot in the fixed priority order,
  replaced item sold back to the town, skill requirements and weapon class respected, first horse by
  Riding, max share per item, own party loot used first, modded market items work.
- Muster plan per leader: target count per troop of a culture tree (incl. modded cultures), target vs
  current composition (infantry/archers/cavalry/horse archers), presets across saves.
- Execution: promote along the plan, recruit troops that lead to the plan, recruitment trips to towns of
  the plan's culture, optional gradual release.
- Orders: three dialog lines, panel buttons, automatic shopping trips after N days without purchase;
  never while in an army, battle or siege; trip cancelled if the town turns hostile or besieged.
- On-screen messages per payday and per purchase (who, what, where, remaining budget).
- MCM groups 6-8; per-leader settings in the Clan panel and the Muster window.

Out of scope:
- Main-party troops; party support roles in companion parties (D5); caravans and garrisons.
- Translations (D15); restyling the existing Alt+A roster screen (follow-up; done 2026-12-15 with the Alt+A fix Q1).
- Re-equipping AI lords of other clans (SPEC.md domain 5 remains life-event only).
- Ships/fleets (NavalDLC) as purchasable equipment.
- Size note: this exceeds the ~10-file guideline. It is split into five slices; each slice is its own
  build-test-review cycle with its own commit.

## Akzeptanzkriterien

Unit (xUnit, engine-free):
- [x] AC1 Weekly credit adds the allowance, respects the cap, carries savings over; unlimited mode
  ignores the ledger; available budget never lets player gold fall below the reserve; hand back sets 0.
- [x] AC2 Shopping planner: priority order kept when the budget runs out; never buys an item the hero
  cannot use (skill gate, archetype weapon class); ranged weapon only together with matching ammo;
  net cost (buy - resale) within budget and buy price within the per-item share; no purchase without
  the improvement margin; first horse only at Riding >= threshold; deterministic tie-breaks.
- [ ] AC3 Muster planner: composition shares correct; deficits count lower-tier troops already on a
  path; upgrade choice leads toward a deficit and never toward an unplanned branch; recruit list
  covers only remaining deficits; release list empty while the switch is off.
- [x] AC4 Trip planner: never chooses a hostile, besieged or unreachable town; cancel reasons for army,
  battle, siege, war and timeout; no start while in army/battle/siege.
- [x] AC5 Preset format round-trips, ignores unknown troop ids, rejects malformed lines without crashing.

In-game (TestRig scenarios, deterministic, never saving):
- [x] AC6 `companion.allowance-payday`: leader with allowance 1,000 -> after a weekly tick
  (the scenario calls the payday entry point `RunPayday()` directly; a real weekly tick is not
  deterministic in the rig) balance 1,000; cap holds; player gold unchanged; allowance survives a save round-trip of the data object.
- [x] AC7 `companion.market-shopping`: leader in a friendly town with seeded stock and budget -> better
  body armor bought and equipped, replaced item in the town roster, leader `Hero.Gold` unchanged, player
  gold and ledger reduced by exactly the net cost, message emitted, player inventory
  (`MainParty.ItemRoster`) unchanged (D17 invariant).
- [x] AC8 `companion.shopping-trip`: order -> party targets the chosen town; war declared on the town
  owner -> trip cancelled, the party no longer heads for the town and `DoNotMakeNewDecisions == false` throughout (never locked); a party already standing in the town shops at once and the trip ends Done.
- [x] AC9 `companion.muster-upgrade`: plan-managed party with upgrade-ready troops -> upgrades go only
  toward planned troops; a party without a plan upgrades as in vanilla.
- [x] AC10 `companion.muster-recruit`: plan-managed leader enters a town -> only troops on a path to the
  plan are recruited, paid from the party's gold.

UI (screenshot from the rig, else the maintainer at acceptance):
- [ ] AC11 Clan > Parties shows the allowance panel below the wage control for a companion party (not for
  the player's party), with SandBox and NavalDLC prefabs; slider, unlimited and self-shopping toggles
  persist; merely viewing the panel creates no account (D3).
- [ ] AC12 Muster window: culture switch, rows per troop with in-party count, target, -10/-/+/+10 and a
  target-vs-current bar, composition bars, presets load/save/delete; opens from the panel and from Alt+A.
- [ ] AC13 The three dialog lines appear only for clan party leaders and do what they say.

Process:
- [ ] AC14 Build green (probe build to a stage folder), all unit tests green, review done, committed and
  pushed per slice; SPEC.md slice table updated.

## Umsetzungs-Schritte (TODOs)

Before each slice: close its [OPEN] points (see Verification). File paths relative to the repo.

Slice A1 - Allowance
1. [S] haengt ab von: - | betrifft: `src/Allowance/AllowanceAccount.cs`, `src/Allowance/AllowanceSettings.cs`,
   `tests/CompanionSuite.Tests/AllowanceAccountTests.cs`, test csproj | account logic per AC1, tests first.
2. [S] haengt ab von: 1 | betrifft: `src/Persistence/AllowanceData.cs`, `CompanionSuiteSaveDefiner.cs`,
   `src/Integration/AllowanceBehavior.cs`, `src/CompanionSuiteSubModule.cs`, `src/CompanionSuite.csproj` |
   saveable class id 2 + dictionary, behavior with weekly tick and `SyncData`, prune on `HeroKilledEvent`,
   registration.
3. [S] haengt ab von: 2 | betrifft: `src/Config/CompanionSuiteMcmSettings.cs`, `src/UI/PlayerMessages.cs` |
   MCM group 6, bridge into `AllowanceSettings`, payday message.
4. [S] haengt ab von: 2 | betrifft: `src/UI/ClanPartyAllowanceMixin.cs`, `src/UI/ClanPartyAllowancePanelPatch.cs`,
   `GUI/Prefabs/CompanionSuiteAllowancePanel.xml` | panel per D11/D12 (without the two buttons).
5. [S] haengt ab von: 2 | betrifft: `tests/InGame/.../AllowancePaydayScenario.cs` | AC6.

Slice A2 - Market shopping
6. [S] haengt ab von: 1 | betrifft: `src/Shopping/*.cs`, `tests/.../ShoppingPlannerTests.cs` | planner per AC2,
   reusing `ArmorSelector`/`WeaponSelector`.
7. [S] haengt ab von: 6 | betrifft: `src/Integration/MarketGateway.cs`, `src/Integration/LeaderEquipApplier.cs`,
   `AllowanceBehavior.cs` | buy/sell/equip on `SettlementEntered`, own loot first, gold reconciliation.
8. [S] haengt ab von: 7 | betrifft: `CompanionSuiteMcmSettings.cs`, `PlayerMessages.cs` | MCM group 7, purchase messages.
9. [S] haengt ab von: 7 | betrifft: `tests/InGame/.../MarketShoppingScenario.cs` | AC7.

Slice A3 - Orders & trips
10. [S] haengt ab von: 7 | betrifft: `src/Trips/*.cs`, `tests/.../TripPlannerTests.cs` | AC4.
11. [S] haengt ab von: 10 | betrifft: `src/Integration/PartyTripController.cs`, `AllowanceBehavior.cs`,
    `src/Persistence/AllowanceData.cs` | trips, watchdog, cancel rules, trip state persisted.
12. [S] haengt ab von: 11 | betrifft: `src/Integration/LeaderDialogs.cs`, `ClanPartyAllowanceMixin.cs`,
    allowance panel prefab | three dialog lines, "Send to market" button.
13. [S] haengt ab von: 11 | betrifft: `tests/InGame/.../ShoppingTripScenario.cs` | AC8.

Slice M1 - Muster plan
14. [P] haengt ab von: 1 | betrifft: `src/Muster/*.cs`, `tests/.../MusterPlannerTests.cs`,
    `tests/.../MusterPresetFormatTests.cs` | AC3 (planning part), AC5.
15. [S] haengt ab von: 14 | betrifft: `src/Integration/CultureTroopTree.cs`, `src/Integration/MusterPresetStore.cs`,
    `src/Persistence/MusterPlanData.cs`, save definer, `AllowanceBehavior.cs` | tree, presets file, persistence.
16. [S] haengt ab von: 15 | betrifft: `src/UI/Gauntlet/MusterGauntletScreen.cs`, `MusterVM.cs`,
    `MusterTroopRowVM.cs`, `CompositionBarVM.cs`, `GUI/Prefabs/CompanionSuiteMuster.xml`, roster entry,
    panel button | Muster window per AC12.

Slice M2 - Muster execution
17. [S] haengt ab von: 13, 16 | betrifft: `src/Integration/PlanAwareTroopUpgradeModel.cs`,
    `CompanionSuiteSubModule.cs` | decorator around the registered model (D7).
18. [S] haengt ab von: 17 | betrifft: recruit control (D8), `src/Integration/MusterRecruiter.cs`,
    recruitment trips via `PartyTripController`, optional release, MCM group 8.
19. [S] haengt ab von: 18 | betrifft: `tests/InGame/.../MusterUpgradeScenario.cs`,
    `MusterRecruitScenario.cs` | AC9, AC10.
20. [S] haengt ab von: 19 | betrifft: `SPEC.md`, `README.md` | slice table, feature docs, D16 recorded.

Parallel waves: Welle 1: #1-#5 (A1) - Welle 2 (after A1, parallel, disjoint files except
`AllowanceBehavior.cs` -> M1 touches it only in #15, scheduled after #7): #6-#9 (A2) and #14 (M1 logic)
- Welle 3: #10-#13 (A3) and #15-#16 (M1) - Welle 4: #17-#20 (M2).

## Verification

Pre (close [OPEN] before the slice that needs it, with `ilspycmd`/runtime check):
- O1 (A1) UIExtenderEx: mixin target for the abstract `ClanPartyItemVM` (abstract vs concrete
  `ClanPartyItemWithPartyVM`) and whether the prefab extension on `ClanPartiesRightPanel` also applies
  when NavalDLC's override is the one loaded.
- O2 (A2) Which behavior stocks weapons/armor/horses into town `ItemRoster` (decompile found none);
  check at runtime in the A2 scenario, seed stock there.
- O3 (M2) closed 2026-12-21: a decorator is safe; see "M2 design" (callers: AI `RecruitVolunteersFromNotable` and the
  player's `RecruitmentVM` with `Hero.MainHero` as buyer). No Harmony needed.
- O4 (M2) closed 2026-12-21: `AddModel<T>` passes the previously registered model to `Initialize`, so `BaseModel` is
  NavalDLC's internal model when the suite loads after NavalDLC; `UpgradeReadyTroops` consults `IsTroopUpgradeable`
  per roster element; see "M2 design".
- O5 (A3) closed: `NavigationType` comes from `AiHelper.GetBestNavigationTypeAndAdjustedDistanceOfSettlementForMobileParty` (as vanilla's visit behaviour). `DoNotMakeNewDecisions` is a saved property, so the lock was dropped altogether: trips steer through an AI behaviour score instead (see "Decisions after Gate 2", A3 steering); nothing locked is ever saved and no README note is needed.
- O6 (M1) Configs folder API for presets; troop portrait widget (`ImageIdentifierWidget` data) in 1.5.7.

Post (per slice):
- Unit: `dotnet test tests/CompanionSuite.Tests/CompanionSuite.Tests.csproj` (host .NET SDK, workspace rule).
- Probe build only, never into the game folder while the maintainer plays:
  `MSBuild.exe src/CompanionSuite.csproj -p:Configuration=Debug -p:Platform=x64 -p:BannerlordModulesPath=<stage>`
  (Git-Bash: only `-p:` switches).
- In-game: `BannerlordTestRig` `runner/Invoke-TestRig.ps1` on 192.168.178.20, scenarios of the slice;
  the test PC is shared by several sessions: book every rig run beforehand with the coordinating
  session. Keep runs few: one run per slice.

## Equipment autonomy queue

### Q4a/Q4b+ implementation (adopted per standing approval, 2026-12-15)

Goal: companions act on their own so the player feels it in play (before: Equip Off for everyone, equip only on
inventory open; one evening gave 134 passes with 0 changes).

- **Q4a defaults** (`src/Core/AutoDefaults.cs`): a never-touched hero gets Equip = Auto and PartyRole = Auto;
  Development = Auto only for a genuinely new companion (the `NewCompanionAdded` hook) and only when MCM "Allow
  irreversible automation" (`DevelopmentService.AllowIrreversibleAutomation`) is on; the daily catch-up for old
  saves never turns Development on (`AutoDefaultsTrigger.CatchUp`). The archetype stays the live suggestion until pinned. It has hysteresis
  (`CombatArchetypeAdvisor.SwitchMargin` = 15): an unpinned hero keeps its last applied suggestion unless the new
  deciding skill (or Riding versus the mounted floor and Athletics) wins by the margin. The applied suggestion is
  persisted in `profile.Archetype` (source Suggested) by `RefreshSuggestions` (session launch and daily tick) and by
  every equip pass, so UI and worn gear agree; a pinned archetype is never changed. "Untouched" = no profile, or all four automation levels Off, archetype
  not pinned and no task assignment. Hooks: `CampaignEvents.NewCompanionAdded` and, as fallback for old saves and
  family members, the `DailyTickEvent` (`CompanionSuiteBehavior.EnsureDefaults`). The player hero is never touched.
- **No downgrade across modifier variants**: the selectors rank by item id, so a worn "Fine X" against a stored
  plain "X" looked like a tie. `EquipApplier.TrySwapSlot` now asks `ItemRanking.ReplacesWorn`: the same item
  replaces the worn one only as a strictly better modifier variant.
- **Party roles under automation** (`PartyRoleService.Recommend(automaticOnly: true)`, used by the automatic pass
  only): only Auto heroes (never the player hero) are candidates, and a role currently held by anyone else - the
  player hero, a hero whose party-role facet is not Auto, i.e. a role set by hand - is left alone
  (`PartyRoleAdvisor.Assign(..., lockedRoles)`). Vacant roles and roles held by Auto heroes are reassigned. The
  explicit command in the party-role screen (`ApplyRecommendation()`) still plans over everyone. Before this
  change the automatic pass could overwrite any role.
- **Undefined archetype** (`src/Suitability/ArchetypeFallback.cs`): a hero without any weapon skill is equipped
  as Cavalry (Riding >= 50 and > Athletics, same rule as the advisor) else Infantry, instead of being skipped. Not
  stored; it only decides what to wear.
- **Q4b+ triggers**: besides inventory open, `DailyTickEvent` runs one equip pass for the Auto heroes of the main
  party (`AutoEquipService.RunDailyPass`; same rules: never MainHero, never locked items, worn item competes so no
  downgrade, inventory only, displaced items go back to the party inventory). **No inventory-change trigger:**
  vanilla has only `ItemRoster.RosterUpdatedEvent` (fires on every add, incl. food consumption and our own swaps;
  not a clean signal) and loot events (`OnLootDistributedToPartyEvent`, only battle loot); a debounce on them
  was not built. Daily plus inventory open is the contract.
- **Output**: at most one chat line per in-game day ("Companions re-equipped: Ana (2 slots), Bor (1 slot)",
  `DailyEquipSummary`, keys `CMS_Auto_Daily*`, prefixed "Companion Suite: " like the other chat lines); no popups or inquiries. Log: one line per change starting with
  `equip <hero> | <slot> | old -> new | <trigger>: better for <archetype> (eff, tier)`, plus
  `equip daily pass: M slot(s) changed [N hero(es) checked]` and the per-feature count line
  `summary daily equip: changed=N skipped=N failed=N`; a hero skipped for a stable reason writes
  `skip equip <hero>: <reason>` once, not every day.
- **Save safety**: no new saved type and no new SyncData key. One new `SaveableField(9)` (`DefaultsApplied`, int)
  on the existing `CompanionProfileData`. Why a marker: "untouched" derived from the levels alone would re-enable
  Auto every day for a hero the player later set to all-Off on purpose. The marker makes the check run exactly once
  per hero. Old saves read it as 0, so they are classified by the rule above once. A save written with this field
  loads in an older build (unknown field ignored). Removing the mod drops the whole profile dictionary exactly as
  before; the field adds nothing a vanilla load must resolve.
- **Release note**: "New companions start with automatic equipping and party roles (and development, if irreversible
  automation is enabled). In old saves, companions you never configured get equipping and party roles on Auto once;
  development is never switched on automatically there. Automatic party roles only take over vacant roles or roles
  held by Auto companions: roles you assigned by hand, or that the player hero holds, stay. Known downside: a hero
  you had deliberately left on Off in an old save is also switched to Auto once; set it back to Off and it stays
  Off."
- **Not verified in game** (no rig run in this slice): `companion.auto-equip-daily`
  (`tests/InGame/CompanionManagementSuite.Scenarios/AutoEquipDailyScenario.cs`) is built, not yet run.

### E-away implementation (adopted per standing approval, 2026-12-15)

Goal: companions who are NOT in the main party keep their gear up to date on their own, so the player feels the suite
working across the clan. Triggered by the same `DailyTickEvent` handler, after the main-party pass
(`AwayEquipService.RunDaily`, `src/Integration/AwayEquipService.cs`). Engine-free rules in `src/Equip/AwayEquip.cs`
(`AwayEquipEligibility`, `AwayCadence`, `AwayTally`).

- **Who** (`AwayEquipEligibility.Classify`): only heroes whose Equip level is Auto (checked before anything else, so
  Off/Suggest heroes cost no roster scan), never the player hero, alive, active, not a child, not a prisoner, and not in
  the main party. Path by place: member of another own clan lord party = **away**; leader of such a party = **loot**;
  governor in place = **governor**. Caravans, garrisons and foreign parties are not ours (`AwayPartyKind.Other`).
- **(b) Members, tag `away`**: `EquipApplier.EquipHero(..., source: party.ItemRoster)`. Same rules as the main-party
  pass (worn item competes, `ItemRanking.ReplacesWorn`, locked items never taken, displaced items go back into the
  roster the item came from, i.e. the party's own roster). The main party inventory is never read for them.
- **(c) Leaders, tag `loot`**: the same call on their own party roster, daily. No buying in this pass; the town-entry
  shopping (`LeaderShoppingService.ShopNow`) is unchanged.
- **(a) Governors, tag `governor`**: `LeaderShoppingService.ShopAsGovernor` reuses the planner (`ShoppingPlanner`), the
  market snapshot and the step execution of the leader path, at the market of the town they govern. Cadence:
  `AwayCadence.IsDue(day, heroId, GovernorIntervalDays = 3)`, i.e. once per 3 days, staggered per governor by a stable
  hash of the hero id (no saved state; after a load the same schedule applies). A governor is "in place" when
  `Town.Governor == hero`, the hero stays in that town, belongs to no party and the town belongs to the player clan
  (`HeroEligibility.IsGovernorInPlace`).
- **Governor account rule**: before this slice a governor could not hold an allowance account in practice
  (`AllowanceService.IsEligible` and the payday accepted party leaders only; accounts are created by the Autonomous toggle
  or payday default, both leader-only). Smallest consistent rule built: a governor in place is eligible for an account
  exactly like a leader (`AllowanceService.IsEligible`), the weekly payday credits governors with an account (and creates
  one only when MCM "default weekly amount" > 0, the same rule as for leaders), and shopping needs an existing account
  with "shops on own" on. No account is created silently. Consequence: today a governor gets an account only through
  the payday default, or by keeping the one he had as a leader; there is no UI to set one up for a governor
  (the Autonomous toggle lives in the leader panels). **Plainly:** a leader who becomes governor keeps his account and
  from then on shops at his town's market every 3 days (budget = balance, bounded by the player's gold above
  `PlayerMinimumReserve`), and there is no governor UI to switch that off yet (the only switches today: remove the account
  or turn "shops on own" off, both reachable only while he leads a party). The payday creates a governor account only
  when the default weekly amount is above 0, the same rule as for leaders. Open point: a roster/hero control for governors.
- **Governor purchase mechanics**: a governor has no party and so no roster. Items transit a per-visit scratch roster
  (`MarketGateway.RosterOf`); the trade runs directly against the town's roster and gold
  (`GiveGoldAction.ApplyForCharacterToSettlement` / `ApplyForSettlementToCharacter`), the player's purse pays and
  receives, and the allowance is booked from the player's real gold delta (same ledger idea as the leader path, but not
  the same code: there is no leader purse to pre-fund). Prices use the main party's trade skills (the player pays).
  Reserve (`PlayerMinimumReserve`) and per-item share rules are the planner's. On a purchase the town books the vanilla
  trade tax as `SellItemsAction` does (town gold minus the tax share, `TradeTaxAccumulated` plus the commission); a sale
  to the town carries no tax, as in vanilla. If a later step of the direct trade throws, the earlier steps are reversed
  (tax, item, gold), the error is logged and the player's gold delta re-read. The scratch roster is released in a
  `finally` and cleared on session launch, so nothing leaks into another save.
- **Displaced item (governor)**: what a governor takes off is sold back at the same market and the proceeds go back into
  the allowance balance (net cost), as on the leader path. If the town cannot pay, the item moves to the player's party
  inventory with a log warning instead of vanishing (`MarketGateway.ReleaseTransit`); such units are counted in the daily
  count line ("N item(s) moved to your inventory"; not in the chat summary, which has no new strings). Vanilla gives no rule to follow:
  `ChangeGovernorAction` (checked) neither equips nor stores anything for a governor, and a governor has no roster; no
  other vanilla handling of a governor's displaced gear was found (not exhaustively searched).
- **(d) Leader no-downgrade, checked**: armor: the worn item competes through `BeatsWorn` on the modifier-aware
  effectiveness, strictly better and above the margin; weapons: the worn weapons are candidates and the whole loadout must
  beat the worn one by the margin, a same-id weapon is never swapped. So a plain item never replaces a Fine variant of the
  same item on that path; regression tests in `LeaderNoDowngradeTests`. One real gap fixed: the leader's own party loot
  offered to the planner ignored the player's inventory locks; `MarketGateway.Read` now skips locked ids
  (`InventoryLocks`, shared with `EquipApplier`). A **locked worn** item keeps its slot on every path: the shopping
  snapshot withholds the offers of every category a locked worn piece occupies (`WornLockRule`; one locked weapon blocks
  all weapon categories, as the loadout is decided as a whole), a displaced locked item is never sold, and
  `EquipApplier.TrySwapSlot` does not replace a locked worn item. `ItemRanking.ReplacesWorn` is used by `EquipApplier` only
  (loot and member passes); the planner path needs no such rule because its `BeatsWorn` already compares the
  modifier-aware effectiveness strictly with a margin. `LeaderNoDowngradeTests` fail when `BeatsWorn` is weakened
  (checked by mutation: 4 of them go red).
- **Fights and sieges**: members and leaders whose party is in a map event or a siege (either side) and governors of a
  besieged town are skipped (`AwayHeroFacts.InBattleOrSiege`). A governor who was due but could not shop (no account,
  siege) is counted as skipped, not as checked.
- **Log volume**: the away pass takes the lock set once per run and logs nothing per hero when the party roster holds no
  usable (unlocked equipment) row. `SuiteLog` has no quiet-pass mechanism (and the main-party daily pass in 4b78b44 does not
  use one either), so a roster with gear that turns out not better still writes the usual per-hero equip block.
- **Output**: no new popups, no new chat strings. The changes of all paths (main party daily pass, away, loot, governor)
  feed the same `DailyEquipSummary`, so a day still shows at most one summary line ("Companions re-equipped: ..."). Log: one
  line per change starting with `equip ` (`equip <hero> | <slot> | old -> new | <away|loot|governor>: ...`), plus one count
  line per pass `equip away pass: T slot(s) changed [members N checked/M slot(s), leaders ..., governors ... (K not due, S skipped); I item(s) moved to your inventory]`
  (written only on a day with a change; the daily count is in `summary daily equip: ...`; a skipped governor is logged once by the shopping service as `skip shopping <hero>: <reason>`). Clan heroes that fit
  neither the main-party pass nor an away path (idle in a town without governor duty, in a foreign party, prisoners, children)
  are out of scope of both passes and write no skip line and no count, by design (noise cut). The governor's own
  purchase chat lines (`PlayerMessages.Leader*`) are suppressed on the governor path.
- **Save safety**: no new saved type or field. Governor accounts use the existing `AllowanceData` entries.
- **Release note**: "Companions who are away from your party now keep their gear up to date too: members and leaders
  of your other parties take better items from their party's inventory every day (locked items and your own character
  are never touched), and governors with an allowance buy gear at the market of their town every few days. You still see
  at most one summary line per day."
- **Not verified in game** (no rig run in this slice): `companion.away-equip` (`AwayEquipScenario.cs`) is built, not run.
  Governor shopping has unit tests for eligibility, cadence and the no-downgrade planner rules only; the market mechanics
  (direct trade against the town, price lookup with the main party) are unverified in game and no rig scenario covers
  them (the campaign fixture owns no governed town).

### D19 main-party shopping (coordinator decision 2026-12-16, details adopted per standing approval)

Goal: companions who travel with the player keep their gear up to date in every town without a click, from their own
allowance. Supersedes G4 ("default off per hero"). Ticket T-0599. Coordinator guards: the reserve is a floor, one chat
line per town visit, inventory first, purchases straight onto the hero, no coupling to AutoTrader.

- **Who:** managed heroes (companions and family) of the player clan in the main party, never `Hero.MainHero`
  (`HeroEligibility.IsMainPartyCompanion`). `AllowanceService.IsEligible` accepts them next to own-party leaders and
  governors in place. A hero shops when all of this holds (`MainPartyShoppingRules`, engine-free): allowance master switch
  on, Equip = Auto, an account with "shops on own" on.
- **Default, once per hero:** the automation round (daily tick and session start, after `EnsureDefaults`) opens an account
  for a main-party companion whose Equip is Auto and who has **no account yet**: weekly amount = MCM "Autonomous default
  allowance" (1000), balance 0, self-shopping on. Development stays as Q4 set it; nothing irreversible is switched on.
  **The account itself is the "already considered" marker**: switching self-shopping off in view C keeps the account, so
  the default never comes back. That needs no new save field. Equip not on Auto (a deliberate Off) = no account.
- **Consequence, accepted:** a companion keeps the account when they later lead a party or govern a town, and then shops
  under the rules of that path (leaders: town entry and trips; governors: every 3 days). The Clan panel shows and edits it.
- **Payday:** main-party companions with an account are credited like leaders and governors; still one chat line. The
  payday never opens a main-party account (the round does).
- **Trigger:** `BeforeSettlementEnteredEvent` of the main party at a town, once per visit (`_shoppedThisVisit`, so an alley
  entry inside the town does not repeat it). It fires before AutoTrader's `AfterSettlementEntered`, so companions see the
  loot before it is sold. Skipped while at war with the town, besieged, in a map event or with the player a prisoner.
- **Order inside a visit** (`MainPartyShoppingService.RunTownVisit`): first every shopping companion takes better pieces from
  the party inventory (the existing `AutoEquipService` path, trigger `town`), then each one shops. All inventory steps run
  before the first purchase, so a piece one companion hands back can still serve the next one.
- **Player first (T-0630):** this path never touches the player. While the player's armor switch is on, armor in the
  inventory that is an upgrade for a player slot without a hand lock is withheld from the companions in this step; the
  next regular pass (player first) decides about it.
- **Buying:** `LeaderShoppingService.ShopAsMainPartyMember`: same planner, margin, per-item share, locks and no-downgrade
  rules as leaders. **D17:** a main-party hero's `PartyBelongedTo.ItemRoster` is the player's inventory, so this path
  uses the governor mechanics (direct trade against the town through a per-visit scratch roster). Loot is not offered to
  the planner here, the inventory step already took it. The replaced piece is sold to the town and credited to the
  allowance (a forged piece never, see below); if the town cannot pay, it goes to the party inventory instead of being lost. A budget of 0 ends the hero's
  visit before the market is read, also when a sale alone could have paid for a swap.
  **Forged gear (T-0687):** a piece the player forged (`ItemObject.IsCraftedByPlayer`, set by vanilla when forging and after
  each load; not `IsCraftedWeapon`) is never sold, in all three shopping modes, in recovery/rollback and in the away pass.
  Reason: vanilla deletes player-crafted items from town stock daily, so a sale is final, and
  `PartiesSellLootCampaignBehavior` sells a lord party's whole roster on town entry. A replaced forged piece therefore goes
  to the player's inventory (`ReplacedGearRule`, `MarketGateway.KeepCrafted`, one proof line "kept crafted item ...");
  it wins over a lock as the reason, and its resale value counts as 0 in the plan.
  Out of scope: a forged piece that lies unworn in a lord party's roster is still sold by vanilla on town entry.
  **Role and rating (review fixes):** the role is the one Auto-Equip uses (`AutoEquipService.ResolveArchetype`: pinned only when set by
  hand, else the live suggestion), for leaders and governors too. Because the equip pass ignores modifiers, the market snapshot of
  a main-party companion rates an offer with `min(1, modifier factor)` and a worn item with `max(1, factor)`
  (`MainPartyShoppingRules.OfferFactor/WornFactor`; prices and ids unchanged), so no piece is bought twice for its bonus.
  A leader or governor without weapon skills now shops in the fallback role (never "no archetype"), and the live suggestion is stored in the
  profile as in the daily refresh (`ApplySuggestion`).
- **Reserve** (`AllowanceReserve`, engine-free): `max(PlayerMinimumReserve, WageDays x daily wage of the main party)`, a
  floor, not an allocation. MCM "Keep wages (days)" (group 6, 0-30, default 3). It applies to every spender: main-party
  companions, leaders, governors and the trip budget. With the default 5000 a player with 300-800 gold has a budget of 0
  for everyone. AutoTrader's own setting is not read (no reflection, no coupling); revisit once when T-0628 ships its getter.
- **Output:** at most one chat line per visit for all companions, naming the buyers, their items and the net gold, with the
  inventory changes appended; nothing when nothing changed, and no line when the reserve stops a purchase (log only, else
  every town in the early game would repeat it). "Show allowance messages" mutes it. No popup.
  Replaced items the town could not pay for (they went to the inventory) and a shopping error that booked gold are appended to that
  one line, or form it alone when nothing else changed. A visit in which no companion takes part writes no decision, only a deduped
  `skip town-visit main party: no companion takes part`.
- **View C:** a row in the equipment section for main-party companions (hidden for everyone else and while the allowance is off):
  self-shopping toggle, weekly amount with minus/plus (steps of 500), saved balance, and a note when Auto-equip is off or
  the reserve currently blocks buying. Switching on without an account opens one with the default amount. An unlimited
  account shows "unlimited"; minus turns that off.
- **Proof log:** per hero one `shopping` decision or a stable skip reason, one `equip` line per change (inputs `main party,
  bought in <town>`), one `town-visit` decision per visit, one `allowance` decision per opened account.
- **Save safety:** no new saveable type, field or `SyncData` key; main-party heroes are further entries in the existing
  `CompanionManagementSuite_Allowances` dictionary. Older saves load unchanged; removing the mod drops the dictionary as before.
- **Release note:** "Companions in your own party now shop for themselves: when you enter a town they first take better
  gear from your inventory, then buy from their own weekly allowance (1000 by default). Change it or switch it off per hero
  in the Alt+A window. Nobody spends below your reserve, which is now the larger of the minimum reserve and three days
  of wages. Note for old saves (since the automatic defaults): a companion you had deliberately left on Off was switched to Auto
  once; set it back to Off and it stays Off, and such a companion does not shop either."

## Originaltext

> Diese Funktionen übernehmen. Generell kannst du daran sehen dass die ingame dashboards professioneller
> gebaut werden können.

(The maintainer, referring to the Workshop mod's feature slides: per-companion purse in Clan > Parties, shopping on
town visits, dialog orders, army composition window, MCM with budget/purchases/autonomy groups.)

## Status

- Gate1: 2026-12-14 - problem confirmed by the maintainer together with the decisions
- Gate2: 2026-12-14 - The maintainer: "Alle freigeben" (D1-D17 as recommended, incl. D16)
- Mode: normal
- Welle 1: [x] #1 [x] #2 [x] #3 [x] #4 [x] #5 (A1 done 2026-12-14: 165 unit tests green; rig job 20261214-185819-b584 `-Suite CS` 5/5 Passed. AC11 partly proven in WarSails mode by `companion.allowance-panel` - panel right after the wage block, mixin bound, slider write, hidden for the player's party, no account on view; NoDlc mode and the visual look still to be checked by the maintainer)
- Welle 2: [x] #6 [x] #7 [x] #8 [x] #9 [x] #14 (A2 + M1 logic done 2026-12-15, see Welle 3 note)
- Welle 3: [x] #10 [x] #11 [x] #12 [x] #13 [x] #15 [x] #16 (A2 + M1 on main 2026-12-15 as 7c624dc, feature commits
  dcae93c/fa8bed9/6be0607: 365 unit tests green; rig job 20261215-074803-1ee3 `-Suite CS` 7/7 Passed incl.
  `companion.market-shopping` (AC7) and `companion.muster-window` (AC12 logic part). AC3 planning part proven by
  unit tests; upgrade/recruit/release parts follow in M2. AC12 visuals, Esc, inquiries and the panel button
  still need the maintainer's screenshots.
  A3 done 2026-12-15: feature commit bb0de97 (branch `feat/t0590-a3-trips`), merged to main; 436 unit tests green
  (AC4); rig job 20261215-081941-32b6 `-Suite CS` 8/8 Passed incl. `companion.shopping-trip` (AC8: order, refusals,
  order while already in the town, war cancels the trip, AI never locked). Opus review (K1 arrival in the current town,
  K2 leader loss, W1 lock replaced by AI score steering, W2-W5) fixed; re-review clean. AC13 open: the dialog lines
  are compiled and their actions share the rig-tested `TripService`, but the lines themselves are not shown in the rig
  (needs the maintainer's in-game check). Follow-ups from the re-review (optional, not yet built): V-a panel button refresh when a
  trip ends while the Clan screen is open; V-b naval parties: also try `isTargetingPort: true` like vanilla's visit
  behaviour; V-c clean orphan trips in `RunDaily` before the master-switch return; V-e optional cancel when starving.)
- G1+G5 done 2026-12-15 (feature commits 255dab1, 97322e9, 7d63219; merged to main): combat role and development
  level selectors in the Muster window on the same stored profile as the roster screen; computed Autonomous toggle
  (no new saved field) in the Muster window and the Clan panel - ON keeps a set amount else MCM
  `AllowanceAutonomousDefaultWeekly` (min 500, default 1,000), development Auto, self-shopping; OFF development Off,
  shopping off, balance and weekly amount untouched; refused while the allowance master switch is off; one
  confirmation inquiry when irreversible automation is enabled globally. All visible strings converted to
  `{=CMS_<Area>_<Key>}` with German (test `NoKeyWithoutUnderscoreForm`). 457 unit tests green; rig job
  20261215-123215-d6ef `-Suite CS` 9/9 Passed incl. `companion.autonomous-setup`. Review + two fix rounds
  (stepper clamp, zero default, Clan panel refresh via a weak listener registry, atomic SetAutonomous, German layout,
  confirmation guard). Not provable in the rig: the confirmation inquiry itself, visuals and German layout (the maintainer).
- Alt+A fix (Q1, T-0622 V3) done 2026-12-15 (commits 6c64f5c, a3917cd, 4c5d82e; main fast-forwarded to 4c5d82e):
  root cause: sprite `BlankWhiteSquare9` does not exist in 1.5.7 (real name `BlankWhiteSquare_9`), so the window had
  no background or buttons. The roster prefab is rebuilt on the native popup recipe (canvas, gradient, divider,
  frame_9, Popup close button, footer Done button, Clan item tuples, native scrollbar) - this also closes the D12
  restyle follow-up. The player is left out of the rows (own "Your character" entry follows as Q1b), empty text when
  the clan has no companions, role labels keyed (`CMS_Setup_Arch*`, "No role"), the two startup chat lines removed,
  open failures name the log path. Prevention: unit test `PrefabAssetNamesTests` checks every sprite and brush name
  in the prefabs against the game files (fail-before: 5x `BlankWhiteSquare9`). 459 unit tests green; rig job
  20261215-151110-64be `-Suite CS` 10/10 Passed incl. new `companion.roster-window` (37 checks: native canvas/frame
  sprites resolved, empty and row state, Muster button, Alt+A toggle, cleanup) with screenshots
  `companion.roster-window__roster-empty.png` and `__roster-rows.png`. Not deployed yet (the maintainer plays).
- Q1b "Your character" done 2026-12-15 (commits 6d586bd, 3dd55b9, 5ae7255, 9591774; main fast-forwarded to 9591774):
  header row above the companion rows (name + one status line); click switches the list area of the Alt+A window to a
  native detail block (title, status, "Open character screen", "Back"; Esc = Back) - no inquiry popup (T-0622 V3,
  PRINZIPIEN). "Open character screen" closes the window and pushes vanilla `CharacterDeveloperState` only from the map,
  else a localized message. The status text is built in one place (`RosterVM.BuildPlayerStatusText`); T-0630 adds the
  player's armor auto-equip state there. Body offsets derive from the `Clan.Item.Tuple` height (`Additive`). Also synced
  `docs/design/PRINZIPIEN.md` from the workspace source. 459 unit tests green; rig job 20261215-153630-c877 `-Suite CS`
  10/10 Passed, roster-window 52 checks incl. detail, back, character screen push/pop and no-overlap checks; screenshot
  `companion.roster-window__roster-player.png`. Two review rounds. Known test gap: Esc is not driven in the rig (no fake
  input); it calls the same VM command as "Back". Not deployed yet.
- T-0637 portrait tile grid in Alt+A, three player requirements, all adopted per standing approval 2026-12-15:
  (1) Role icons: a hero with a combat role shows the vanilla formation icon (infantry, bow, cavalry, horse archer)
  top-left of the portrait; a hero holding party roles shows the vanilla skill icon of each role (scouting, steward =
  quartermaster, engineering, medicine = surgeon) stacked top-right. This replaces the party-job text tag. Vanilla has
  no dedicated party-role icons and no crossbow or skirmisher formation icon, so the crossbow uses the bow icon and the
  skirmisher the infantry icon (the mounted skirmisher, added in T-0672, uses the cavalry icon); the hover text names the exact role and the mode. The player tile keeps its "You"
  marker, now on the status line. (2) Colour = mode: the name colour shows Auto (gold, `Clan.Tuple.Name.Text`), Mixed
  (cream, `Clan.Tuple.Location.Text`) or Manual (grey, `Clan.Management.PartyStrength.Text`); the status line always also
  says the word, and a localized legend line under the grid explains colours and icons. (3) Dynamic grid: the columns
  follow the available width and the tiles scale with the companion count (big busts for few, down to a minimum tile
  width for many); only then the panel scrolls. Sizing is engine-free in `src/Core/TileGridLayout.cs` (unit tests
  `TileGridLayoutTests`); the screen feeds the live scroll-area size into it every frame it changes.
- T-0670 R1: toggle state colour, localized suggestion and preview, Review/Apply labels (hero detail view: On/Off buttons use
  `ButtonBrush2` + `IsSelected`; `ArchetypeSuggestion` carries structured fields, the English `Reason` is log-only; development
  preview lines are localized, the perk reason stays in the log; "Review N change(s)..." arms, "Apply N change(s) - cannot be undone" applies).
- Welle 4: [x] #17 [x] #18 [x] #19 [x] #20 (M2a-M2c done; AC9/AC10 and `companion.muster-trip-release` green in rig job 20261221-221206-63de)
- AC: see above
- Notes: O1 closed 2026-12-14 (UIExtenderEx 3.0.2 decompiled): use `Prefabs2.PrefabExtensionInsertPatch`
  with `[PrefabExtension("ClanPartiesRightPanel", "descendant::Widget[@Id='PartiesWageCapParent']")]`,
  `InsertType.Append`, `[PrefabExtensionFileName]` (single root widget); patch matches by prefab file name, so it
  applies to the SandBox and the NavalDLC file alike. Mixin on the abstract `ClanPartyItemVM` needs
  `[ViewModelMixin(handleDerived: true)]` (without it UIExtenderEx skips abstract targets). The sibling insert is not
  hidden with the wage block -> bind own `IsVisible`. Native brushes: `Clan.Party.Wage.Text`, `Clan.Subtitle.Text`,
  `SPClan.Slider.*`, `SPOptions.Checkbox.*`, sprites `Clan\divider_mid`, `General\Icons\Coin@2x`.
  Decompile notes from 2026-12-14 (three read-only research runs); follow-up idea: restyle the
  Alt+A roster screen to the same native look (D12) - done 2026-12-15 with the Alt+A fix (Q1).
