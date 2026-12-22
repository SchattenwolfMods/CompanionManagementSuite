using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using CompanionSuite.UI.Gauntlet;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Localization;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>Composition shares (G2) part of the muster window scenario: checks shares.* and the panel geometry.</summary>
    public sealed partial class MusterWindowScenario
    {
        private const string SharesPresetName = "CmsRigShares";
        private const string TroopsPresetName = "CmsRigTroops";
        private const string GermanLanguage = "Deutsch";

        /// <summary>
        /// Expects a leader without a stored plan and no window open. Changes the language for the last pass and puts
        /// it back; the caller's finally removes the plan, the presets file and the party.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckShares(IScenarioContext ctx, MusterService service,
            AllowanceBehavior behavior, Hero leader, Hero companion, string presetsPath)
        {
            behavior.RemovePlan(leader);
            var win = new Opened();
            foreach (ScenarioStep step in OpenWindow(leader, win))
            {
                yield return step;
            }

            if (win.Vm == null)
            {
                ctx.Check("shares.default-mode", false, "window opens", "not up");
                yield break;
            }

            yield return ScenarioStep.Ticks(GeometrySettleTicks);
            MusterSharesVM shares = win.Vm.Shares;
            Widget panel = win.Root.FindChild("MusterSharesPanel", true);
            Widget scroll = win.Root.FindChild("TroopScroll", true);
            Widget list = win.Root.FindChild("MusterShareList", true);
            bool panelShown = panel != null && panel.IsRecursivelyVisible();
            bool tableHidden = scroll != null && !scroll.IsRecursivelyVisible();
            ctx.Check("shares.default-mode", win.Vm.IsSharesMode && panelShown && tableHidden && list != null && list.ChildCount == 4,
                "a leader without a plan opens in Shares: panel visible, TroopScroll hidden, four rows",
                "shares " + win.Vm.IsSharesMode + ", panel " + panelShown + ", table hidden " + tableHidden
                + ", rows " + (list == null ? "missing" : list.ChildCount.ToString()));

            foreach (string culture in MainCultures)
            {
                ShareResolution all = ResolveAll(service, culture);
                ctx.Log("tree.leaves " + culture + ": " + string.Join(" ", ClassShares.ClassOrder.Select(c =>
                    c + "=" + string.Join(",", all.Lines[ShareResolution.IndexOf(c)].Select(l => l.TroopId)))));
            }

            SetWeight(shares, TroopClass.Infantry, 50);
            SetWeight(shares, TroopClass.Ranged, 30);
            SetWeight(shares, TroopClass.Cavalry, 20);

            string cultureId = win.Vm.CurrentCultureId;
            ShareResolution leaves = ResolveAll(service, cultureId);
            bool rowsFromTree = shares.Rows.All(r => r.IsUnavailable == (leaves.Lines[ShareResolution.IndexOf(r.TroopClass)].Count == 0))
                && shares.Rows.Where(r => r.Weight > 0 && !r.IsUnavailable).All(r => r.LinesText != "-");
            ctx.Check("shares.rows-from-tree", rowsFromTree, "class rows show the leaves of " + cultureId + " in the live tree",
                string.Join("; ", shares.Rows.Select(r => r.TroopClass + " " + r.PercentText + " " + r.LinesText)));

            int size = PlanSizeOf(leader);
            MusterPlan resolved = win.Vm.BuildPlan();
            MusterPlan expected = ShareResolver.Resolve(service.Tree, cultureId, shares.Weights, size).Plan;
            int total = resolved.Targets.Values.Sum();
            ctx.Check("shares.resolve", size > 0 && total == size && SamePlan(expected, resolved),
                "resolved targets sum to party limit minus heroes (" + size + ") and equal the resolver on the live tree",
                "total " + total + ", " + Describe(resolved));

            yield return ScenarioStep.Ticks(GeometrySettleTicks);
            foreach (ScenarioStep step in ctx.Screenshot("muster-window"))
            {
                yield return step;
            }

            CheckGeometry(ctx, win.Root, "-shares");
            CheckShareRowGeometry(ctx, win.Root, string.Empty);
            CheckRightColumnFit(ctx, win.Root, "-shares");
            foreach (ScenarioStep step in CheckGeometryAllRowsShown(ctx, win.Root, "-shares"))
            {
                yield return step;
            }

            // Mode switch: copy, back without an edit, edit a count and derive again.
            string weightsBefore = ClassSharesCodec.Encode(shares.Weights);
            win.Vm.IsAdvancedMode = true;
            MusterPlan copied = win.Vm.BuildPlan();
            bool copiedOk = !win.Vm.IsSharesMode && SamePlan(resolved, copied);
            win.Vm.IsSharesMode = true;
            string weightsBack = ClassSharesCodec.Encode(shares.Weights);
            win.Vm.IsAdvancedMode = true;
            MusterTroopRowVM edited = win.Vm.Rows.FirstOrDefault(r => r.Target == 0) ?? win.Vm.Rows[0];
            edited.SetTarget(edited.Target + 40);
            string derived = ClassSharesCodec.Encode(ClassShares.FromTargets(service.Tree, cultureId, win.Vm.BuildPlan().Targets));
            win.Vm.IsSharesMode = true;
            string weightsDerived = ClassSharesCodec.Encode(shares.Weights);
            ctx.Check("shares.mode-switch", copiedOk && weightsBack == weightsBefore && weightsDerived == derived && derived != weightsBefore,
                "to Per troop copies the resolved counts; back changes nothing without an edit; an edited count derives new weights",
                "copied " + copiedOk + ", weights " + weightsBefore + " -> " + weightsBack + " -> " + weightsDerived + " (expected " + derived + ")");

            SetWeight(shares, TroopClass.Infantry, 50);
            SetWeight(shares, TroopClass.Ranged, 30);
            SetWeight(shares, TroopClass.Cavalry, 20);
            SetWeight(shares, TroopClass.HorseArcher, 0);
            MusterPlan snapshot = win.Vm.BuildPlan();
            string sharesText = ClassSharesCodec.Encode(shares.Weights);
            win.Vm.ExecuteDone();
            bool closed = false;
            foreach (ScenarioStep step in WaitClosed(r => closed = r))
            {
                yield return step;
            }

            int version;
            string storedCulture;
            string targets;
            int mode;
            string storedShares;
            bool haveData = behavior.TryGetPlanData(leader, out version, out storedCulture, out targets, out mode, out storedShares);
            MusterPlan live;
            bool haveLive = service.TryGetPlan(leader, out live);
            ctx.Check("shares.persist", closed && haveData && mode == 1 && storedShares == sharesText
                    && targets == MusterPlanCodec.EncodeTargets(snapshot) && haveLive && SamePlan(snapshot, live),
                "Done stores Mode 1, the shares text and a snapshot equal to the resolved targets; TryGetPlan resolves it",
                "closed " + closed + ", " + (RawPlan(behavior, leader) ?? "no data"));

            // A hero joining the party takes a slot: the plan follows without the window.
            MobileParty party = leader.PartyBelongedTo;
            int sizeBefore = PlanSizeOf(leader);
            AddHeroToPartyAction.Apply(companion, party, false);
            try
            {
                int sizeAfter = PlanSizeOf(leader);
                MusterPlan changed;
                bool haveChanged = service.TryGetPlan(leader, out changed);
                int changedTotal = haveChanged ? changed.Targets.Values.Sum() : -1;
                ctx.Check("shares.limit-change", sizeAfter != sizeBefore && changedTotal == sizeAfter,
                    "after a hero joins, TryGetPlan returns targets for the new plan size",
                    "size " + sizeBefore + " -> " + sizeAfter + ", targets " + changedTotal);
            }
            finally
            {
                AddHeroToPartyAction.Apply(companion, MobileParty.MainParty, false);
            }

            // A culture without horse archers.
            win = new Opened();
            foreach (ScenarioStep step in OpenWindow(leader, win))
            {
                yield return step;
            }

            if (win.Vm == null)
            {
                ctx.Check("shares.missing-class", false, "window reopens", "not up");
                yield break;
            }

            shares = win.Vm.Shares;
            int horseArcher = ShareResolution.IndexOf(TroopClass.HorseArcher);
            string lacking = service.CultureIds.FirstOrDefault(c => ResolveAll(service, c).Lines[horseArcher].Count == 0
                && ResolveAll(service, c).Lines[ShareResolution.IndexOf(TroopClass.Infantry)].Count > 0);
            bool there = lacking != null && ShowCulture(win.Vm, service, lacking);
            if (there)
            {
                SetWeight(shares, TroopClass.HorseArcher, 60);
                MusterShareRowVM row = shares.Rows.First(r => r.TroopClass == TroopClass.HorseArcher);
                int others = shares.Rows.Where(r => r != row).Sum(r => r.Percent);
                ctx.Check("shares.missing-class", row.IsUnavailable && row.Percent == 0 && others == 100
                        && shares.Resolution.DroppedClasses.Contains(TroopClass.HorseArcher) && shares.NoteText.Contains(row.NameText),
                    "horse archers: effective share 0, note names the class, other classes renormalised to 100",
                    lacking + ": " + row.PercentText + ", others " + others + ", note '" + shares.NoteText + "'");
            }
            else
            {
                ctx.Check("shares.missing-class", false, "a culture without horse archers is selectable", lacking ?? "none");
            }

            // Worst case of the panel: every weight 100 and the culture with the longest troop names.
            foreach (TroopClass troopClass in ClassShares.ClassOrder)
            {
                SetWeight(shares, troopClass, ClassShares.MaxWeight);
            }

            string longest = win.Vm.CurrentCultureId;
            int longestLength = 0;
            for (int i = 0; i < service.CultureIds.Count; i++)
            {
                int length = shares.Rows.Max(r => r.LinesText.Length);
                if (length > longestLength)
                {
                    longestLength = length;
                    longest = win.Vm.CurrentCultureId;
                }

                win.Vm.ExecuteNextCulture();
            }

            ShowCulture(win.Vm, service, longest);
            yield return ScenarioStep.Ticks(GeometrySettleTicks);
            CheckShareRowGeometry(ctx, win.Root, "-max");
            win.Vm.ExecuteCancel();
            foreach (ScenarioStep step in WaitClosed(r => { }))
            {
                yield return step;
            }

            foreach (ScenarioStep step in CheckSharesPresets(ctx, service, behavior, leader, presetsPath))
            {
                yield return step;
            }

            foreach (ScenarioStep step in CheckSharesNoEdit(ctx, service, behavior, leader))
            {
                yield return step;
            }

            foreach (ScenarioStep step in CheckSharesGerman(ctx, behavior, leader))
            {
                yield return step;
            }
        }

        private static IEnumerable<ScenarioStep> CheckSharesPresets(IScenarioContext ctx, MusterService service,
            AllowanceBehavior behavior, Hero leader, string presetsPath)
        {
            behavior.RemovePlan(leader);
            var win = new Opened();
            foreach (ScenarioStep step in OpenWindow(leader, win))
            {
                yield return step;
            }

            if (win.Vm == null)
            {
                ctx.Check("shares.preset", false, "window opens", "not up");
                yield break;
            }

            SetWeight(win.Vm.Shares, TroopClass.Infantry, 70);
            SetWeight(win.Vm.Shares, TroopClass.Ranged, 30);
            string text = ClassSharesCodec.Encode(win.Vm.Shares.Weights);

            // The save command only opens a name inquiry; call what its Save button calls.
            MethodInfo save = typeof(MusterVM).GetMethod("SavePresetNamed", BindingFlags.Instance | BindingFlags.NonPublic);
            save?.Invoke(win.Vm, new object[] { SharesPresetName });
            bool inFile = File.Exists(presetsPath) && File.ReadAllLines(presetsPath)
                .Any(l => l.StartsWith(SharesPresetName + "|", StringComparison.Ordinal) && l.EndsWith("|shares:" + text, StringComparison.Ordinal));
            win.Vm.ExecuteCancel();
            foreach (ScenarioStep step in WaitClosed(r => { }))
            {
                yield return step;
            }

            TroopNode troop = TroopLines.Collect(service.Tree, service.DefaultCultureId(leader))[0];
            var troopPlan = new MusterPlan(service.DefaultCultureId(leader), new[] { new KeyValuePair<string, int>(troop.Id, 4) });
            service.SavePreset(TroopsPresetName, troopPlan);

            win = new Opened();
            foreach (ScenarioStep step in OpenWindow(leader, win))
            {
                yield return step;
            }

            if (win.Vm == null)
            {
                ctx.Check("shares.preset", false, "window reopens", "not up");
                yield break;
            }

            bool selected = SelectPreset(win.Vm, SharesPresetName);
            win.Vm.ExecuteLoadPreset();
            bool loaded = selected && win.Vm.IsSharesMode && ClassSharesCodec.Encode(win.Vm.Shares.Weights) == text;
            bool troopsSelected = SelectPreset(win.Vm, TroopsPresetName);
            win.Vm.ExecuteLoadPreset();
            bool troopsLoaded = troopsSelected && !win.Vm.IsSharesMode && SamePlan(troopPlan, win.Vm.BuildPlan());
            ctx.Check("shares.preset", inFile && loaded && troopsLoaded,
                "a shares preset is a 'shares:' file line and loads in Shares; a per-troop preset loads in Per troop",
                "file " + inFile + ", shares loaded " + loaded + ", per troop loaded " + troopsLoaded);

            service.DeletePreset(SharesPresetName);
            service.DeletePreset(TroopsPresetName);
            win.Vm.ExecuteCancel();
            foreach (ScenarioStep step in WaitClosed(r => { }))
            {
                yield return step;
            }
        }

        /// <summary>
        /// Browsing cultures in Shares and switching mode are no edits: the per-troop counts on screen survive a culture
        /// browse, and Done leaves a stored plan of either mode as it was.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckSharesNoEdit(IScenarioContext ctx, MusterService service,
            AllowanceBehavior behavior, Hero leader)
        {
            string culture = service.DefaultCultureId(leader);
            TroopNode troop = TroopLines.Collect(service.Tree, culture)[0];
            var troopPlan = new MusterPlan(culture, new[] { new KeyValuePair<string, int>(troop.Id, 4) });

            foreach (bool storedShares in new[] { false, true })
            {
                behavior.RemovePlan(leader);
                bool stored = storedShares
                    ? service.SetSharesPlan(leader, culture,
                        new ClassShares(new[] { new KeyValuePair<TroopClass, int>(TroopClass.Infantry, 1) }), troopPlan)
                    : service.SetPlan(leader, troopPlan);
                string before = RawPlan(behavior, leader);
                var win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("shares.switch-done", false, "window opens", "not up");
                    yield break;
                }

                if (storedShares)
                {
                    win.Vm.IsAdvancedMode = true;
                }
                else
                {
                    win.Vm.IsSharesMode = true;
                    win.Vm.ExecuteNextCulture();
                    win.Vm.ExecutePreviousCulture();
                    win.Vm.IsAdvancedMode = true;
                    MusterPlan shown = win.Vm.BuildPlan();
                    ctx.Check("shares.culture-browse", SamePlan(troopPlan, shown),
                        "browsing cultures in Shares and back keeps the per-troop counts", Describe(shown));
                    win.Vm.IsSharesMode = true;
                }

                win.Vm.ExecuteDone();
                bool closed = false;
                foreach (ScenarioStep step in WaitClosed(r => closed = r))
                {
                    yield return step;
                }

                string after = RawPlan(behavior, leader);
                ctx.Check(storedShares ? "shares.switch-done-shares" : "shares.switch-done", stored && closed && after == before,
                    "switching mode and Done without an edit leaves the stored plan unchanged",
                    (before ?? "no data") + " -> " + (after ?? "no data"));
            }

            behavior.RemovePlan(leader);
        }

        /// <summary>One geometry pass of the shares panel in German, without a screenshot (D-G2-11).</summary>
        private static IEnumerable<ScenarioStep> CheckSharesGerman(IScenarioContext ctx, AllowanceBehavior behavior, Hero leader)
        {
            string original = MBTextManager.ActiveTextLanguage;
            try
            {
                bool switched = MBTextManager.LanguageExistsInCurrentConfiguration(GermanLanguage, true)
                    && MBTextManager.ChangeLanguage(GermanLanguage);
                ctx.Check("shares.german", switched, "language switched to " + GermanLanguage, MBTextManager.ActiveTextLanguage);
                if (!switched)
                {
                    yield break;
                }

                behavior.RemovePlan(leader);
                var win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                if (win.Vm == null)
                {
                    ctx.Check("shares.german-window", false, "window opens in German", "not up");
                    yield break;
                }

                foreach (TroopClass troopClass in ClassShares.ClassOrder)
                {
                    SetWeight(win.Vm.Shares, troopClass, ClassShares.MaxWeight);
                }

                yield return ScenarioStep.Ticks(GeometrySettleTicks);
                CheckGeometry(ctx, win.Root, "-de");
                CheckShareRowGeometry(ctx, win.Root, "-de");
                CheckRightColumnFit(ctx, win.Root, "-de");
                win.Vm.ExecuteCancel();
                foreach (ScenarioStep step in WaitClosed(r => { }))
                {
                    yield return step;
                }
            }
            finally
            {
                MBTextManager.ChangeLanguage(original);
            }
        }

        /// <summary>
        /// muster.geometry.share-rows: every share row lies inside the panel, its cells lie inside the row in order
        /// without overlap, and every text fits its cell (names, percentage and troop list on at most two lines). The
        /// mode labels and the note fit too.
        /// </summary>
        private static void CheckShareRowGeometry(IScenarioContext ctx, Widget root, string suffix)
        {
            string name = "muster.geometry.share-rows" + suffix;
            const string expected = "four share rows inside MusterSharesPanel; class, stepper, share, in-party and troop cells inside their row without overlap; all texts fit";
            Widget panel = root.FindChild("MusterSharesPanel", true);
            Widget list = root.FindChild("MusterShareList", true);
            if (panel == null || list == null || list.ChildCount != 4)
            {
                ctx.Check(name, false, expected, "panel found " + (panel != null) + ", rows " + (list == null ? "missing" : list.ChildCount.ToString()));
                return;
            }

            string[] cells = { "ShareRowClass", "ShareDecreaseTen", "ShareDecrease", "ShareRowWeight", "ShareIncrease", "ShareIncreaseTen", "ShareRowPercent", "ShareRowParty", "ShareRowLines" };
            var texts = new Dictionary<string, int>
            {
                { "ShareRowClass", 2 }, { "ShareDecreaseTenLabel", 1 }, { "ShareRowWeight", 1 }, { "ShareIncreaseTenLabel", 1 },
                { "ShareRowPercent", 2 }, { "ShareRowParty", 1 }, { "ShareRowLines", 2 }
            };
            var problems = new List<string>();
            WidgetRect panelRect = WidgetRect.Of(panel);
            for (int i = 0; i < list.ChildCount; i++)
            {
                Widget row = list.GetChild(i);
                string tag = "row " + i + " ";
                WidgetRect rowRect = WidgetRect.Of(row);
                if (!rowRect.Inside(panelRect))
                {
                    problems.Add(tag + rowRect + " outside panel " + panelRect);
                }

                float right = rowRect.Left;
                foreach (string id in cells)
                {
                    Widget cell = row.FindChild(id, true);
                    if (cell == null)
                    {
                        problems.Add(tag + id + " missing");
                        continue;
                    }

                    WidgetRect rect = WidgetRect.Of(cell);
                    if (!rect.Inside(rowRect) || rect.Left < right - GeometryTolerance)
                    {
                        problems.Add(tag + id + " " + rect + " outside row " + rowRect + " or over its left neighbour (ends " + right.ToString("0.#", CultureInfo.InvariantCulture) + ")");
                    }

                    right = rect.Right;
                }

                foreach (KeyValuePair<string, int> text in texts)
                {
                    TextWidget widget = row.FindChild(text.Key, true) as TextWidget;
                    string problem = widget == null ? "missing" : FitProblem(widget, text.Value);
                    if (problem != null)
                    {
                        problems.Add(tag + text.Key + ": " + problem);
                    }
                }
            }

            foreach (TextWidget text in root.GetAllChildrenOfTypeRecursive<TextWidget>(t => (t.Id == "ModeLabel" || t.Id == "MusterSharesHeader") && t.IsRecursivelyVisible()))
            {
                string problem = TextMeasureProblem(text);
                if (problem != null)
                {
                    problems.Add(text.Id + ": " + problem);
                }
            }

            TextWidget note = root.FindChild("MusterSharesNote", true) as TextWidget;
            string noteProblem = note == null ? "missing" : FitProblem(note, 2);
            if (noteProblem != null)
            {
                problems.Add("MusterSharesNote: " + noteProblem);
            }

            if (note != null && !WidgetRect.Of(note).Inside(panelRect))
            {
                problems.Add("MusterSharesNote " + WidgetRect.Of(note) + " outside panel " + panelRect);
            }

            ctx.Check(name, problems.Count == 0, expected,
                problems.Count == 0 ? "ok, panel " + panelRect : string.Join("; ", problems.Take(6).ToArray()));
        }

        private static ShareResolution ResolveAll(MusterService service, string cultureId)
        {
            var all = new ClassShares(ClassShares.ClassOrder.Select(c => new KeyValuePair<TroopClass, int>(c, 1)));
            return ShareResolver.Resolve(service.Tree, cultureId, all, 0);
        }

        private static int PlanSizeOf(Hero leader)
        {
            PartyBase party = leader.PartyBelongedTo.Party;
            return ShareResolver.PlanSize(party.PartySizeLimit, party.MemberRoster.TotalHeroes);
        }

        /// <summary>Drives the row's stepper commands, as the buttons do, until the weight is reached.</summary>
        private static void SetWeight(MusterSharesVM shares, TroopClass troopClass, int value)
        {
            MusterShareRowVM row = shares.Rows.First(r => r.TroopClass == troopClass);
            while (row.Weight <= value - 10) row.ExecuteIncreaseTen();
            while (row.Weight >= value + 10) row.ExecuteDecreaseTen();
            while (row.Weight < value) row.ExecuteIncrease();
            while (row.Weight > value) row.ExecuteDecrease();
        }

        private static bool ShowCulture(MusterVM vm, MusterService service, string cultureId)
        {
            for (int i = 0; i < service.CultureIds.Count && vm.CurrentCultureId != cultureId; i++)
            {
                vm.ExecuteNextCulture();
            }

            return vm.CurrentCultureId == cultureId;
        }

        private static bool SelectPreset(MusterVM vm, string name)
        {
            for (int i = 0; i < 10 && !vm.PresetNameText.StartsWith(name + " (", StringComparison.Ordinal); i++)
            {
                vm.ExecuteNextPreset();
            }

            return vm.PresetNameText.StartsWith(name + " (", StringComparison.Ordinal);
        }
    }
}
