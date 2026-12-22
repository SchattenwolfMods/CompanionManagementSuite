using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using CompanionSuite.Allowance;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TwoDimText = TaleWorlds.TwoDimension.Text;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC12 (programmatic part) and the plan persistence of slice M1: the per-leader Muster window.
    /// Without a screenshot the window is proven by widget lookup (MusterContainer, TroopScroll, one
    /// TroopList child per row), by the layout geometry (muster.geometry.*: every content element inside the popup
    /// content, no overlaps, also with every optional row shown) and by driving the VM the way the bound commands do. Nothing is saved
    /// to disk except the presets file, which is backed up first and put back in the finally.
    /// The composition shares checks (shares.*) are in MusterWindowScenario.Shares.cs.
    /// </summary>
    public sealed partial class MusterWindowScenario : IScenario
    {
        private const int ScreenWaitTicks = 60;
        private const int CloseWaitTicks = 20;
        private const int GeometrySettleTicks = 3;
        private const float GeometryTolerance = 1f;
        private const float ScaleEpsilon = 0.01f;
        private const float TextPadding = 0.5f;
        private const float TextLinePadding = 5f;
        private const string PresetName = "CmsRigPreset";

        /// <summary>Content elements of the popup as (check suffix, widget Id), each laid out inside MusterContent.</summary>
        private static readonly string[][] GeometryElements =
        {
            new[] { "subtitle", "MusterSubtitle" },
            new[] { "allowance-row", "MusterAllowanceBlock" },
            new[] { "combat-role-row", "MusterArchetypeSelector" },
            new[] { "development-row", "MusterDevelopmentSelector" },
            new[] { "autonomous-toggle", "MusterAutonomousToggle" },
            new[] { "global-switch-hint", "MusterGlobalSwitchHint" },
            new[] { "troop-culture-row", "MusterCultureRow" },
            new[] { "mode-switch", "MusterModeSwitch" },
            new[] { "troop-table", "TroopScroll" },
            new[] { "shares-panel", "MusterSharesPanel" },
            new[] { "composition-header", "MusterCompositionHeader" },
            new[] { "composition-legend", "MusterCompositionLegend" },
            new[] { "composition-bars", "MusterCompositionBars" },
            new[] { "presets-save-button", "MusterSavePresetButton" },
            new[] { "buttons", "MusterFooter" },
        };

        /// <summary>Rows whose visibility depends on settings or the leader; shown on purpose for the worst-case pass.</summary>
        private static readonly string[] OptionalRowIds = { "MusterAllowanceBlock", "MusterSetupRow", "MusterAutonomousToggle", "MusterGlobalSwitchHint" };
        /// <summary>Elements that sit outside the body ListPanel (title area and footer); checked against MusterContent, the rest against MusterBody.</summary>
        private static readonly string[] ContentAreaElements = { "subtitle", "buttons" };
        private static readonly string[] MainCultures = { "empire", "sturgia", "aserai", "vlandia", "battania", "khuzait" };

        public string Id => "companion.muster-window";

        internal sealed class Opened
        {
            public MusterGauntletScreen Screen;
            public MusterVM Vm;
            public Widget Root;
        }

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            MusterService service = SuiteServices.MusterService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            AllowanceBehavior behavior = Campaign.Current.GetCampaignBehavior<AllowanceBehavior>();
            bool wired = service != null && parties != null && behavior != null && SuiteServices.AllowanceService != null;
            ctx.Check("setup.muster-services", wired,
                "MusterService, ClanPartyService, AllowanceService and AllowanceBehavior available", wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            // tree: culture troop trees (no party needed).
            string leaderCulture = null;
            {
                var counts = new List<string>();
                var missing = new List<string>();
                foreach (string culture in MainCultures)
                {
                    int roots = service.Tree.GetRoots(culture).Count;
                    int lines = TroopLines.Collect(service.Tree, culture).Count;
                    counts.Add(culture + "=" + roots + "/" + lines);
                    if (roots == 0 || lines == 0)
                    {
                        missing.Add(culture);
                    }
                }

                ctx.Log("troop tree (roots/troops per culture): " + string.Join(", ", counts)
                    + "; all cultures with a tree: " + string.Join(",", service.CultureIds));
                ctx.Check("tree.main-cultures", missing.Count == 0,
                    "every vanilla main culture has roots and troops",
                    missing.Count == 0 ? string.Join(", ", counts) : "missing: " + string.Join(",", missing));
            }

            Hero leader = CompanionFixture.Hire(ctx, "U");
            Hero companion = CompanionFixture.Hire(ctx, "V");
            bool joined = CompanionFixture.CheckJoined(ctx, leader, "U") & CompanionFixture.CheckJoined(ctx, companion, "V");
            if (!joined)
            {
                yield break;
            }

            // Back up the presets file before anything can touch it; the finally puts it back.
            string presetsPath = PresetsPath(service);
            bool presetsExisted = presetsPath != null && File.Exists(presetsPath);
            byte[] presetsBackup = presetsExisted ? File.ReadAllBytes(presetsPath) : null;
            ctx.Check("setup.presets-path", presetsPath != null, "presets file path resolvable", presetsPath ?? "null");
            if (presetsPath == null)
            {
                yield break;
            }

            bool created = parties.CreatePartyFor(leader);
            ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
            if (!created)
            {
                yield break;
            }

            try
            {
                yield return ScenarioStep.Ticks(1);

                bool eligible = HeroEligibility.IsOwnPartyLeader(leader);
                MobileParty party = leader.PartyBelongedTo;
                ctx.Check("setup.eligible", eligible && party != null && party != MobileParty.MainParty,
                    "leader is an own-party leader", eligible.ToString());
                if (!eligible || party == null || party == MobileParty.MainParty)
                {
                    yield break;
                }

                if (File.Exists(presetsPath))
                {
                    File.Delete(presetsPath);
                }

                behavior.RemovePlan(leader);
                leaderCulture = service.DefaultCultureId(leader);
                IReadOnlyList<TroopNode> lines = TroopLines.Collect(service.Tree, leaderCulture);
                bool treeOk = lines.Count >= 2 && lines.All(n => n.Tier >= 1) && lines.Max(n => n.Tier) >= 2
                    && lines.Select(n => n.TroopClass).Distinct().Count() >= 1;
                ctx.Check("tree.leader-culture", treeOk,
                    "leader culture yields >= 2 troops, tiers >= 1 with a tier >= 2, each with a class",
                    leaderCulture + ": " + lines.Count + " troop(s), tiers " + string.Join(",", lines.Select(n => n.Tier.ToString()).Distinct())
                    + ", classes " + string.Join(",", lines.Select(n => n.TroopClass.ToString()).Distinct()));
                if (!treeOk)
                {
                    yield break;
                }

                // Seed the party with known troops so PartyCount has something to compare against.
                CharacterObject seedA = MBObjectManager.Instance.GetObject<CharacterObject>(lines[0].Id);
                CharacterObject seedB = MBObjectManager.Instance.GetObject<CharacterObject>(lines[1].Id);
                // 150 = a three-digit party count in the first row, so the bar text ("150 / 9999") is checked at its realistic worst case.
                party.MemberRoster.AddToCounts(seedA, 150);
                party.MemberRoster.AddToCounts(seedB, 3);
                int expectedA = RosterCount(party, lines[0].Id);
                int expectedB = RosterCount(party, lines[1].Id);

                // d3: the leader has no allowance account and opening the window must not create one.
                AllowanceAccount existing;
                bool accountBefore = SuiteServices.AllowanceService.TryGetAccount(leader, out existing);
                if (accountBefore)
                {
                    ctx.Check("setup.no-account", false, "leader starts without an allowance account", "account exists");
                    yield break;
                }

                // open
                var win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                bool up = win.Vm != null && win.Root != null;
                ctx.Check("open.screen", up, "MusterGauntletScreen on top with data source and widget root",
                    up ? "ok" : "not up after " + ScreenWaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                if (!up)
                {
                    yield break;
                }

                Widget container = win.Root.FindChild("MusterContainer", true);
                Widget scroll = win.Root.FindChild("TroopScroll", true);
                ctx.Check("open.widgets", container != null && scroll != null,
                    "MusterContainer and TroopScroll exist in the live widget tree",
                    (container == null ? "MusterContainer missing" : "MusterContainer found") + "; " + (scroll == null ? "TroopScroll missing" : "TroopScroll found"));

                AllowanceAccount afterOpen;
                bool accountAfter = SuiteServices.AllowanceService.TryGetAccount(leader, out afterOpen);
                ctx.Check("d3.no-account-on-open", !accountAfter && win.Vm.HasNoAllowance,
                    "no allowance account created by opening the window; HasNoAllowance true",
                    accountAfter ? "account created" : "HasNoAllowance " + win.Vm.HasNoAllowance);

                // A leader without a plan opens in Shares; the M1 checks below are about the per-troop table.
                win.Vm.IsAdvancedMode = true;
                string startCulture = win.Vm.CurrentCultureId;
                int expectedRows = TroopLines.Collect(service.Tree, startCulture).Count;
                ctx.Check("open.rows", win.Vm.Rows.Count == expectedRows && expectedRows > 0 && win.Vm.HasRows && !win.Vm.HasNoRows
                    && startCulture == leaderCulture,
                    "Rows == troop count of " + leaderCulture + " (" + expectedRows + "), HasRows",
                    "culture " + startCulture + ", rows " + win.Vm.Rows.Count + ", HasRows " + win.Vm.HasRows);

                MusterTroopRowVM rowA = win.Vm.Rows.FirstOrDefault(r => r.TroopId == lines[0].Id);
                MusterTroopRowVM rowB = win.Vm.Rows.FirstOrDefault(r => r.TroopId == lines[1].Id);
                bool counts = rowA != null && rowB != null && rowA.PartyCount == expectedA && rowB.PartyCount == expectedB
                    && expectedA >= 150 && expectedB >= 3;
                ctx.Check("open.party-counts", counts,
                    "row PartyCount == roster count (" + lines[0].Id + " " + expectedA + ", " + lines[1].Id + " " + expectedB + ")",
                    "rowA " + (rowA == null ? "missing" : rowA.PartyCount.ToString()) + ", rowB " + (rowB == null ? "missing" : rowB.PartyCount.ToString()));

                // The TroopList widget gets one child per row (bound list), proving the table is built live.
                Widget list = win.Root.FindChild("TroopList", true);
                for (int tick = 0; tick < 20 && list != null && list.ChildCount != win.Vm.Rows.Count; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                ctx.Check("open.widget-rows", list != null && list.ChildCount == win.Vm.Rows.Count,
                    "TroopList widget child count == Rows count (" + win.Vm.Rows.Count + ")",
                    list == null ? "TroopList missing" : list.ChildCount.ToString());

                // T-0685: every content element lies inside the popup content and no two overlap, first as the leader
                // sees it, then with every optional row shown (the tallest layout the body has to hold).
                yield return ScenarioStep.Ticks(GeometrySettleTicks);
                CheckGeometry(ctx, win.Root, string.Empty);
                CheckRowGeometry(ctx, win.Root, false);
                CheckRightColumnFit(ctx, win.Root, string.Empty);
                foreach (ScenarioStep step in CheckGeometryAllRowsShown(ctx, win.Root, string.Empty))
                {
                    yield return step;
                }

                ctx.Check("presets.save-disabled-when-empty", !win.Vm.CanSavePreset && !win.Vm.HasPresets,
                    "no targets and no presets: CanSavePreset false, HasPresets false",
                    "CanSavePreset " + win.Vm.CanSavePreset + ", HasPresets " + win.Vm.HasPresets);

                // steppers on the first row.
                MusterTroopRowVM row = win.Vm.Rows[0];
                var seen = new List<int> { row.Target };
                row.ExecuteIncreaseTen();
                seen.Add(row.Target);
                row.ExecuteIncrease();
                seen.Add(row.Target);
                row.ExecuteDecrease();
                seen.Add(row.Target);
                bool bar = win.Vm.CompositionBars[(int)row.TroopClass].TargetPercent > 0;
                row.ExecuteDecreaseTen();
                seen.Add(row.Target);
                row.ExecuteDecreaseTen();
                seen.Add(row.Target);
                bool stepOk = seen.SequenceEqual(new[] { 0, 10, 11, 10, 0, 0 });
                ctx.Check("steppers.steps", stepOk, "targets 0 -> +10 10 -> +1 11 -> -1 10 -> -10 0 -> -10 stays 0 (clamp low)",
                    string.Join(" -> ", seen.Select(v => v.ToString())));

                row.SetTarget(9995);
                row.ExecuteIncreaseTen();
                int high = row.Target;
                row.ExecuteIncrease();
                ctx.Check("steppers.clamp-high", high == 9999 && row.Target == 9999, "9995 +10 clamps at 9999, +1 stays 9999",
                    "after +10 " + high + ", after +1 " + row.Target);

                // longest bar text and the bar shown: nothing may run past the row edge
                yield return ScenarioStep.Ticks(GeometrySettleTicks);
                CheckRowGeometry(ctx, win.Root, true);

                ctx.Check("steppers.composition-bar", bar,
                    "TargetPercent of the edited class (" + row.TroopClass + ") > 0 while its row has a target",
                    "bar read at target 10: " + bar);

                row.SetTarget(0);
                bool barCleared = win.Vm.CompositionBars[(int)row.TroopClass].TargetPercent == 0 && win.Vm.BuildPlan().IsEmpty;
                ctx.Check("steppers.composition-reset", barCleared, "target 0 empties the plan and the bar",
                    "TargetPercent " + win.Vm.CompositionBars[(int)row.TroopClass].TargetPercent + ", plan empty " + win.Vm.BuildPlan().IsEmpty);

                // cancel: edits are dropped, nothing stored.
                win.Vm.Rows[0].SetTarget(5);
                win.Vm.ExecuteCancel();
                bool closedByCancel = false;
                foreach (ScenarioStep step in WaitClosed(r => closedByCancel = r))
                {
                    yield return step;
                }

                MusterPlan stored;
                bool cancelStored = service.TryGetPlan(leader, out stored);
                ctx.Check("cancel.closes-and-stores-nothing", closedByCancel && !cancelStored,
                    "screen closed after ExecuteCancel and TryGetPlan == false",
                    "closed " + closedByCancel + ", plan stored " + cancelStored);

                // done: reopen, set targets, Done stores BuildPlan().
                win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("done.reopen", false, "window reopens", "not up");
                    yield break;
                }

                win.Vm.IsAdvancedMode = true;
                win.Vm.Rows[0].SetTarget(5);
                win.Vm.Rows[1].SetTarget(12);
                MusterPlan expected = win.Vm.BuildPlan();
                string expectedCulture = win.Vm.CurrentCultureId;
                win.Vm.ExecuteDone();
                bool closedByDone = false;
                foreach (ScenarioStep step in WaitClosed(r => closedByDone = r))
                {
                    yield return step;
                }

                MusterPlan saved;
                bool have = service.TryGetPlan(leader, out saved);
                bool same = have && SamePlan(expected, saved) && expected.Targets.Count == 2;
                ctx.Check("done.stores-plan", closedByDone && same,
                    "ExecuteDone closes and stores a plan equal to BuildPlan() (2 targets)",
                    "closed " + closedByDone + ", " + (have ? Describe(saved) : "no plan") + " vs expected " + Describe(expected));

                // persistence: the behavior's saved fields hold Version/CultureId/Targets; SetPlan sets Mode 0 and keeps Shares.
                int dVersion;
                string dCulture;
                string dTargets;
                int dMode;
                string dShares;
                bool haveData = behavior.TryGetPlanData(leader, out dVersion, out dCulture, out dTargets, out dMode, out dShares);
                bool dataOk = haveData && dVersion == MusterPlanData.CurrentVersion && dCulture == expectedCulture
                    && dTargets == MusterPlanCodec.EncodeTargets(expected) && dTargets.Length > 0;
                ctx.Check("persist.data-object", dataOk,
                    "saved plan fields have Version " + MusterPlanData.CurrentVersion + ", culture " + expectedCulture + " and the encoded targets",
                    !haveData ? "no data" : "Version " + dVersion + ", culture " + dCulture + ", targets '" + dTargets + "'");

                if (haveData)
                {
                    behavior.SetSharesPlan(leader, expectedCulture, new ClassShares(new[]
                    {
                        new KeyValuePair<TroopClass, int>(TroopClass.Infantry, 50),
                        new KeyValuePair<TroopClass, int>(TroopClass.Ranged, 50)
                    }), expected);
                    bool haveShares = behavior.TryGetPlanData(leader, out dVersion, out dCulture, out dTargets, out dMode, out dShares);
                    bool sharesStored = haveShares && dMode == 1 && dShares == "Infantry=50;Ranged=50"
                        && dTargets == MusterPlanCodec.EncodeTargets(expected);
                    var second = new MusterPlan(expectedCulture, new[] { new KeyValuePair<string, int>(lines[0].Id, 9) });
                    behavior.SetPlan(leader, second);
                    bool haveAfter = behavior.TryGetPlanData(leader, out dVersion, out dCulture, out dTargets, out dMode, out dShares);
                    bool keeps = sharesStored && haveAfter && dMode == 0 && dShares == "Infantry=50;Ranged=50"
                        && dTargets == MusterPlanCodec.EncodeTargets(second);
                    ctx.Check("persist.mode-shares-survive", keeps,
                        "SetSharesPlan stores Mode 1 with the snapshot; a following SetPlan updates Targets, sets Mode 0 and keeps Shares",
                        !haveAfter ? "no data" : "Mode " + dMode + ", Shares '" + dShares + "', Targets '" + dTargets + "'");
                }
                else
                {
                    ctx.Check("persist.mode-shares-survive", false, "saved plan fields available", "none");
                }

                // reopen: shows the stored targets (restore the plan Done stored first).
                service.SetPlan(leader, expected);
                win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("done.reopen-shows-targets", false, "window reopens", "not up");
                    yield break;
                }

                bool shows = win.Vm.CurrentCultureId == expectedCulture && SamePlan(expected, win.Vm.BuildPlan())
                    && win.Vm.Rows[0].Target == 5 && win.Vm.Rows[1].Target == 12;
                ctx.Check("done.reopen-shows-targets", shows, "reopened window shows the stored targets (5 and 12)",
                    "rows[0] " + win.Vm.Rows[0].Target + ", rows[1] " + win.Vm.Rows[1].Target);

                // W2a: Done without any edit is Cancel and keeps the stored plan byte for byte.
                string rawBefore = RawPlan(behavior, leader);
                win.Vm.ExecuteDone();
                bool closedUnchanged = false;
                foreach (ScenarioStep step in WaitClosed(r => closedUnchanged = r))
                {
                    yield return step;
                }

                string rawAfter = RawPlan(behavior, leader);
                ctx.Check("done.unchanged-keeps-plan", closedUnchanged && rawBefore != null && rawBefore == rawAfter,
                    "Done without an edit closes and leaves the stored plan unchanged",
                    "closed " + closedUnchanged + ", before " + (rawBefore ?? "null") + ", after " + (rawAfter ?? "null"));

                // W2b: an edit keeps stored targets of troops the tree does not know (same culture).
                const string unknownId = "cms_rig_unknown_troop";
                var withUnknown = new List<KeyValuePair<string, int>>(expected.Targets) { new KeyValuePair<string, int>(unknownId, 3) };
                service.SetPlan(leader, new MusterPlan(expectedCulture, withUnknown));
                win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("done.keeps-unknown-troops", false, "window reopens", "not up");
                    yield break;
                }

                string editedId = win.Vm.Rows[0].TroopId;
                win.Vm.Rows[0].SetTarget(6);
                win.Vm.ExecuteDone();
                bool closedEdited = false;
                foreach (ScenarioStep step in WaitClosed(r => closedEdited = r))
                {
                    yield return step;
                }

                string rawEdited = RawPlan(behavior, leader);
                ctx.Check("done.keeps-unknown-troops",
                    closedEdited && rawEdited != null && rawEdited.Contains(unknownId + "=3") && rawEdited.Contains(editedId + "=6"),
                    "after an edit the stored plan holds the new target and still the unknown troop " + unknownId,
                    "closed " + closedEdited + ", stored " + (rawEdited ?? "null"));

                service.SetPlan(leader, expected);
                win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("culture.next", false, "window reopens", "not up");
                    yield break;
                }

                // culture switch (edits made in the first culture must not leak into the second).
                if (service.CultureIds.Count >= 2)
                {
                    string before = win.Vm.CurrentCultureId;
                    win.Vm.ExecuteNextCulture();
                    string next = win.Vm.CurrentCultureId;
                    IReadOnlyList<TroopNode> nextLines = TroopLines.Collect(service.Tree, next);
                    var nextIds = new HashSet<string>(nextLines.Select(n => n.Id), StringComparer.Ordinal);
                    bool switched = next != before && win.Vm.Rows.Count == nextLines.Count && win.Vm.Rows.All(r => nextIds.Contains(r.TroopId))
                        && win.Vm.BuildPlan().CultureId == next;
                    ctx.Check("culture.next", switched, "ExecuteNextCulture changes CurrentCultureId and rows to that culture's troops",
                        before + " -> " + next + ", rows " + win.Vm.Rows.Count + " (expected " + nextLines.Count + ")");
                    win.Vm.ExecutePreviousCulture();
                    ctx.Check("culture.previous", win.Vm.CurrentCultureId == before && win.Vm.Rows[0].Target == 5,
                        "ExecutePreviousCulture returns to " + before + " and keeps the working targets",
                        win.Vm.CurrentCultureId + ", rows[0] target " + win.Vm.Rows[0].Target);
                }
                else
                {
                    ctx.Check("culture.next", false, ">= 2 cultures with a tree", service.CultureIds.Count.ToString());
                }

                // empty: all targets 0 + Done removes the plan.
                foreach (MusterTroopRowVM r in win.Vm.Rows)
                {
                    r.SetTarget(0);
                }

                win.Vm.ExecuteDone();
                bool closedByEmpty = false;
                foreach (ScenarioStep step in WaitClosed(r => closedByEmpty = r))
                {
                    yield return step;
                }

                MusterPlan afterEmpty;
                bool stillStored = service.TryGetPlan(leader, out afterEmpty);
                ctx.Check("empty.removes-plan", closedByEmpty && !stillStored,
                    "all targets 0 + Done removes the stored plan", "closed " + closedByEmpty + ", plan stored " + stillStored);

                // presets: round-trip through the real presets file; save-as is done through the service
                // (the VM command only opens a text inquiry, there is no seam for the name).
                var presetPlan = new MusterPlan(leaderCulture, new[]
                {
                    new KeyValuePair<string, int>(lines[0].Id, 4),
                    new KeyValuePair<string, int>(lines[1].Id, 2)
                });
                bool saved1 = service.SavePreset(PresetName, presetPlan);
                MusterPreset roundTrip = service.LoadPresets().FirstOrDefault(p => p.Name == new MusterPreset(PresetName, presetPlan).Name);
                bool fileHas = File.Exists(presetsPath) && File.ReadAllText(presetsPath).Contains(PresetName);
                ctx.Check("presets.file-roundtrip", saved1 && roundTrip != null && fileHas && SamePlan(presetPlan, roundTrip.Plan),
                    "SavePreset writes the file and LoadPresets returns the same plan",
                    "saved " + saved1 + ", file has name " + fileHas + ", loaded " + (roundTrip == null ? "none" : Describe(roundTrip.Plan)));

                // W3 needs a second preset of a culture that does not exist.
                const string ghostName = "CmsRigGhost";
                service.SavePreset(ghostName, new MusterPlan("cms_rig_no_such_culture", new[] { new KeyValuePair<string, int>(lines[0].Id, 3) }));

                win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("presets.load", false, "window reopens", "not up");
                    yield break;
                }

                bool listed = win.Vm.HasPresets && win.Vm.PresetNameText.StartsWith(new MusterPreset(PresetName, presetPlan).Name + " (", StringComparison.Ordinal);
                bool wasEmpty = win.Vm.BuildPlan().IsEmpty;
                win.Vm.ExecuteLoadPreset();
                bool loaded = listed && wasEmpty && SamePlan(presetPlan, win.Vm.BuildPlan()) && win.Vm.CanSavePreset;
                ctx.Check("presets.load", loaded,
                    "window lists the saved preset and ExecuteLoadPreset replaces the targets with it",
                    "HasPresets " + win.Vm.HasPresets + ", name '" + win.Vm.PresetNameText + "', plan " + Describe(win.Vm.BuildPlan()));

                string cultureBeforeGhost = win.Vm.CurrentCultureId;
                string planBeforeGhost = Describe(win.Vm.BuildPlan());
                win.Vm.ExecuteNextPreset();
                bool ghostSelected = win.Vm.PresetNameText.StartsWith(ghostName + " (", StringComparison.Ordinal);
                win.Vm.ExecuteLoadPreset();
                ctx.Check("presets.unknown-culture-keeps-culture",
                    ghostSelected && win.Vm.CurrentCultureId == cultureBeforeGhost && Describe(win.Vm.BuildPlan()) == planBeforeGhost,
                    "loading a preset of an unknown culture keeps the current culture and targets",
                    "ghost selected " + ghostSelected + ", culture " + cultureBeforeGhost + " -> " + win.Vm.CurrentCultureId
                    + ", plan " + planBeforeGhost + " -> " + Describe(win.Vm.BuildPlan()));
                service.DeletePreset(ghostName);

                bool deleted = service.DeletePreset(PresetName);
                bool gone = !service.LoadPresets().Any(p => p.Name == new MusterPreset(PresetName, presetPlan).Name);
                ctx.Check("presets.delete", deleted && gone, "DeletePreset removes the preset from the file",
                    "deleted " + deleted + ", gone " + gone);

                win.Vm.ExecuteCancel();
                foreach (ScenarioStep step in WaitClosed(r => { }))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in CheckShares(ctx, service, behavior, leader, companion, presetsPath))
                {
                    yield return step;
                }

                // The roster tile no longer carries a Muster button; eligibility (own-party leaders only) is still the service's rule.
                bool leaderEligible = service.IsEligible(leader);
                bool companionEligible = service.IsEligible(companion);
                ctx.Check("muster.eligible-leader-only", leaderEligible && !companionEligible,
                    "IsEligible true for the leader, false for a main-party companion",
                    "leader " + leaderEligible + ", companion " + companionEligible);
            }
            finally
            {
                for (int guard = 0; guard < 4 && Game.Current != null && Game.Current.GameStateManager.ActiveState is MusterState; guard++)
                {
                    Game.Current.GameStateManager.PopState(0);
                }

                behavior.RemovePlan(leader);
                if (presetsExisted)
                {
                    File.WriteAllBytes(presetsPath, presetsBackup);
                }
                else if (File.Exists(presetsPath))
                {
                    File.Delete(presetsPath);
                }

                if (File.Exists(presetsPath + ".tmp"))
                {
                    File.Delete(presetsPath + ".tmp");
                }

                MobileParty leaderParty = leader.PartyBelongedTo;
                if (leaderParty != null && leaderParty != MobileParty.MainParty)
                {
                    DestroyPartyAction.Apply(null, leaderParty);
                }
            }
        }

        internal static IEnumerable<ScenarioStep> OpenWindow(Hero leader, Opened result)
        {
            MusterGauntletScreen.Open(leader);
            for (int tick = 0; tick < ScreenWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                MusterGauntletScreen screen = ScreenManager.TopScreen as MusterGauntletScreen;
                if (screen == null)
                {
                    continue;
                }

                FieldInfo field = typeof(MusterGauntletScreen).GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
                MusterVM vm = field == null ? null : field.GetValue(screen) as MusterVM;
                Widget root = null;
                for (int i = 0; i < screen.Layers.Count; i++)
                {
                    GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                    if (layer != null && layer.UIContext != null && layer.UIContext.Root != null)
                    {
                        root = layer.UIContext.Root;
                        break;
                    }
                }

                if (vm != null && root != null && root.FindChild("MusterContainer", true) != null)
                {
                    result.Screen = screen;
                    result.Vm = vm;
                    result.Root = root;
                    yield break;
                }
            }
        }

        /// <summary>
        /// Reports muster.geometry.frame-on-screen and one muster.geometry.&lt;element&gt; per entry of
        /// <see cref="GeometryElements"/>: visible, with a size, inside MusterContent and overlapping no other element.
        /// </summary>
        private static void CheckGeometry(IScenarioContext ctx, Widget root, string suffix)
        {
            // The screen is the render size (the root's suggested size); root.Size is that value times the UI scale.
            var screen = new WidgetRect { Right = root.SuggestedWidth, Bottom = root.SuggestedHeight };
            Widget frame = root.FindChild("MusterFrame", true);
            Widget close = root.FindChild("MusterCloseButton", true);
            bool frameOk = frame != null && close != null && WidgetRect.Of(frame).Inside(screen) && WidgetRect.Of(close).Inside(screen);
            ctx.Check("muster.geometry.frame-on-screen" + suffix, frameOk,
                "popup frame (MusterFrame) and corner close button lie inside the screen " + screen,
                frame == null || close == null
                    ? "MusterFrame found " + (frame != null) + ", MusterCloseButton found " + (close != null)
                    : "frame " + WidgetRect.Of(frame) + ", close " + WidgetRect.Of(close));

            Widget content = root.FindChild("MusterContent", true);
            Widget body = root.FindChild("MusterBody", true);
            if (content == null || body == null)
            {
                ctx.Check("muster.geometry.content" + suffix, false, "MusterContent and MusterBody exist",
                    "MusterContent found " + (content != null) + ", MusterBody found " + (body != null));
                return;
            }

            WidgetRect contentArea = WidgetRect.Of(content);
            WidgetRect bodyArea = WidgetRect.Of(body);
            Dictionary<string, WidgetRect> shown = CollectShown(root);
            foreach (string[] element in GeometryElements)
            {
                string name = "muster.geometry." + element[0] + suffix;
                WidgetRect area = AreaOf(element[0], bodyArea, contentArea);
                string expected = element[1] + " has a size, lies inside " + AreaName(element[0]) + " " + area + " (tolerance " + GeometryTolerance + " px) and overlaps no other content element";
                Widget widget = root.FindChild(element[1], true);
                if (widget == null)
                {
                    ctx.Check(name, false, expected, element[1] + " missing");
                }
                else if (!shown.ContainsKey(element[0]))
                {
                    ctx.Check(name, true, expected, "hidden in this state; laid out in muster.geometry.all-rows-shown");
                }
                else
                {
                    string problem = GeometryProblem(element[0], shown, area);
                    ctx.Check(name, problem == null, expected, problem ?? "ok, " + shown[element[0]]);
                }
            }

            string overflow = AllowanceOverflow(root);
            ctx.Check("muster.geometry.allowance-content" + suffix, overflow == null,
                "the allowance content (MusterAllowanceContent) ends inside the fixed allowance block (tolerance " + GeometryTolerance + " px)",
                overflow ?? "ok or block hidden in this state");

            // The mode switch sits inside the culture row, so it is checked against the picker next to it.
            Widget picker = root.FindChild("MusterCulturePicker", true);
            Widget modes = root.FindChild("MusterModeSwitch", true);
            Widget cultureRow = root.FindChild("MusterCultureRow", true);
            bool apart = picker != null && modes != null && cultureRow != null
                && !WidgetRect.Of(picker).Overlaps(WidgetRect.Of(modes)) && WidgetRect.Of(modes).Inside(WidgetRect.Of(cultureRow));
            ctx.Check("muster.geometry.mode-switch-row" + suffix, apart,
                "MusterModeSwitch lies inside MusterCultureRow and does not overlap the culture picker",
                picker == null || modes == null ? "widget missing" : "picker " + WidgetRect.Of(picker) + ", switch " + WidgetRect.Of(modes));
        }

        /// <summary>
        /// Row-level layout, independent of resolution and language (only relative rects and measured text sizes):
        /// muster.geometry.row-name-fit (every name wraps to at most two lines, no word wider than the cell, not shrunk by the engine,
        /// estimated text height inside its row and, for the first row, the list clip; measured at scroll position 0 only),
        /// row-stepper-label-fit (the -10 / +10 labels fit their buttons on one line), row-stepper-gaps (number column to -10 and
        /// between the buttons at least the button brush sprite extend, read from the brush), row-bar-state (bar hidden without a
        /// target, bar text fits and starts at the same x with and without a target), row-column-text-fit (column headers and the
        /// class cells fit their column), row-opens-at-scroll-0 and row-right-edge (nothing past the right edge of its row or of the
        /// list clip). Call with the first row's target at 0 and again with <paramref name="maxTargetOnly"/> while it holds the
        /// longest bar text (first row: three-digit party count, target 9999).
        /// </summary>
        private static void CheckRowGeometry(IScenarioContext ctx, Widget root, bool maxTargetOnly)
        {
            Widget list = root.FindChild("TroopList", true);
            Widget clip = root.FindChild("ClipRect", true);
            var rows = new List<Widget>();
            for (int i = 0; list != null && i < list.ChildCount; i++)
            {
                rows.Add(list.GetChild(i));
            }

            if (list == null || clip == null || rows.Count == 0)
            {
                ctx.Check("muster.geometry.row-right-edge", false, "TroopList with rows and ClipRect exist",
                    "TroopList found " + (list != null) + ", ClipRect found " + (clip != null) + ", rows " + rows.Count);
                return;
            }

            WidgetRect clipRect = WidgetRect.Of(clip);
            var edge = new List<string>();
            var bar = new List<string>();
            var names = new List<string>();
            var labels = new List<string>();
            var gaps = new List<string>();
            var columns = new List<string>();
            var barTextLeft = new float[2];
            float requiredGap = 0f;
            int twoLine = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                Widget row = rows[i];
                string tag = "row " + i + ": ";
                WidgetRect rowRect = WidgetRect.Of(row);
                if (rowRect.Right > clipRect.Right + GeometryTolerance)
                {
                    edge.Add(tag + "row " + rowRect + " past list clip " + clipRect);
                }

                foreach (Widget child in row.GetAllChildrenOfTypeRecursive<Widget>(w => w.IsRecursivelyVisible()))
                {
                    WidgetRect rect = WidgetRect.Of(child);
                    if (rect.Right > rowRect.Right + GeometryTolerance)
                    {
                        edge.Add(tag + (string.IsNullOrEmpty(child.Id) ? child.GetType().Name : child.Id) + " " + rect + " past row right edge " + rowRect.Right.ToString("0.#", CultureInfo.InvariantCulture));
                    }
                }

                Widget barWidget = row.FindChild("RowBar", true);
                TextWidget barText = row.FindChild("RowBarText", true) as TextWidget;
                string barFit = barText == null ? "RowBarText missing" : TextMeasureProblem(barText);
                if (barFit != null)
                {
                    bar.Add(tag + "bar text: " + barFit);
                }

                if (i < 2 && barText != null)
                {
                    barTextLeft[i] = WidgetRect.Of(barText).Left;
                }

                if (i == 0 && maxTargetOnly)
                {
                    TextWidget partyText = row.FindChild("RowParty", true) as TextWidget;
                    if (partyText == null || partyText.Text == null || partyText.Text.Length < 3)
                    {
                        bar.Add(tag + "in-party count is not three-digit (" + (partyText == null ? "RowParty missing" : "\"" + partyText.Text + "\"") + "), the worst-case bar text is not covered");
                    }
                }

                if (barWidget != null && barWidget.IsRecursivelyVisible() != (i == 0 && maxTargetOnly))
                {
                    bar.Add(tag + "bar visible " + barWidget.IsRecursivelyVisible() + (i == 0 && maxTargetOnly ? " but the row has a target" : " but the row has no target"));
                }
                else if (barWidget == null)
                {
                    bar.Add(tag + "RowBar missing");
                }

                if (maxTargetOnly)
                {
                    continue;
                }

                TextWidget name = row.FindChild("RowName", true) as TextWidget;
                TextMeasure nameMeasure = new TextMeasure();
                string nameProblem = name == null ? "RowName missing" : TryMeasure(name, out nameMeasure) ?? FitProblem(name, 2);
                if (nameProblem != null)
                {
                    names.Add(tag + nameProblem);
                }
                else
                {
                    if (nameMeasure.Lines >= 2)
                    {
                        twoLine++;
                    }

                    // The cell is centred vertically in the row; the text height is lines * line height (Text.LineHeight).
                    float nameHeight = nameMeasure.Lines * nameMeasure.LineHeight;
                    WidgetRect nameRect = WidgetRect.Of(name);
                    float top = nameRect.Top + (nameRect.Bottom - nameRect.Top - nameHeight) / 2f;
                    float bottom = top + nameHeight;
                    if (top < rowRect.Top - GeometryTolerance || bottom > rowRect.Bottom + GeometryTolerance)
                    {
                        names.Add(tag + nameMeasure.Lines + " line(s), text y " + top.ToString("0.#", CultureInfo.InvariantCulture) + ".." + bottom.ToString("0.#", CultureInfo.InvariantCulture) + " outside row " + rowRect);
                    }

                    if (i == 0 && top < clipRect.Top - GeometryTolerance)
                    {
                        names.Add(tag + "first row name text starts at y " + top.ToString("0.#", CultureInfo.InvariantCulture) + " above the list clip top " + clipRect.Top.ToString("0.#", CultureInfo.InvariantCulture));
                    }
                }

                TextWidget classText = row.FindChild("RowClass", true) as TextWidget;
                string classProblem = classText == null ? "RowClass missing" : FitProblem(classText, 2);
                if (classProblem != null)
                {
                    columns.Add(tag + "class cell: " + classProblem);
                }

                foreach (string id in new[] { "RowDecreaseTenLabel", "RowIncreaseTenLabel" })
                {
                    TextWidget label = row.FindChild(id, true) as TextWidget;
                    string problem = label == null ? id + " missing" : TextMeasureProblem(label);
                    if (problem != null)
                    {
                        labels.Add(tag + id + ": " + problem);
                    }
                }

                Widget party = row.FindChild("RowParty", true);
                Widget[] chain = { party, row.FindChild("RowDecreaseTen", true), row.FindChild("RowDecrease", true), row.FindChild("RowIncrease", true), row.FindChild("RowIncreaseTen", true) };
                if (chain.Any(w => w == null))
                {
                    gaps.Add(tag + "a stepper element is missing");
                }
                else
                {
                    for (int k = 0; k < chain.Length - 1; k++)
                    {
                        string leftProblem;
                        string rightProblem;
                        float required = Math.Max(SpriteExtentPx(chain[k], false, out leftProblem), SpriteExtentPx(chain[k + 1], true, out rightProblem));
                        string extendProblem = leftProblem ?? rightProblem;
                        if (extendProblem != null)
                        {
                            gaps.Add(tag + chain[k].Id + " -> " + chain[k + 1].Id + ": " + extendProblem);
                            continue;
                        }

                        requiredGap = Math.Max(requiredGap, required);
                        float gap = WidgetRect.Of(chain[k + 1]).Left - WidgetRect.Of(chain[k]).Right;
                        if (gap < required - 0.5f)
                        {
                            gaps.Add(tag + chain[k].Id + " -> " + chain[k + 1].Id + " gap " + gap.ToString("0.#", CultureInfo.InvariantCulture)
                                + " px < sprite extent " + required.ToString("0.#", CultureInfo.InvariantCulture) + " px");
                        }
                    }
                }
            }

            if (maxTargetOnly && rows.Count >= 2 && Math.Abs(barTextLeft[0] - barTextLeft[1]) > GeometryTolerance)
            {
                bar.Add("bar text starts at x " + barTextLeft[0].ToString("0.#", CultureInfo.InvariantCulture) + " with a target but at x "
                    + barTextLeft[1].ToString("0.#", CultureInfo.InvariantCulture) + " without one");
            }

            ctx.Check("muster.geometry.row-right-edge" + (maxTargetOnly ? "-max-target" : string.Empty), edge.Count == 0,
                "every visible element of every troop row ends at or before the row's right edge and the row inside the list clip (tolerance " + GeometryTolerance + " px)"
                + (maxTargetOnly ? ", with the first row at target 9999" : string.Empty),
                edge.Count == 0 ? "ok, " + rows.Count + " rows" : string.Join("; ", edge.Take(6).ToArray()));
            ctx.Check("muster.geometry.row-bar-state" + (maxTargetOnly ? "-max-target" : string.Empty), bar.Count == 0,
                maxTargetOnly ? "first row at party count >= 100 and target 9999: bar shown, its text on one line within its widget (not shrunk), starting at the same x as in a row without a target"
                    : "rows without a target: bar hidden (no empty frame) and the dash text on one line within its widget",
                bar.Count == 0 ? "ok" : string.Join("; ", bar.Take(6).ToArray()));
            if (maxTargetOnly)
            {
                return;
            }

            // Rows are laid out at scroll 0 here: this proves the names fit when the list is not scrolled, not the scrolled states.
            ctx.Check("muster.geometry.row-name-fit", names.Count == 0,
                "every troop name wraps to at most 2 lines, has no word wider than its cell, is not shrunk by the engine, and its estimated text height (lines * line height) lies inside its row; the first row's text does not start above the list clip (scroll 0 only)",
                names.Count == 0 ? "ok, " + rows.Count + " rows, " + twoLine + " with two lines" : string.Join("; ", names.Take(6).ToArray()));
            ctx.Check("muster.geometry.row-stepper-label-fit", labels.Count == 0,
                "the -10 and +10 labels render on one line and fit their button label area",
                labels.Count == 0 ? "ok" : string.Join("; ", labels.Take(6).ToArray()));
            ctx.Check("muster.geometry.row-stepper-gaps", gaps.Count == 0,
                "gap between the in-party column and -10, -10 and -, - and +, + and +10 is at least the sprite extend of the button brush (ExtendLeft/ExtendRight of its layers, read from the brush, in screen px)",
                gaps.Count == 0 ? "ok, required " + requiredGap.ToString("0.#", CultureInfo.InvariantCulture) + " px" : string.Join("; ", gaps.Take(6).ToArray()));

            foreach (string id in new[] { "HeaderTier", "HeaderParty", "HeaderClass" })
            {
                TextWidget header = root.FindChild(id, true) as TextWidget;
                string problem = header == null ? id + " missing" : FitProblem(header, 1);
                if (problem != null)
                {
                    columns.Add(id + ": " + problem);
                }
            }

            ctx.Check("muster.geometry.row-column-text-fit", columns.Count == 0,
                "the Tier, In party and Class column headers fit their column on one line and every class cell fits on at most 2 lines (no word wider than the cell, not shrunk)",
                columns.Count == 0 ? "ok" : string.Join("; ", columns.Take(6).ToArray()));

            float scrolled = WidgetRect.Of(rows[0]).Top - clipRect.Top;
            ctx.Check("muster.geometry.row-opens-at-scroll-0", Math.Abs(scrolled) <= GeometryTolerance,
                "right after opening, the first troop row starts at the top of the list clip (list not scrolled)",
                "first row top - clip top = " + scrolled.ToString("0.#", CultureInfo.InvariantCulture) + " px");
        }

        /// <summary>
        /// Reports muster.geometry.right-column-fit (measured text, so EN and DE): the composition legend (both entries on one line,
        /// end inside the column), the presets selector and every composition row (bars and percent texts) lie inside MusterRightColumn.
        /// </summary>
        private static void CheckRightColumnFit(IScenarioContext ctx, Widget root, string suffix)
        {
            const string expected = "composition legend (both entries on one line), presets selector and composition rows (bars and percent texts) lie inside MusterRightColumn (tolerance 1 px)";
            Widget column = root.FindChild("MusterRightColumn", true);
            var problems = new List<string>();
            if (column == null)
            {
                ctx.Check("muster.geometry.right-column-fit" + suffix, false, expected, "MusterRightColumn missing");
                return;
            }

            WidgetRect area = WidgetRect.Of(column);
            foreach (string id in new[] { "MusterCompositionLegend", "MusterPresetsSelector", "MusterCompositionBars" })
            {
                Widget part = root.FindChild(id, true);
                if (part == null)
                {
                    problems.Add(id + " missing");
                    continue;
                }

                foreach (Widget child in part.GetAllChildrenOfTypeRecursive<Widget>(w => w.IsRecursivelyVisible()))
                {
                    WidgetRect rect = WidgetRect.Of(child);
                    if (rect.Right > area.Right + GeometryTolerance || rect.Left < area.Left - GeometryTolerance)
                    {
                        problems.Add(id + "/" + (string.IsNullOrEmpty(child.Id) ? child.GetType().Name : child.Id) + " " + rect + " outside column " + area);
                    }
                }
            }

            foreach (string id in new[] { "MusterLegendTargetText", "MusterLegendCurrentText", "CompositionTargetText", "CompositionCurrentText" })
            {
                foreach (TextWidget text in root.GetAllChildrenOfTypeRecursive<TextWidget>(t => t.Id == id && t.IsRecursivelyVisible()))
                {
                    string problem = TextMeasureProblem(text);
                    if (problem != null)
                    {
                        problems.Add(id + ": " + problem);
                    }
                }
            }

            ctx.Check("muster.geometry.right-column-fit" + suffix, problems.Count == 0, expected,
                problems.Count == 0 ? "ok, column " + area : string.Join("; ", problems.Take(6).ToArray()));
        }

        /// <summary>Null when the text renders on one line within the widget width and is not shrunk, else what was measured.</summary>
        private static string TextMeasureProblem(TextWidget widget)
        {
            return FitProblem(widget, 1);
        }

        /// <summary>
        /// Null when the text fits its widget: at most <paramref name="maxLines"/> lines, the whole text (one line) or its widest word
        /// (several lines) not wider than the widget, the engine did not have to shrink it, lines * line height not taller than the widget.
        /// Not laid out yet counts as a problem, never as a pass.
        /// </summary>
        private static string FitProblem(TextWidget widget, int maxLines)
        {
            TextMeasure m;
            string notMeasured = TryMeasure(widget, out m);
            if (notMeasured != null)
            {
                return notMeasured;
            }

            var problems = new List<string>();
            float cell = widget.Size.X;
            float needed = maxLines <= 1 ? m.NaturalWidth : m.WidestWord;
            if (m.Lines > maxLines)
            {
                problems.Add("lines " + m.Lines + " > " + maxLines);
            }

            if (needed > cell + 0.5f)
            {
                problems.Add((maxLines <= 1 ? "text width " : "widest word ") + needed.ToString("0.#", CultureInfo.InvariantCulture) + " > cell " + cell.ToString("0.#", CultureInfo.InvariantCulture));
            }

            if (m.ScaleToFit < 1f - ScaleEpsilon)
            {
                problems.Add("engine shrank the text to " + m.ScaleToFit.ToString("0.##", CultureInfo.InvariantCulture));
            }

            if (m.Lines * m.LineHeight > widget.Size.Y + GeometryTolerance)
            {
                problems.Add("text height " + (m.Lines * m.LineHeight).ToString("0.#", CultureInfo.InvariantCulture) + " > cell " + widget.Size.Y.ToString("0.#", CultureInfo.InvariantCulture));
            }

            return problems.Count == 0 ? null : string.Join(", ", problems.ToArray()) + " (\"" + widget.Text + "\")";
        }

        /// <summary>Real text measures: not the widget box (Text.Width/Height are set from the widget rectangle and say nothing about the text).</summary>
        private struct TextMeasure
        {
            /// <summary>Text.LineCount, set by the layout pass at the widget width.</summary>
            public int Lines;

            /// <summary>Width of the whole text on one line, from the font's character advances at the applied font size.</summary>
            public float NaturalWidth;

            /// <summary>Width of the widest space-separated word at the applied font size.</summary>
            public float WidestWord;

            /// <summary>Height of one line, as the engine computes it ((Font.Base + 5) * font scale).</summary>
            public float LineHeight;

            /// <summary>Text.ScaleToFitTextInLayout: below 1 while the engine still has to shrink the text to fit.</summary>
            public float ScaleToFit;
        }

        /// <summary>
        /// Measures the widget's internal engine Text (field _text, reached by reflection). Returns null on success, else why it could not
        /// be measured (engine layout not run yet, empty text): callers report that as a failure, so a check never passes before the first layout.
        /// </summary>
        private static string TryMeasure(TextWidget widget, out TextMeasure measure)
        {
            measure = new TextMeasure();
            FieldInfo field = typeof(TextWidget).GetField("_text", BindingFlags.Instance | BindingFlags.NonPublic);
            TwoDimText text = field == null ? null : field.GetValue(widget) as TwoDimText;
            if (text == null)
            {
                return "engine text not reachable (TextWidget._text)";
            }

            if (string.IsNullOrEmpty(text.Value))
            {
                return "text is empty";
            }

            if (widget.Size.X <= 0f || widget.Size.Y <= 0f || text.LineCount < 1 || text.FontSize <= 0f || text.Font == null)
            {
                return "text not laid out yet (widget " + widget.Size.X + "x" + widget.Size.Y + ", lines " + text.LineCount + ", font size " + text.FontSize + ")";
            }

            float scale = text.FontSize / text.Font.Size;
            measure.Lines = text.LineCount;
            measure.NaturalWidth = text.Font.GetWordWidth(text.Value, TextPadding) * scale;
            foreach (string word in text.Value.Split(' '))
            {
                measure.WidestWord = Math.Max(measure.WidestWord, text.Font.GetWordWidth(word, TextPadding) * scale);
            }

            measure.LineHeight = (text.Font.Base + TextLinePadding) * scale;
            measure.ScaleToFit = text.ScaleToFitTextInLayout;
            return null;
        }

        /// <summary>
        /// How far the button sprite is drawn beyond the widget on one side, in screen px: the largest ExtendLeft (or ExtendRight) of the
        /// brush layers, times the widget scale. 0 for widgets that are no button. <paramref name="problem"/> is set when a button has no brush.
        /// </summary>
        private static float SpriteExtentPx(Widget widget, bool leftSide, out string problem)
        {
            problem = null;
            ButtonWidget button = widget as ButtonWidget;
            if (button == null)
            {
                return 0f;
            }

            if (button.ReadOnlyBrush == null || button.SuggestedWidth <= 0f)
            {
                problem = "button brush or suggested width missing";
                return 0f;
            }

            float extend = 0f;
            foreach (TaleWorlds.GauntletUI.BrushLayer layer in button.ReadOnlyBrush.Layers)
            {
                extend = Math.Max(extend, leftSide ? layer.ExtendLeft : layer.ExtendRight);
            }

            return extend * (button.Size.X / button.SuggestedWidth);
        }

        /// <summary>
        /// Reports muster.geometry.all-rows-shown: with every optional row made visible (the tallest body the popup
        /// has to hold), all content elements still fit MusterContent without overlap. Restores the hidden rows.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckGeometryAllRowsShown(IScenarioContext ctx, Widget root, string suffix)
        {
            var forced = new List<Widget>();
            var problems = new List<string>();
            foreach (string id in OptionalRowIds)
            {
                Widget row = root.FindChild(id, true);
                if (row == null)
                {
                    problems.Add(id + " missing");
                }
                else if (!row.IsVisible)
                {
                    row.IsVisible = true;
                    forced.Add(row);
                }
            }

            try
            {
                yield return ScenarioStep.Ticks(GeometrySettleTicks);
                Widget content = root.FindChild("MusterContent", true);
                Widget body = root.FindChild("MusterBody", true);
                WidgetRect contentArea = content == null ? default(WidgetRect) : WidgetRect.Of(content);
                WidgetRect bodyArea = body == null ? default(WidgetRect) : WidgetRect.Of(body);
                Dictionary<string, WidgetRect> shown = CollectShown(root);
                if (content == null)
                {
                    problems.Add("MusterContent missing");
                }

                if (body == null)
                {
                    problems.Add("MusterBody missing");
                }

                string overflow = AllowanceOverflow(root);
                if (overflow != null)
                {
                    problems.Add(overflow);
                }

                foreach (string[] element in GeometryElements)
                {
                    if (!shown.ContainsKey(element[0]))
                    {
                        // Table and shares panel share one slot: exactly one of them is shown.
                        if ((element[0] == "troop-table" && shown.ContainsKey("shares-panel"))
                            || (element[0] == "shares-panel" && shown.ContainsKey("troop-table")))
                        {
                            continue;
                        }

                        problems.Add(element[0] + " (" + element[1] + ") not visible");
                        continue;
                    }

                    string problem = content == null || body == null ? null : GeometryProblem(element[0], shown, AreaOf(element[0], bodyArea, contentArea));
                    if (problem != null)
                    {
                        problems.Add(element[0] + ": " + problem);
                    }
                }

                ctx.Check("muster.geometry.all-rows-shown" + suffix, problems.Count == 0,
                    "with allowance block, setup row, Autonomous toggle and global-switch hint all shown (forced here: "
                    + (forced.Count == 0 ? "none" : string.Join(", ", forced.Select(w => w.Id).ToArray()))
                    + "), every content element has a size, lies inside MusterBody (title and footer: MusterContent) and overlaps no other, and the allowance content stays inside its block",
                    problems.Count == 0 ? "ok, lowest bottom " + shown.Values.Max(r => r.Bottom).ToString("0.#", CultureInfo.InvariantCulture)
                        + ", body bottom " + bodyArea.Bottom.ToString("0.#", CultureInfo.InvariantCulture)
                        : string.Join("; ", problems.ToArray()));
            }
            finally
            {
                foreach (Widget row in forced)
                {
                    row.IsVisible = false;
                }
            }
        }

        /// <summary>Rects of the <see cref="GeometryElements"/> that are recursively visible, keyed by check suffix.</summary>
        private static Dictionary<string, WidgetRect> CollectShown(Widget root)
        {
            var shown = new Dictionary<string, WidgetRect>();
            foreach (string[] element in GeometryElements)
            {
                Widget widget = root.FindChild(element[1], true);
                if (widget != null && widget.IsRecursivelyVisible())
                {
                    shown[element[0]] = WidgetRect.Of(widget);
                }
            }

            return shown;
        }

        private static WidgetRect AreaOf(string name, WidgetRect body, WidgetRect content)
        {
            return Array.IndexOf(ContentAreaElements, name) >= 0 ? content : body;
        }

        private static string AreaName(string name)
        {
            return Array.IndexOf(ContentAreaElements, name) >= 0 ? "MusterContent" : "MusterBody";
        }

        /// <summary>
        /// The allowance block has a fixed height, so content running past it would be invisible to the element checks.
        /// Null when the block is hidden or its content ends at or above the block bottom.
        /// </summary>
        private static string AllowanceOverflow(Widget root)
        {
            Widget block = root.FindChild("MusterAllowanceBlock", true);
            Widget inner = root.FindChild("MusterAllowanceContent", true);
            if (block == null || inner == null)
            {
                return "MusterAllowanceBlock found " + (block != null) + ", MusterAllowanceContent found " + (inner != null);
            }

            if (!block.IsRecursivelyVisible())
            {
                return null;
            }

            WidgetRect blockRect = WidgetRect.Of(block);
            WidgetRect innerRect = WidgetRect.Of(inner);
            return innerRect.Bottom <= blockRect.Bottom + GeometryTolerance
                ? null
                : "allowance content " + innerRect + " runs past block " + blockRect;
        }

        /// <summary>Null when the element has a size, lies inside the area and overlaps no other shown element.</summary>
        private static string GeometryProblem(string name, Dictionary<string, WidgetRect> shown, WidgetRect area)
        {
            WidgetRect rect = shown[name];
            var problems = new List<string>();
            if (rect.Right - rect.Left <= GeometryTolerance || rect.Bottom - rect.Top <= GeometryTolerance)
            {
                problems.Add("no size " + rect);
            }

            if (!rect.Inside(area))
            {
                problems.Add(rect + " outside content " + area);
            }

            foreach (KeyValuePair<string, WidgetRect> other in shown)
            {
                bool nested = (name == "mode-switch" && other.Key == "troop-culture-row")
                    || (name == "troop-culture-row" && other.Key == "mode-switch");
                if (other.Key != name && !nested && rect.Overlaps(other.Value))
                {
                    problems.Add(rect + " overlaps " + other.Key + " " + other.Value);
                }
            }

            return problems.Count == 0 ? null : string.Join(", ", problems.ToArray());
        }

        /// <summary>Global screen rect of a widget in pixels.</summary>
        private struct WidgetRect
        {
            public float Left;
            public float Top;
            public float Right;
            public float Bottom;

            public static WidgetRect Of(Widget widget)
            {
                return new WidgetRect
                {
                    Left = widget.GlobalPosition.X,
                    Top = widget.GlobalPosition.Y,
                    Right = widget.GlobalPosition.X + widget.Size.X,
                    Bottom = widget.GlobalPosition.Y + widget.Size.Y,
                };
            }

            public bool Inside(WidgetRect outer)
            {
                return Left >= outer.Left - GeometryTolerance && Top >= outer.Top - GeometryTolerance
                    && Right <= outer.Right + GeometryTolerance && Bottom <= outer.Bottom + GeometryTolerance;
            }

            public bool Overlaps(WidgetRect other)
            {
                return Left < other.Right - GeometryTolerance && other.Left < Right - GeometryTolerance
                    && Top < other.Bottom - GeometryTolerance && other.Top < Bottom - GeometryTolerance;
            }

            public override string ToString()
            {
                return "x " + Format(Left) + ".." + Format(Right) + " y " + Format(Top) + ".." + Format(Bottom);
            }

            private static string Format(float value)
            {
                return value.ToString("0.#", CultureInfo.InvariantCulture);
            }
        }

        private static IEnumerable<ScenarioStep> WaitClosed(Action<bool> report)
        {
            for (int tick = 0; tick < CloseWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                if (!(ScreenManager.TopScreen is MusterGauntletScreen))
                {
                    report(true);
                    yield break;
                }
            }

            report(false);
        }

        private static int RosterCount(MobileParty party, string troopId)
        {
            int total = 0;
            foreach (TroopRosterElement element in party.MemberRoster.GetTroopRoster())
            {
                if (element.Character != null && element.Character.StringId == troopId)
                {
                    total += element.Number;
                }
            }

            return total;
        }

        private static bool SamePlan(MusterPlan a, MusterPlan b)
        {
            if (a == null || b == null || a.CultureId != b.CultureId || a.Targets.Count != b.Targets.Count)
            {
                return false;
            }

            foreach (KeyValuePair<string, int> target in a.Targets)
            {
                if (b.GetTarget(target.Key) != target.Value)
                {
                    return false;
                }
            }

            return true;
        }

        private static string Describe(MusterPlan plan)
        {
            return plan == null
                ? "null"
                : plan.CultureId + "{" + string.Join(",", plan.Targets.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Key + "=" + t.Value)) + "}";
        }

        /// <summary>The saved plan fields as one string (version|culture|targets|mode|shares), null when none is stored.</summary>
        private static string RawPlan(AllowanceBehavior behavior, Hero hero)
        {
            int version;
            string culture;
            string targets;
            int mode;
            string shares;
            return behavior.TryGetPlanData(hero, out version, out culture, out targets, out mode, out shares)
                ? version + "|" + culture + "|" + targets + "|" + mode + "|" + shares
                : null;
        }

        /// <summary>The presets file the store really uses (its private ResolvePath), so the backup targets the right file.</summary>
        private static string PresetsPath(MusterService service)
        {
            FieldInfo storeField = typeof(MusterService).GetField("_presets", BindingFlags.Instance | BindingFlags.NonPublic);
            object store = storeField == null ? null : storeField.GetValue(service);
            MethodInfo resolve = typeof(MusterPresetStore).GetMethod("ResolvePath", BindingFlags.Instance | BindingFlags.NonPublic);
            return store == null || resolve == null ? null : resolve.Invoke(store, null) as string;
        }
    }
}
