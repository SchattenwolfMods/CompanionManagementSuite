# Companion Management Suite

A gameplay mod for **Mount & Blade II: Bannerlord** (v1.5.7, War Sails compatible) that takes the
micromanagement out of running a clan: put the right companion on the right job, and let the ones you
have chosen keep themselves equipped.

Built as its own module on vanilla anchors - no forked code, and no Harmony patching where an event or
game model will do.

## What it does

**Combat roles.** Every clan hero gets a role (infantry, archer, crossbow, cavalry, horse archer,
skirmisher, mounted skirmisher), suggested from their skills and overridable by you. The role drives
everything else. The foot skirmisher carries the infantry kit plus one or two thrown stacks (never a bow or
crossbow); the mounted skirmisher rides, carries one or two thrown stacks and a one-handed weapon.

**Auto-equip.** Fills a hero's battle equipment with the best usable gear from the party inventory,
following their role. Respects item locks and skill requirements, returns whatever it displaces, and
only swaps when the inventory genuinely holds something better. Runs when you open the inventory, or
on demand.

**Loadout preferences.** In a companion's detail view you can set melee style (one-handed with shield or
two-handed), polearm (yes or no) and armor weight (light, medium or heavy); each stays on Auto until you change it,
acts at the next equip or town visit, and may sell the piece it replaces. Whatever triggers an automatic swap, a
replaced piece worth more than its replacement is never sold: it goes to (or stays in) your inventory, and selling it
is your call.

**Party roles.** Assigns scout, quartermaster, engineer and surgeon to whoever is actually best at
them, respecting the game's per-hero role cap - including the War Sails first mate and navigator,
which share that cap.

**Development.** Spends unspent focus and attribute points along the role's priorities, and grants
perks that are due. Never redistributes what was already spent, and never touches your own hero.

**Perk excellence.** Vanilla makes you give up one perk at every milestone. This grants the one you
passed over once your skill has clearly outgrown that milestone (default: 50 points past it), so
specialising is rewarded instead of the choice standing forever. Individual perks can be excluded;
Doctor's Oath is excluded by default because it changes how battles resolve.

**Governors.** Proposes governors by what a settlement actually needs - loyalty help when loyalty is
low, engineering while it is still being built out - and weighs culture heavily, because a matching
governor swings settlement loyalty by a full point per day. Party-role holders are left where they are.

**Autonomous building.** When one of your settlements has nothing queued, it starts the next sensible
project and tells you what and why. A queue you filled yourself is never touched.

**Clan parties.** Suggests companions who could lead a party of their own while slots are free. Never
creates one on its own - that costs gold now and wages forever.

**Muster plan.** Each party leader of your clan can have a troop plan (Muster window). By default you set the
composition: a culture and shares for infantry, ranged, cavalry and horse archers. The mod picks the troop
lines and scales the numbers with the party size limit. "Per troop" instead takes a fixed count per troop type;
existing plans stay in that mode. The plan steers
the party: troop upgrades go only toward planned troops, volunteers are recruited only when they lead to the
plan (paid from the party's own gold), and a party that still lacks planned troops and has recruited nobody
for a while travels to a town of the plan's culture to recruit (MCM, default 7 days). Optionally (off by
default, MCM) a full party releases troops that lead to no planned troop, lowest tier first, at most a few per
week. Tavern mercenaries stay vanilla; the release is what catches unwanted ones.

**Lord equipment.** Vanilla picks an AI lord's gear at random from the culture templates, so their kit
often has nothing to do with their skills. This picks the best-fitting set from the same templates -
changing fit, not power level.

## Requirements

- Mount & Blade II: Bannerlord v1.5.7
- [Mod Configuration Menu (MCM)](https://www.nexusmods.com/mountandblade2bannerlord/mods/612) - optional,
  for the settings screen
- [UIExtenderEx](https://www.nexusmods.com/mountandblade2bannerlord/mods/2102) - optional, for role
  badges in the clan screen

## Usage

Press **Alt+A** on the campaign map to open the roster. Everything is reachable from there. Settings
live under *Companion Management Suite* in MCM.

Anything that cannot be undone in a save - spending points, granting perks, raising a party - is either
off by default or asks first.

## Diagnostics

A detailed session log is written to
`Documents\Mount and Blade II Bannerlord\CompanionManagementSuite\companion-suite.log`, recording every
decision and every item that moves, with the reasoning behind it. The previous session is kept as
`.prev.log`.

## Building

Old-style MSBuild project targeting .NET Framework 4.8, x64.

```
MSBuild.exe src\CompanionSuite.csproj /p:Configuration=Debug /p:Platform=x64
```

`Directory.Build.props` auto-detects a Steam Bannerlord install. If it cannot find yours, copy
`paths.props.user.template` to `paths.props.user` and set `BannerlordPath`. A post-build step deploys
the module into your game folder.

The domain logic is engine-free and unit-tested without a game install:

```
dotnet test tests\CompanionSuite.Tests\CompanionSuite.Tests.csproj
```

See [SPEC.md](SPEC.md) for the architecture and the verified vanilla API anchors behind each feature.

## License

[MIT](LICENSE). No code from other mods is included - the suite is built entirely on vanilla APIs.
