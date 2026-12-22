# Companion Management Suite - Architecture Spec

Mount & Blade II: Bannerlord mod (v1.5.7 + War Sails / NavalDLC).
Own module on vanilla anchors - **no fork, no third-party code copied**.
Public repo -> English only. New code: high standard (Clean Code, SRP/DI).

Status: **Slices 0-3, 5, 6 done; Slice 4 partial (no caravan)**. The design below is approved;
per-slice state is in the table. Version note: `SubModule.xml` versions are the game version (v1.5.7);
"0.6.0" (`src/CompanionSuiteSubModule.cs:23`) is the mod's own feature version.

| Slice | State | Code |
|-------|-------|------|
| 0 Backbone + profiles | done | `Core/`, `Persistence/`, `UI/RosterScreen` |
| 1 Auto-Equip (armor + weapons) | done | `Equip/`, `Integration/AutoEquipService`, `InventoryOpenListener` |
| 2 Party support roles | done | `PartyRoles/`, `Integration/PartyRoleService` |
| 3 Development + Perk Excellence | done | `Development/`, `Integration/DevelopmentService` |
| 4 Assignments | governor + auto-build + own clan parties done; caravan not implemented | `Assignments/`, `Building/`, `Integration/GovernorService`, `AutoBuildBehavior`, `ClanPartyService` |
| 5 Family complete (decision 8) + inline badges (UIExtenderEx) | done (optional dependency) | `UI/ClanLordRoleBadgeMixin`, `UiExtensionBridge` |
| 6 Lords equipment | done (`EquipmentSelectionModel` override) | `Integration/RoleAwareEquipmentSelectionModel`, `Lords/` |
| Own Gauntlet UI | first roster screen only | `UI/Gauntlet/` |
| Allowance & Muster (`docs/SPEC-allowance-muster.md`) | slices A1 (allowance, payday, Clan panel), A2 (market shopping), A3 (orders and market trips), M1 (muster plan window) and G1+G5 (setup selectors, Autonomous toggle) done; M2 (muster execution: upgrades, recruit control, recruiter, recruitment trips, optional release) done (AC9/AC10 and `companion.muster-trip-release` green in the rig); G2 (composition shares, the default plan mode) done, rig green 2026-12-22, visual sign-off open; G3 (loadout preference per hero) done, visual sign-off and save/reload open | `Allowance/`, `Shopping/`, `Muster/`, `Integration/AllowanceBehavior`, `Integration/LeaderShoppingService`, `Integration/MusterService`, `UI/ClanPartyAllowanceMixin`, `UI/Gauntlet/MusterVM` |

Sergeant/formation captain stays deferred (section 7, item 6). Most [OPEN] items in section 8 were
resolved while building the slices above; where [OPEN] still appears, it is historical - the code is authoritative.

## 0. Vision & scope

Leitidee: less micromanagement - "put the right companion on the right task".
The full suite is designed up front, then implemented in vertical slices.

The **role/profile** is the single source of truth that drives multiple effects,
across **separate axes** (never conflated into one enum):

1. **Combat archetype** -> equipment + skill/perk development.
2. **Task assignment** -> what the hero *does* (party support role, governor,
   caravan, workshop, own party).
3. **Development policy** -> focus/attribute/perk allocation target.
4. **Equip policy** -> source constraints.

Confirmed product decisions (locked with user, not to be re-opened):

- Targets: **companions + own clan family**. Player hero: auto-development no; equip only as the
  armor-only opt-in of section 8e (MCM switch, default off), plus on explicit command.
- Troops: **out of scope**.
- Auto-Equip source: **only `MainParty.ItemRoster`**, only `BattleEquipment`,
  respect item locks, skill-requirement check, displaced items returned to inventory.
- Auto-Development: **spend only unspent points, never redistribute existing** (irreversible).
- Equip trigger: **apply on inventory-screen open** (patch-free) + manual button.
- Lords/AI: same role logic, docked into vanilla equipment **generation** (Phase 2).
- Every automation facet independently switchable: **Off / Suggest / Auto**;
  player override always wins and pins the value.

## 1. Verification legend

- **[V-BIN]** identifier presence confirmed in named DLL (existence sure, signature not).
- **[V-SRC]** proven by the compiling AutoTraderSpeed source (namespace + call pattern, green on 1.4.x).
- **[A]** assumption, not verified -> needs decompile.
- **[OPEN]** critical remainder, resolve with `ilspycmd` before the affected slice.

`ilspycmd` is available in the main environment; the 5 [OPEN] points below are to be
closed by decompiling the exact type before its slice starts.

## 2. Module / project structure

One module, one DLL, layered namespaces.

**SubModule.xml**: `Id="CompanionManagementSuite"`, `SingleplayerModule=true`,
DependedModules `Native` (+ load after SandBoxCore/Sandbox/StoryMode for Campaign types).
One `<SubModule>` -> `CompanionSuite.CompanionSuiteSubModule : MBSubModuleBase` [V-SRC].
Optional depended modules only when enabled: Harmony, MCM, UIExtenderEx, ButterLib.

**csproj / target** (reuse AutoTraderSpeed setup, green in VS2026/MSBuild) [V-SRC]:
`TargetFrameworkVersion=v4.8`, `Platform/PlatformTarget=x64`, `LangVersion=7.3`,
`Deterministic=true`, `OutputType=Library`. Game-DLL refs via `HintPath=$(BannerlordBinPath)\...`
with `<Private>False</Private>`; path autodetect via `Directory.Build.props`. Post-build
copy to `$(BannerlordModulesPath)\CompanionManagementSuite\bin\Win64_Shipping_Client`.
Templates: `BannerlordAutoTrader\AutoTrader\src\AutoTrader.csproj`,
`...\Directory.Build.props`, `...\src\SubModule.xml`.

**Dependencies (recommendation):**

- **Harmony**: only where no event exists (vanilla auto-roles, EquipmentSelectionModel).
  Triggers/hooks patch-free by default (update-resistant). Isolate + individually toggleable.
- **MCM v5**: yes - global toggles + default automation levels. Cheap, standard.
- **UIExtenderEx**: not initial. Only later for inline badges in vanilla rows.
- **ButterLib**: optional / deferred. Keep dependency surface small.

**Namespaces (folders):**

- `CompanionSuite` - submodule entry.
- `CompanionSuite.Core` - domain model (profiles, facets, `AutomationLevel`).
  **Pure C#, no TaleWorlds ref** -> unit-testable (mirrors AutoTrader Logic/Connector split).
- `CompanionSuite.Suitability` - suitability engine (interfaces + scoring) against abstractions.
- `CompanionSuite.Persistence` - `CampaignBehaviorBase` + `SaveableTypeDefiner`.
- `CompanionSuite.Combat` / `.Party` / `.Assignments` / `.Lords` - domains 1-5.
- `CompanionSuite.Integration` - engine bridge (connector interfaces over TaleWorlds APIs) + event hooks.
- `CompanionSuite.UI` - Gauntlet screen + view models.

**Principle:** same **Logic + `ILogicConnector`** split as AutoTrader. Domain logic knows
only interfaces (`IHeroStats`, `IInventorySource`, `IRoleAssigner`, ...); the integration
layer implements them against the engine. Keeps core logic F.I.R.S.T.-testable.

## 3. Backbone design

### 3.1 Data model - facets strictly separated

`CompanionProfile` per hero, four independent axes, each with its own `AutomationLevel`:

- **CombatArchetype**: `enum {Infantry, Bow, Crossbow, Cavalry, HorseArcher, Skirmisher, MountedSkirmisher}` (stored as int; unknown values read back as `Undefined`)
  + `ValueSource {Suggested, ManualOverride}`.
- **TaskAssignment**: Governor / Caravan / OwnParty / PartySupportRole.
  (Workshop dropped from scope - vanilla has no companion-manager construct; owner = clan.)
  Partly **exclusive** (a hero cannot govern two towns, nor be governor and caravan
  leader at once) -> model as primary assignment + validity rules, not a free multi-list.
- **DevelopmentPolicy**: target skill set (derived from archetype) + `AutomationLevel`.
- **EquipPolicy**: source constraints (only `MainParty.ItemRoster`, only `BattleEquipment`,
  locks) + `AutomationLevel`.

Persisted as a flat **POCO** (`CompanionProfileData`) of primitives (enums as int, target
skills as StringIds), not the rich domain object -> minimal save surface + migration risk.

### 3.2 Automation level - generic across facets

`AutomationLevel { Off, Suggest, Auto }`. Engine produces `Suggestion<T>` (value + score +
reasons). Application depends only on level:

- **Off** -> ignore.
- **Suggest** -> show as open suggestion in UI, no state change.
- **Auto** -> apply immediately on trigger.

**Player override always wins and pins** the value (`Source=ManualOverride`) -> suppresses
future auto-changes until "reset to auto". Central reversibility/trust lever: irreversible
facets default to `Suggest`.

### 3.3 Suitability engine

- `ISuitabilityEvaluator.Score(IHeroStats hero, RoleOrTaskKey key) -> SuitabilityScore { float Value; string[] Reasons }`.
- Strategy per role/task; inputs via `IHeroStats` adapter (`GetSkill`, `GetTrait`,
  `GetAttribute`) -> testable without the game. Adapter maps to `Hero.GetSkillValue` [V-BIN],
  `Hero.GetTraitLevel` [V-BIN], attribute getter [A].
- Scoring = weighted sum of relevant skills (+ trait/perk modifiers), normalized; `Reasons`
  feed the UI ("suggested because Scouting 180").
- **Assignment optimizer** for exclusive tasks over the pool: start **greedy** (score desc,
  best free hero). Hungarian/optimal later. Cache per hero, invalidate on level-up/skill events.

### 3.4 Persistence (concrete)

- One `CompanionSuiteBehavior : CampaignBehaviorBase` [V-SRC]; `RegisterEvents()` +
  `SyncData(IDataStore)` [V-SRC].
- `SyncData` stores `Dictionary<Hero, CompanionProfileData>`. Hero is `MBObjectBase`-referenceable;
  container/class definition via **`SaveableTypeDefiner`** [V-BIN] `AddClassDefinition(...)` [V-BIN]
  + `ConstructContainerDefinition` for the dictionary [A].
- Save-compat: additive, `Version` field in POCO, null guards on load, unique container id, enums as int.
- Register in `InitializeGameStarter` via `CampaignGameStarter.AddBehavior(...)` [V-SRC].

## 4. Domains 1-5

### Domain 1 - Combat build

**Auto-Equip** (companions + family; player hero: armor only, opt-in, section 8e):
- Anchors: source `MobileParty.MainParty.ItemRoster` [V-SRC]; target `Hero.BattleEquipment`
  (`get_BattleEquipment` [V-BIN]); slot manipulation `Equipment.GetEquipmentFromSlot` +
  `Equipment.AddEquipmentToSlotWithoutAgent` (Core) [V-BIN]; `EquipmentIndex`/`EquipmentElement`
  (Core) [V-BIN][V-SRC]; categories `DefaultItemCategories` [V-SRC]; locks
  `Campaign.Current.GetCampaignBehavior<IViewDataTracker>().GetInventoryLocks()` [V-SRC];
  skill check `Hero.GetSkillValue` [V-BIN].
- Flow: suitability -> archetype -> per-slot candidate (same weapon type/value, armor by armor
  value), skill requirement filters, displaced items returned via `ItemRoster.AddToCounts(EquipmentElement,1)` [A].
- Trigger: **on inventory-screen open** patch-free (`IGameStateManagerListener`/`ScreenManager`
  push on `GauntletInventoryScreen`; `InventoryState` via `InventoryScreenHelper.GetActiveInventoryState()` [V-SRC])
  + manual button.
- Reversibility: **high** (displaced items return) -> may be `Auto` for companions/family.
  **Player hero: armor only, behind an MCM switch (default off), per-slot hand lock, never a downgrade**
  (section 8e, T-0630); weapons and mount stay manual.
- Remainder: exact return/slot signatures [OPEN-light].

**Auto-Development** (companions + family only, NOT player hero):
- Anchors: `Hero.HeroDeveloper` (`get_HeroDeveloper` [V-BIN]); `UnspentFocusPoints`/`UnspentAttributePoints`
  [V-BIN]; `AddFocus` [V-BIN]; `CanAddFocusToSkill` [V-BIN]; `AddAttribute`/`AddAttributePoints` [V-BIN];
  perks `SelectPerk` [V-BIN] + `GetPerkValue` [V-BIN] + `PerkObject`/`DefaultPerks` [V-BIN].
  (Note: bare `AddPerk` not present -> perk path via `SelectPerk`.)
- Rule: **only spend unspent points, never redistribute** (irreversible).
- Reversibility: **none** -> default `Suggest`, `Auto` only via explicit opt-in + global master
  switch "allow irreversible automation" (default off). Dry-run preview before applying.
- Remainder [OPEN-critical]: exact signatures `AddFocus`/`AddAttribute`/`SelectPerk`; and the
  behavior question "do companions get perks automatically in vanilla?" -> decompile `HeroDeveloper`.

### Domain 2 - Party support roles

- Read (verified): `MobileParty.EffectiveScout/EffectiveEngineer/EffectiveQuartermaster/EffectiveSurgeon`
  (getters, e.g. `get_EffectiveEngineer` [V-BIN]) + `MobileParty.GetRoleHolder(...)` [V-BIN].
  Role enum: `SkillEffect` in CampaignSystem [V-BIN]; members `PartyLeader`, `ArmyCommander` [V-BIN].
- Flow: Scout=Scouting, Quartermaster=Steward, Engineer=Engineering, Surgeon=Medicine ->
  suitability -> best hero -> setter.
- Reversibility: **high** -> default `Auto` acceptable.
- **RESOLVED (decompiled)** - Slice 2 unblocked:
  - Enum is **`TaleWorlds.CampaignSystem.PartyRole`**: None, Ruler, ClanLeader, Governor, ArmyCommander,
    PartyLeader, PartyOwner, **Surgeon, Engineer, Scout, Quartermaster**, PartyMember, Personal, Captain,
    **FirstMate, Navigator** (the last two ship with War Sails), NumberOfPartyRoles.
  - Setter is **`MobileParty.SetHeroPartyRole(Hero, PartyRole)`** (dispatches to `SetPartyScout`,
    `SetPartyQuartermaster`, `SetPartyEngineer`, `SetPartySurgeon`, `SetPartyFirstMate`, `SetPartyNavigator`;
    all other enum values are no-ops). Also available: `RemoveAllPartyRolesOfHero(Hero)`,
    `RemoveOnePartyRoleOfHero(Hero)`.
  - Read: `GetRoleHolder(PartyRole)` / `GetEffectiveRoleHolder(PartyRole)`.
  - **Cap:** each setter calls `CanAssignMoreRoleToHero`, which counts the hero's current roles against
    `Campaign.Current.Models.ClanMemberPartyRoleModel.MaximumPartyRoleAssignmentCount`. Over the cap,
    vanilla silently drops one of the hero's existing roles - so the advisor enforces the cap itself.
- **Automatic daily pass (T-0670):** only while the player leads the main party; candidates are main-party
  companions whose party-role automation is Auto. `PartyRolePlanner.Plan` decides per role: set by hand
  (ledger Manual, or a holder the automation did not put there) = left alone; the player still gains XP in
  the role's skill (`CharacterDevelopmentModel.CalculateLearningRate(Hero.CharacterAttributes, focus, skill value, skill)`
  of `Campaign.Current.Models`, `PlayerRoleXp.CanGainXp`) = kept for him, an automation-owned companion holder
  is released (`SetHeroPartyRole(null, role)`); otherwise best skill, then perk count (`PerkObject.All`,
  `perk.Skill`, `Hero.GetPerkValue`). The explicit "assign roles" command plans over everyone without the XP
  rule and records nothing in the ledger (its roles count as set by hand).
- **Ledger:** one string, SyncData key `CompanionManagementSuite_PartyRoleLedger` (`PartyRoleLedger.Serialize`),
  no saveable type. Empty on load = seeded once from the live holders that are Auto heroes; afterwards every
  pass reconciles it first (a role changed by hand turns Manual and is logged).
- **Proof log:** one line per role, only when its decision changed (`party-role <Role>: ...`, see `PartyRoleLogLine`).
- **Hero detail:** four per-role lines from `PartyRoleService.PreviewPlan()` (copy of the ledger, nothing stored)
  and one reason line for the shown hero from `PartyJobStatus.Evaluate`.
- Sergeant/formation captain: **battle-time** concept (Mission/Formation), not the same persistent
  campaign role -> separate anchor, later, low confidence.

### Domain 3 - Independent assignments

- **Governor**: `Town.Governor` (`get_Governor` [V-BIN]) read; set/remove via `ChangeGovernorAction`
  [V-BIN]. Reversible, but hero leaves party (travel time) -> default `Suggest`. Exact static
  method (`ApplyBy...`) [OPEN-light].
- **Caravan**: `CaravanPartyComponent` [V-BIN] + `CreateCaravanParty` [V-BIN]. Costs gold + binds
  hero -> default `Suggest`. Signature [OPEN-light].
- **Workshop**: **dropped from scope** (decision #3). Vanilla has no companion "manager" for
  workshops (owner = clan); no sensible assignment target -> excluded, no artificial mechanic.
- **Own party/army**: `MobilePartyHelper` [V-BIN] + `CreateNewClanMobileParty` [V-BIN]; army via
  army creation [A]. **Large blast radius** (AI party, economy, wages) -> latest slice, default `Suggest`.

### Domain 4 - Family members

- Same profile system: `Hero.Clan == Clan.PlayerClan && IsHero`. Equip + development like companions
  (development allowed for family). Governor/caravan likewise. Cheap once backbone exists.
  Wanderer-companion vs blood-family distinction -> open decision #8.

### Domain 5 - Lords/AI (IMPLEMENTED)

Decompiling corrected an assumption made during design: `EquipmentSelectionModel` is **not** a general
"lords get equipment" hook. It only covers life events - `GetEquipmentForHeroComeOfAge`,
`GetEquipmentForHeroReachesTeenAge`, `GetEquipmentForInitialChildrenGeneration`,
`GetEquipmentForDeliveredOffspring`, `GetEquipmentsForChangingRuler`,
`GetEquipmentForCompanionWhenTurningToLord`. The only vanilla consumer is
`NPCEquipmentsCampaignBehavior`, which reacts to `RulingClanChanged` alone.

The real weakness is inside `DefaultEquipmentSelectionModel.GetSuitableEquipmentSet`: it collects the
culture-appropriate lord templates and then calls **`GetRandomElement()`**. A lord's kit is therefore
unrelated to their skills - a hero with high Bow can be handed a lance and no bow. There is no vanilla
mechanism that ever improves a lord's gear as they grow.

Implemented as `RoleAwareEquipmentSelectionModel : DefaultEquipmentSelectionModel`:
- Keeps vanilla's candidate pool (same culture + `EquipmentCategories` filtering, including
  `IsFemaleTemplate`) and replaces only the random draw with a role-scored pick.
- Scoring is the engine-free `EquipmentSetScorer`: a set missing the role's defining weapon scores
  zero, so a mismatch never beats a real fit; ammunition, mount and sidearm add weight.
- Archetype comes from the same `CombatArchetypeAdvisor` used for companions - one brain, two anchors.
- Subclasses the vanilla model rather than the abstract base, so vanilla stays the fallback whenever
  the feature is off, the hero is the player, or nothing scores above zero. Registered via
  `campaignStarter.AddModel`.
- MCM toggle "Role-aware lord equipment", default on. It changes *fit*, not power level: lords draw
  from exactly the same templates as before.

Still not done: periodically re-equipping lords who already exist. That would need a new behavior and
has a far larger blast radius; the model only acts when the game itself generates equipment.

## 5. UI strategy

- (a) Overlay in inventory (own `GauntletLayer`, AutoTrader style) - no extra dep, proven in repo,
  but floating, not anchored to hero rows.
- (b) MCM - trivial for global toggles/defaults, unsuited for per-hero panel/badges.
- (c) Own Gauntlet screen (`GameStateScreen` + `ScreenBase` + `GauntletLayer.LoadMovie` + own .xml)
  [V-SRC] - full control (roster list + facet panel + suitability reasons + badges), prefab effort.
- (d) UIExtenderEx injection into vanilla party/inventory - inline badges on real rows, but dependency
  + version sensitivity.

**Recommendation (staggered, dependency- and blast-radius-minimal):**
1. Global settings/automation defaults -> **MCM**.
2. Main management surface (badges + assignment panel) -> **own Gauntlet screen (c)**, opened via
   hotkey/menu, reusing the green AutoTrader pattern.
3. Inventory-open auto-equip trigger -> patch-free listener + small overlay button (a).
4. Inline badges in vanilla party rows -> **later, optional, UIExtenderEx (d)** as isolated slice.

## 6. Vertical slices + phase plan

Principle: **vertical** (model -> engine -> persistence -> trigger -> UI per facet),
**reversible-first**, **irreversible-late + `Suggest`**.

- **Slice 0 - Backbone walking skeleton (first shippable):** `CompanionProfile` + `AutomationLevel`
  + persistence (SyncData round-trip) + minimal own screen listing companions with **CombatArchetype
  badge** (read-only suggestion). Pure data -> fully reversible. Immediate visible value.
- **Slice 1 - Auto-Equip (companions + family):** suitability->archetype + equip engine from party
  inventory, inventory-open trigger + button, respects locks/skill/BattleEquipment, returns displaced
  items. Reversible -> may `Auto`. (Player hero: armor-only opt-in, section 8e.)
- **Slice 2 - Party support roles:** Scout/Quartermaster/Engineer/Surgeon. Reversible -> `Auto`.
  *(Role setter decompiled; done.)*
- **Slice 3 - Auto-Development:** focus/attribute/perk. Irreversible -> late, default `Suggest`,
  `Auto` only with opt-in + master switch + dry-run.
- **Slice 4 - Independent assignments:** Governor (`ChangeGovernorAction`) first, then caravan,
  then own party/army. Default `Suggest`.
- **Slice 5 - Family complete + optional inline badges (UIExtenderEx).**
- **Slice 6 / Phase 2 - Lords equipment (`EquipmentSelectionModel` GameModel).** Default off in this design (the code ships `RoleAwareLordEquipment = true`, `src/Config/CompanionSuiteMcmSettings.cs:89`), largest
  blast radius last.

## 7. Open product decisions (with recommendation)

1. UIExtenderEx inline badges vs own screen only -> **own screen first, UIExtenderEx later opt-in**.
2. MCM as dependency for global settings -> **yes** (cheap, standard).
3. **Workshop semantics** - RESOLVED: **dropped from scope**. Vanilla has no companion "manager";
   owner = clan. No artificial mechanic; caravan/governor/own-party remain the real task targets.
4. Development auto default -> `Suggest` default, `Auto` only per-hero opt-in + global master switch (off).
5. Player-hero equip -> button + `Suggest` only, never silent `Auto` on own char.
6. Sergeant/formation captain -> battle-time system, separate anchor. **Defer**, own investigation.
7. Own party/army for companions -> latest slice, `Suggest` only.
8. Family definition -> all non-wanderer clan heroes = "family", wanderers = "companion"; same system,
   difference only in flags.

## 8. Critical [OPEN] - resolve with `ilspycmd` before the affected slice

1. **Role setter + role enum type name** (Slice 2 blocker):
   `ilspycmd -t TaleWorlds.CampaignSystem.Party.MobileParty`.
2. **HeroDeveloper signatures** (Slice 3):
   `-t TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper` - `AddFocus`/`AddAttribute`/
   `SelectPerk`/`GetPerkValue` params + whether companions get perks automatically in vanilla.
3. **EquipmentSelectionModel methods** (Phase 2): `-t ...EquipmentSelectionModel`.
4. **Static action methods** (light): `ChangeGovernorAction`, `ChangeOwnerOfWorkshopAction`,
   `CaravanPartyComponent.CreateCaravanParty`, `MobilePartyHelper.CreateNewClanMobileParty`.
5. **Equipment return/slot signatures** (Slice 1, light): `Equipment.AddEquipmentToSlotWithoutAgent`,
   `ItemRoster.AddToCounts`.

## 8b. Slice 1 (Auto-Equip) - verified APIs & plan

Verified via ilspycmd (v1.4.7; code builds against v1.4.8):

- **Equipment** (TaleWorlds.Core): indexer `this[EquipmentIndex]`, `GetEquipmentFromSlot(EquipmentIndex)`,
  `AddEquipmentToSlotWithoutAgent(EquipmentIndex, EquipmentElement)`, copy ctor `Equipment(Equipment)`.
  Target is `Hero.BattleEquipment`.
- **EquipmentIndex** (enum): weapon slots `Weapon0..Weapon3` (0-3) + `ExtraWeaponSlot`(4);
  armor `Head`(5) `Body`(6) `Leg`(7) `Gloves`(8) `Cape`(9); `Horse`(10) `HorseHarness`(11).
- **ItemObject** (Core): `Type` (ItemTypeEnum), `Effectiveness` (float, universal score),
  `Tier` (ItemTiers Tier1..Tier6), `Difficulty` (int), `RelevantSkill` (SkillObject),
  `ArmorComponent`/`HasArmorComponent`, `WeaponComponent`/`PrimaryWeapon.WeaponClass`, `HasHorseComponent`.
  Skill gate: `hero.GetSkillValue(item.RelevantSkill) >= item.Difficulty` (when RelevantSkill != null).
- **ItemTypeEnum**: HeadArmor/BodyArmor/ChestArmor/LegArmor/HandArmor/Cape/Horse/HorseHarness;
  OneHandedWeapon/TwoHandedWeapon/Polearm/Bow/Crossbow/Thrown/Shield/Arrows/Bolts.
- **WeaponClass** (enum): OneHandedSword/Axe/Mace, TwoHanded*, One/TwoHandedPolearm, Bow, Crossbow,
  ThrowingAxe/Knife/Javelin, Small/LargeShield, Arrow/Bolt, ...
- **ItemRoster** (TaleWorlds.CampaignSystem.Roster): `Count`, `GetElementCopyAtIndex(int) -> ItemRosterElement`
  (`{ EquipmentElement, Amount }`), `AddToCounts(EquipmentElement, +n)` to return items, `AddToCounts(item, -n)` to take.
- **Item locks**: `Campaign.Current.GetCampaignBehavior<IViewDataTracker>().GetInventoryLocks()`.

Slice 1 decomposition (reversible-first, testable core):

- **Slice 1a - Armor:** per armor slot (Head/Body/Leg/Gloves/Cape and Horse/HorseHarness for mounted
  archetypes) pick the best usable item from `MainParty.ItemRoster` by `Effectiveness` (Tier tiebreak),
  honoring skill gate + item locks; displaced items returned to the roster. Pure per-slot selection core
  is game-free and unit-tested; game-side applier maps items -> item views and writes `BattleEquipment`.
- **Slice 1b - Weapons:** role-driven weapon-class preferences per archetype, ammo pairing (bow+arrows,
  crossbow+bolts), shield/sidearm, filling `Weapon0..Weapon3`. More complex; built on 1a's applier.
- Trigger (both): apply on inventory-screen open (patch-free listener) + manual button; companions/family
  may run `Auto`; the player hero only gets the armor-only opt-in of section 8e.

## 8c. Slice 3 (Development) - design

Two related but distinct parts. Both touch irreversible state, so both default to Suggest.

### (a) Auto-Development - automation
Spend only *unspent* focus and attribute points along the archetype's target skills, and pick
perks at milestones. Never redistributes existing points. Applies to companions and family,
never to the player hero.

### (b) Perk Excellence - a deliberate rule change
Vanilla forces an either/or choice at every perk milestone. Taking both immediately (as the
"Take Both" mods do) is too strong; the point of the choice is specialization. Instead the
*unchosen* perk of a milestone is granted later, once the hero's skill has clearly outgrown
that milestone - a reward for mastery rather than a free double-dip.

**Rule: fixed skill offset.** The second perk of a milestone at skill level `M` unlocks once
the hero's skill reaches `M + offset`. Default offset **50**, configurable via MCM. Example
with the default: the milestone at 50 grants its second perk at 100, the one at 75 at 125.

**Excluded perks (configurable).** Some perks change how the campaign plays rather than just making
a hero stronger, so handing them out retroactively is not a neutral bonus. The rule therefore keeps
an exclusion list of perks it will never grant. The list is a *default*, not a fixed rule: every
entry can be removed in the settings, and other perks can be added.

Default entry:
- **`MedicineDoctorsOath`** (`DefaultPerks.Medicine.DoctorsOath`, Medicine tier 3) - "Your medicine
  skill partially applies to enemy casualties, increasing potential prisoners." It alters battle
  outcomes and prisoner counts, and its counterpart `Sledges` is a deliberate alternative choice.
  Verified via ilspycmd.

An excluded perk is still selectable normally at its milestone - the exclusion only stops the
*retroactive* grant. The log records skipped perks with the reason, so exclusions are visible.

Design notes:
- Applies to **the player hero and clan heroes** (companions, family). AI lords are deliberately
  excluded: doubling perks across every NPC lord is a campaign-wide balance change, not a
  companion-management feature. Revisit only as an explicit opt-in.
- Granting is **additive and idempotent**: a perk already held is skipped, so repeated passes
  cannot compound. It never removes or reassigns a chosen perk.
- Irreversible in a save (a granted perk cannot be taken back), so: default Suggest, an explicit
  master switch for irreversible automation, and a dry-run preview listing exactly which perks
  would be granted before anything is applied.
- The log records every grant with the milestone, the hero's skill and the offset that triggered it.

**Backlog (T-0646, adopted per standing approval): coexist with ProgressivePerks.** ProgressivePerks
stays a separate mod. Development automation detects it at runtime (module loaded plus its own
toggles; soft detection, no `DependedModules` entry). When ProgressivePerks grants both perks of a
pair for a hero, Perk Excellence plans and spends nothing on that pair. Not built yet; scheduled
after T-0637/T-0638.

[OPEN] before implementing: decompile `HeroDeveloper` for the exact perk API surface
(`SelectPerk`, `GetPerkValue`, milestone/perk enumeration per skill, and whether companions
receive perks automatically in vanilla), plus `AddFocus`/`AddAttribute` signatures.

## 8d. Diagnostics - Q2-P proof log (adopted per standing approval)

The log (`companion-suite.log`) exists to prove that each feature works, not to trace every step. Rule: log what proves a feature,
one line per real event, no repeats, no debug noise.

- **Switches.** Proof logging is the MCM option `VerboseLog`, default ON. `DebugTrace` is OFF by default and holds everything
  that is only debugging: per-candidate tables, rejected alternatives, inventory and skill dumps (`SuiteLog.Trace`).
- **Header (once per session).** Mod version, build commit, start time, log file name (no folder), the loaded module ids in load
  order, and one block with all MCM values (written once, when MCM first applies). No user name or path.
- **Decision line.** `tag who: decision [inputs] (before -> after)`, e.g. `equip Lyn: swap Weapon0 [Bow, eff 31, tier 4] (Old Bow -> Steel Bow)`.
  Tags: `equip`, `develop`, `party-role`, `governor`, `build`, `allowance`, `shopping`, `trip`, `muster`, `setup`, `clan-party`, `profiles`.
- **Pool purchase line.** `[pool] hero | path P in town, step S, slot old -> new | price p, resale r, net n | share balance b0 -> b1,
  purse g0 -> g1`. When a loadout preference decided the pick, the line ends with a `| preference ...` suffix.
- **Skip line.** `skip feature who: reason`. Written only when the reason for that (feature, hero) differs from the last one written
  (a return to an earlier reason is news again); the state resets when a campaign is initialised. A steady state therefore shows
  up only as `skipped=` counts. Reasons must be stable text (no counters or names that change daily) so they dedupe.
- **Counts and summaries.** Every feature counts Changed / Skipped / Failed. One `summary daily <feature>: changed=N skipped=N failed=N`
  line per feature is written on the daily tick (covering the day that just ended); `summary session ...` lines at session end.
- **UI lines.** `UI click: <surface> <button>`, `UI window: <surface> opened|closed`, `UI result: <surface> <action>: <result>`.
  Fast edit controls are not written per event: the clan-panel slider logs its net change when the panel closes; the Muster
  troop-row buttons are trace level and the stored plan is logged once on Done. The roster window and role editor click lines
  (`UI click: roster row <hero> -> role editor`, `UI window: role editor <hero> opened`, `UI click: role editor <hero> -> <choice>`, `UI result: hero <hero> equip now: N slot(s) changed`, `UI result: develop <hero> develop now: N change(s)`) come from the row hotfix
  branch, not from this slice.
- **Size.** The file is capped at 10 MB. At the cap it is moved to `<name>.prev` (replacing an older one) and a fresh file starts
  with the note `log rolled at the size cap; the earlier part is in <prev>`; if the move fails the note reads `log truncated at
  the size cap (could not move to <prev>)`. If the log cannot be reopened it retries on the next write, then falls back to `<name>.<n>.log`.
- **Privacy.** `SuiteLog.Error` sanitises messages and stack traces (`LogSanitizer`): the user-profile and Documents folders become
  `~`, and ` in <full path>:line N` frames are reduced to ` in <file name>:line N`.
- **Code.** Engine-free in `src/Diagnostics` (`ProofFormat`, `ProofCounters`, `SkipDedupe`, `RollingLogFile`, `LogSanitizer`),
  covered by `tests/CompanionSuite.Tests/ProofLogTests.cs`.

## 8e. Player armor auto-equip (T-0630, adopted per standing approval)

Option A of the ticket: the player's own character puts on better armor by itself, but only on request.
- **Switch:** MCM "Auto-equip armor for the player" (group "9. Your character"), default **off**. Every path checks
  it first (`PlayerArmorSettings.Enabled`); off = the player's gear is never changed by an automatic pass.
- **Slots:** Head, Body, Gloves, Leg, Cape only. Never weapons, horse or harness. Source: `MobileParty.MainParty.ItemRoster`
  only, never gold, displaced armor goes back into that roster. Vanilla inventory locks are never taken.
  Path: `EquipApplier.EquipHero(..., playerArmor)` (armor-only mode), driven by `AutoEquipService`.
- **Never a downgrade:** a piece replaces the worn one only if strictly better (effectiveness, then tier; no id
  tie-break; same item only as a better modifier) - `PlayerArmorRules.IsUpgrade`.
- **Hand lock per slot** (`PlayerArmorLocks`, engine-free): the mod remembers per slot what it last put there
  (item id + modifier id). If the slot holds something else at the next pass, the player changed it: the slot is
  locked until it is empty again or released (slice b, Alt+A: `CompanionSuiteBehavior.ReleasePlayerArmorLock(slot)` /
  `ReleaseAllPlayerArmorLocks()`). A slot the mod never touched is free. Vanilla Reset/Cancel of the inventory
  restores the pre-open equipment, so the memory is restored with it (`RollBackPlayerArmorPass`).
- **Triggers:** inventory open, the daily round and the session-start round (same passes as the companions).
- **Order:** the player's armor pass runs first in every pass (inventory, daily, session start, "equip all"), so a better
  piece the player bought or looted is theirs before an Auto companion takes it from the same inventory (rig 20261216-161929-2ad5
  showed a companion taking it first; adopted per standing approval).
- **Save:** one additive string key `CompanionManagementSuite_PlayerArmorLocks` in the behavior's `SyncData`
  (`Slot,L|R,itemId,modifierId;...`, ids percent-escaped). No new saveable class, no new SaveableField id, no
  SaveDefiner change. A save without the key loads as "no locks, nothing remembered".
- **Proof log:** `equip <player>: swap <Slot> [player, <inventory|daily|session-start>] (old -> new)`; skips
  `skip equip <player> <Slot>: <reason>` with reason `locked: changed by hand`, `item locked in inventory`,
  `nothing better`; with the switch off one `skip equip <player>: switch off` (deduped, once until the reason changes).
- **Status text** ("Your character" detail and tile): follows the switch (`CMS_Roster_PlayerStatusArmorOff/On`).
- **Manual equip (slice b):** `AutoEquipService.EquipNow(player)` / `EquipAllNow` never run the full companion equip on the
  player: switch on = armor-only path with the hand locks (trigger "manual"), switch off = skipped with the "switch off" skip
  line (`PlayerArmorRules.ManualPath`).
- **Alt+A "Your character" view:** one line with the switch state (On/Off, "change it in the mod options"; no toggle here);
  with the switch on a list of the five armor slots (slot, worn piece, "auto" or "locked (changed by hand)"), a Release button
  per locked slot (`PlayerArmorRelease<Slot>`) and "Release all" (`PlayerArmorReleaseAllButton`) while any slot is locked.
  Clicks log `UI click: player detail release <Slot>` and `UI result: ... locked Body -> none locked`. The tile tooltip shows
  only "Armor auto-equip: on/off" (`CMS_Roster_PlayerTileArmorOn/Off`). Rig scenario `companion.player-armor`.

## 9. Risks & compatibility

- **Irreversible point allocation (development/perks):** default `Suggest`, explicit confirm, dry-run
  preview, never redistribute, optional "reserve N points" setting, master switch (off).
- **Save compatibility:** additive POCO + `Version` field; null guards; unique container id; enums as int.
  Uninstall removes only our behavior.
- **Harmony vs events:** events preferred (`IGameStateManagerListener`, `CampaignEvents`, `ScreenManager`).
  Harmony only where no event exists, isolated + individually toggleable.
- **Mod conflicts:** other companion/governor/equip mods. Per-facet opt-in; detect known conflict
  modules and warn/auto-disable overlapping facet; Governor default `Suggest`.
- **Performance:** cache suitability per hero, invalidate on skill/level events; compute on trigger,
  not per tick. Domain 5: cache scoring + culture pools.
