using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using CompanionSuite.Allowance;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using SandBox.GauntletUI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.GauntletUI.Widgets;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// The hero detail view of the Alt+A roster window in German (T-0670). Runs in its own rig suite (CSDE) because the main
    /// CS suite is near the rig's screenshot cap. The text language is switched to "Deutsch" BEFORE the window is opened (the
    /// VM resolves its texts when it is built). Hires one companion, opens the detail view through a real tile click, takes a
    /// screenshot with auto-equip Off and one with On (the toggle is a real hit-test click), checks the button texts against
    /// the German strings read from the mod's own ModuleData/Languages/DE file at runtime, checks the suggestion text holds
    /// no raw skill StringId and restores the toggle. The language and the hired companion are put back in the finally.
    /// </summary>
    public sealed class DetailDeScenario : IScenario
    {
        internal const string GermanId = "Deutsch";
        private const double MapReadySeconds = 120;

        // Stable ids of ModuleData/Languages/DE/CompanionSuite_strings_de.xml (the English literals are the fallback of the keys).
        private const string KeyAutoEquipOn = "CMS_Detail_AutoEquipOn";
        private const string KeyAutoEquipOff = "CMS_Detail_AutoEquipOff";
        private static readonly string[] SuggestionKeys =
            { "CMS_Detail_Suggested", "CMS_Detail_SuggestedMounted", "CMS_Detail_SuggestedKept", "CMS_Detail_SuggestedNone" };

        public string Id => "companion.detail-de";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            Stopwatch mapWait = Stopwatch.StartNew();
            yield return ScenarioStep.Until(() => RosterWindowScenario.IsMapReady() || mapWait.Elapsed.TotalSeconds >= MapReadySeconds,
                MapReadySeconds + 5, "map screen ready, no loading window");
            yield return ScenarioStep.Ticks(1);
            bool mapReady = RosterWindowScenario.IsMapReady();
            ctx.Check("setup.map-ready", mapReady, "map screen on top and ready, no loading window", mapReady ? "ok" : "top " + ScreenManager.TopScreen);
            if (!mapReady)
            {
                yield break;
            }

            bool exists = MBTextManager.LanguageExistsInCurrentConfiguration(GermanId, true);
            ctx.Check("setup.german-installed", exists, "language '" + GermanId + "' registered in this game", exists ? "ok" : "missing");
            Dictionary<string, string> german = exists ? ReadGermanXml(ctx) : null;
            string onText = Lookup(german, KeyAutoEquipOn);
            string offText = Lookup(german, KeyAutoEquipOff);
            var suggestionPrefixes = new List<string>();
            foreach (string key in SuggestionKeys)
            {
                string template = Lookup(german, key);
                if (template != null)
                {
                    int brace = template.IndexOf('{');
                    suggestionPrefixes.Add(brace < 0 ? template : template.Substring(0, brace));
                }
            }

            ctx.Check("setup.german-xml", onText != null && offText != null && suggestionPrefixes.Count == SuggestionKeys.Length,
                "the German file holds " + KeyAutoEquipOn + ", " + KeyAutoEquipOff + " and " + string.Join(", ", SuggestionKeys),
                german == null ? "file not read" : "On '" + onText + "', Off '" + offText + "', suggestion prefixes " + suggestionPrefixes.Count + "/" + SuggestionKeys.Length);
            if (onText == null || offText == null || suggestionPrefixes.Count != SuggestionKeys.Length)
            {
                yield break;
            }

            string original = MBTextManager.ActiveTextLanguage;
            Hero hero = null;
            bool accountHad = false;
            bool accountTouched = false;
            int foundWeekly = 0;
            bool foundUnlimited = false;
            int foundBalance = 0;
            bool foundShops = false;
            string accountRestoreError = null;
            try
            {
                hero = CompanionFixture.Hire(ctx, "DE1");
                if (!CompanionFixture.CheckJoined(ctx, hero, "DE1"))
                {
                    yield break;
                }

                CompanionFixture.GivePoints(hero, 3, 1);
                bool switched = MBTextManager.ChangeLanguage(GermanId);
                ctx.Check("setup.switch-to-german", switched && MBTextManager.ActiveTextLanguage == GermanId,
                    "ChangeLanguage(Deutsch) true, active = Deutsch", switched + ", active = " + MBTextManager.ActiveTextLanguage);
                if (!switched)
                {
                    yield break;
                }

                // The expected strings come from the XML; the engine must resolve the same keys to them.
                string engineOn = new TextObject("{=" + KeyAutoEquipOn + "}Auto-equip: On").ToString();
                ctx.Check("de.engine-resolves-xml", engineOn == onText, "the engine resolves " + KeyAutoEquipOn + " to the XML text '" + onText + "'", "'" + engineOn + "'");

                var o = new RosterWindowScenario.Opened();
                foreach (ScenarioStep step in RosterWindowScenario.OpenWindow(o))
                {
                    yield return step;
                }

                if (o.Vm == null)
                {
                    ctx.Check("detail.opened", false, "the roster window opens", "not opened: " + ScreenManager.TopScreen);
                    yield break;
                }

                yield return ScenarioStep.Ticks(3);

                // ---- T-0707: the pool row in German, with the pool on so the live line has its long form.
                SliderWidget poolSlider = o.Root.FindChild("PoolSlider", true) as SliderWidget;
                if (SuiteServices.AllowanceService != null && AllowanceSettings.Current.Enabled)
                {
                    int poolFound = SuiteServices.AllowanceService.EquipPoolPercent;
                    try
                    {
                        ctx.Check("de.pool.slider", poolSlider != null, "the pool slider exists", poolSlider == null ? "missing" : "ok");
                        if (poolSlider != null)
                        {
                            poolSlider.ValueInt = 10;
                            yield return ScenarioStep.Ticks(3);
                        }

                        foreach (ScenarioStep step in RosterWindowScenario.CheckPoolRow(ctx, "de", o, false))
                        {
                            yield return step;
                        }

                        string poolFit = RosterWindowScenario.PoolTextProblem(o.Root);
                        ctx.Check("de.pool.text-fits", poolFit == null, "every German pool row text is one line inside its widget", poolFit ?? "ok");
                    }
                    finally
                    {
                        SuiteServices.AllowanceService.EquipPoolPercent = poolFound;
                    }
                }
                else
                {
                    ctx.Log("de.pool.* skipped: the allowance is off");
                }

                RosterItemVM item = o.Vm.Heroes.FirstOrDefault(t => t.Hero == hero);
                int index = item == null ? -1 : o.Vm.Heroes.IndexOf(item);
                List<Widget> widgets = RosterWindowScenario.TileWidgets(o.Root);
                ButtonWidget tile = index < 0 || index >= widgets.Count ? null : widgets[index] as ButtonWidget;
                ctx.Check("detail.tile", tile != null, "the companion has a tile button in the roster", tile == null ? "missing (index " + index + ")" : "index " + index);
                if (tile == null)
                {
                    yield break;
                }

                foreach (ScenarioStep step in RosterWindowScenario.ScrollIntoView(ctx, "detail", o, tile))
                {
                    yield return step;
                }

                UiClickResult open = UiClick.Click(tile);
                ctx.Check("detail.tile-click", open.HitTarget && open.Clicked, "a real click on the tile hits it", open.Describe() + " (tile " + UiClick.Describe(tile) + ")");
                yield return ScenarioStep.Ticks(8);
                bool shown = o.Vm.IsHeroDetailOpen && o.Vm.HeroDetail.Hero == hero && ScreenManager.TopScreen is RosterGauntletScreen;
                ctx.Check("detail.shown", shown, "the detail view of the companion is open", "open " + o.Vm.IsHeroDetailOpen + ", top " + ScreenManager.TopScreen);
                if (!shown)
                {
                    yield break;
                }

                HeroDetailVM vm = o.Vm.HeroDetail;
                Widget detail = o.Root.FindChild("HeroDetail", true);

                // ---- Suggestion: German frame, no raw skill StringId.
                string suggestion = vm.SuggestionText ?? string.Empty;
                string rawIds = CompanionFixture.RawSkillIdsIn(suggestion);
                ctx.Check("de.suggestion-no-raw-skill-id", rawIds.Length == 0, "SuggestionText has no raw skill StringId as a whole word",
                    rawIds.Length == 0 ? "'" + suggestion + "'" : "raw id(s) " + rawIds + " in '" + suggestion + "'");
                if (suggestion.Length > 0)
                {
                    string matched = suggestionPrefixes.FirstOrDefault(pre => pre.Length > 0 && suggestion.StartsWith(pre, StringComparison.Ordinal));
                    ctx.Check("de.suggestion-german", matched != null,
                        "SuggestionText starts with the German literal of one of " + string.Join(", ", SuggestionKeys),
                        "'" + suggestion + "'" + (matched == null ? " (prefixes: " + string.Join(" | ", suggestionPrefixes) + ")" : string.Empty));
                }
                else
                {
                    ctx.Log("de.suggestion-german skipped: SuggestionText is empty");
                }

                // ---- Auto-equip: capture the current state, click, capture the other state, click back (restores the start state).
                bool startOn = vm.IsAutoEquipOn;
                for (int click = 0; click <= 2; click++)
                {
                    if (click < 2)
                    {
                        bool on = vm.IsAutoEquipOn;
                        string expected = on ? onText : offText;
                        string shotName = "roster-detail-de-autoequip" + (on ? "-on" : "-off");
                        ButtonWidget button = detail == null ? null : detail.FindChild("DetailAutoEquipButton", true) as ButtonWidget;
                        string widgetText = button == null ? null : VisibleText(button);
                        ctx.Check("de.autoequip." + (on ? "on" : "off") + ".vm-text", vm.AutoEquipText == expected,
                            "AutoEquipText is the German '" + expected + "'", "'" + vm.AutoEquipText + "'");
                        ctx.Check("de.autoequip." + (on ? "on" : "off") + ".widget-text", widgetText == expected,
                            "the button shows the German '" + expected + "'", "'" + widgetText + "'");
                        ctx.Check("de.autoequip." + (on ? "on" : "off") + ".is-selected", button != null && button.IsSelected == on,
                            "the button's IsSelected is " + on, button == null ? "button missing" : "IsSelected " + button.IsSelected);
                        foreach (ScenarioStep step in ctx.Screenshot(shotName))
                        {
                            yield return step;
                        }
                    }

                    if (click == 2)
                    {
                        break;
                    }

                    ButtonWidget target = detail == null ? null : detail.FindChild("DetailAutoEquipButton", true) as ButtonWidget;
                    bool usable = target != null && target.IsRecursivelyVisible() && target.IsEnabled;
                    ctx.Check("de.autoequip.click" + (click + 1) + ".usable", usable, "the auto-equip button is visible and enabled", target == null ? "missing" : "visible " + target.IsRecursivelyVisible() + ", enabled " + target.IsEnabled);
                    if (!usable)
                    {
                        break;
                    }

                    bool before = vm.IsAutoEquipOn;
                    UiClickResult toggle = UiClick.Click(target);
                    yield return ScenarioStep.Ticks(3);
                    ctx.Check("de.autoequip.click" + (click + 1) + ".hit", toggle.HitTarget && toggle.Clicked && vm.IsAutoEquipOn != before,
                        "a real click hits the button and flips the flag", toggle.Describe() + "; flag " + before + " -> " + vm.IsAutoEquipOn);
                }

                ctx.Check("de.autoequip.restored", vm.IsAutoEquipOn == startOn, "the auto-equip flag is back to " + startOn, "flag " + vm.IsAutoEquipOn);

                // ---- T-0706: banner line and tooltip in German. Arranged here so the geometry check below covers the line.
                EquipmentElement wornBanner = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.ExtraWeaponSlot);
                ItemObject testBanner = MBObjectManager.Instance.GetObject<ItemObject>("standard_of_fury_t1");
                string effectTemplate = Lookup(german, "CMS_Banner_Effect_IncreasedMeleeDamage");
                BannerView testView = testBanner == null ? null : ItemViewMapper.ToBannerView(testBanner);
                ctx.Check("de.banner.setup", testView != null && effectTemplate != null, "banner item and its German effect text exist",
                    "item " + (testView == null ? "missing" : "ok") + ", text " + (effectTemplate ?? "missing"));
                if (testView != null && effectTemplate != null)
                {
                    hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, new EquipmentElement(testBanner));
                    vm.Load(hero);
                    yield return ScenarioStep.Ticks(3);
                    TextWidget bannerText = detail == null ? null : detail.FindChild("DetailBannerText", true) as TextWidget;
                    string bannerFit = bannerText == null || !bannerText.IsRecursivelyVisible() ? "banner line not visible" : TextFitProblem(bannerText);
                    ctx.Check("de.banner.line", bannerFit == null && bannerText.Text.Contains(testBanner.Name.ToString()),
                        "the banner line names the worn banner on one line", (bannerText == null ? "widget missing" : "'" + bannerText.Text + "'") + " " + (bannerFit ?? "fits"));
                    string expectedEffect = effectTemplate.Replace("{PERCENT}", BannerTexts.PercentOf(testView.Bonus, CultureInfo.CurrentCulture));
                    string hint = vm.BannerHint.HintText.ToString();
                    string frame = Lookup(german, "CMS_Detail_Banner_Hint");
                    string hintStart = frame == null ? null : frame.Replace("{EFFECT}", string.Empty);
                    ctx.Check("de.banner.hint", hintStart != null && hint.StartsWith(hintStart, StringComparison.Ordinal) && hint.Contains(expectedEffect),
                        "the banner tooltip is the German frame holding '" + expectedEffect + "'", "'" + hint + "'");
                }

                RosterWindowScenario.CheckDetailGeometry(ctx, "de.geometry.detail-normal", o.Root, "normal state", true);
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, default(EquipmentElement));
                vm.Load(hero);
                yield return ScenarioStep.Ticks(3);
                string noBanner = Lookup(german, "CMS_Detail_Banner_None");
                ctx.Check("de.banner.none", noBanner != null && vm.BannerText == noBanner, "without a banner the line reads '" + noBanner + "'", "'" + vm.BannerText + "'");
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, wornBanner);
                vm.Load(hero);
                yield return ScenarioStep.Ticks(3);

                // ---- G3: German loadout row with the widest values set, then back to Auto.
                ctx.Check("de.loadout.axes", vm.LoadoutMeleeAxisText == "Nahkampf" && vm.LoadoutPolearmAxisText == "Stangenwaffe"
                    && vm.LoadoutArmorAxisText == "R\u00fcstung", "the three axis captions are German",
                    vm.LoadoutMeleeAxisText + " / " + vm.LoadoutPolearmAxisText + " / " + vm.LoadoutArmorAxisText);
                vm.ExecuteCycleLoadoutMelee();
                vm.ExecuteCycleLoadoutPolearm();
                vm.ExecuteCycleLoadoutArmor();
                yield return ScenarioStep.Ticks(3);
                ctx.Check("de.loadout.values", vm.LoadoutMeleeText == "1H + Schild" && vm.LoadoutPolearmText == "Ja" && vm.LoadoutArmorText == "Leicht",
                    "the values are German", vm.LoadoutMeleeText + " / " + vm.LoadoutPolearmText + " / " + vm.LoadoutArmorText);
                RosterWindowScenario.CheckDetailGeometry(ctx, "de.geometry.detail-loadout", o.Root, "loadout set");
                vm.ExecuteCycleLoadoutMelee();
                vm.ExecuteCycleLoadoutMelee();
                vm.ExecuteCycleLoadoutPolearm();
                vm.ExecuteCycleLoadoutPolearm();
                vm.ExecuteCycleLoadoutArmor();
                vm.ExecuteCycleLoadoutArmor();
                vm.ExecuteCycleLoadoutArmor();
                yield return ScenarioStep.Ticks(3);
                ctx.Check("de.loadout.reset", vm.LoadoutMeleeText == "Auto" && vm.LoadoutPolearmText == "Auto" && vm.LoadoutArmorText == "Auto",
                    "all three axes are Auto again", vm.LoadoutMeleeText + " / " + vm.LoadoutPolearmText + " / " + vm.LoadoutArmorText);

                // ==== BEGIN T-0670 R2 (de.sheet.*): skills overview and three-column layout in German ====
                RosterWindowScenario.CheckSkillSheet(ctx, "de.sheet", o.Root, vm);
                // ==== END T-0670 R2 ====

                // ---- T-0672: the Mounted Skirmisher role button carries the German name; one screenshot of the role grid.
                Widget roleGrid = detail == null ? null : detail.FindChild("DetailRoleGrid", true);
                int skirmisherAt = -1;
                for (int i = 0; i < vm.RoleOptions.Count; i++)
                {
                    if (vm.RoleOptions[i].Archetype == CompanionSuite.Core.CombatArchetype.MountedSkirmisher)
                    {
                        skirmisherAt = i;
                    }
                }

                Widget skirmisherButton = roleGrid != null && skirmisherAt >= 0 && skirmisherAt < roleGrid.ChildCount ? roleGrid.GetChild(skirmisherAt) : null;
                string skirmisherText = skirmisherButton == null ? null : VisibleText(skirmisherButton);
                const string germanMountedSkirmisher = "Berittener Pl\u00e4nkler";
                ctx.Check("de.role-mounted-skirmisher", skirmisherText == germanMountedSkirmisher && vm.RoleOptions[skirmisherAt].Text == germanMountedSkirmisher,
                    "the MountedSkirmisher role button exists and shows '" + germanMountedSkirmisher + "' (option text and widget text)",
                    skirmisherButton == null ? "button missing (option index " + skirmisherAt + ")" : "widget '" + skirmisherText + "', option '" + vm.RoleOptions[skirmisherAt].Text + "'");
                foreach (ScenarioStep step in ctx.Screenshot("de-skirmisher-role-grid"))
                {
                    yield return step;
                }

                // ---- D19: the shopping row texts fit their widgets in German (one line, not wider than the widget). The hired companion is in
                // the main party, so the row must be visible. Every state is arranged and measured; the original account is put back in the finally.
                CompanionSuite.Integration.AllowanceBehavior allowanceStore = Campaign.Current.GetCampaignBehavior<CompanionSuite.Integration.AllowanceBehavior>();
                CompanionSuite.Allowance.AllowanceAccount found;
                accountHad = allowanceStore != null && allowanceStore.TryGetAccount(hero, out found);
                if (accountHad)
                {
                    allowanceStore.TryGetAccount(hero, out found);
                    foundWeekly = found.Percent;
                    foundUnlimited = found.Unlimited;
                    foundBalance = found.Balance;
                    foundShops = found.ShopsOnOwn;
                }

                var shoppingStates = new[]
                {
                    new { Label = "no account (as hired)", Weekly = -1, Unlimited = false, Balance = 0, Shops = false },
                    new { Label = "On, weekly max, balance 999999", Weekly = CompanionSuite.Allowance.AllowanceAccount.MaxPercent, Unlimited = false, Balance = 999999, Shops = true },
                    new { Label = "On, unlimited", Weekly = 1000, Unlimited = true, Balance = 0, Shops = true },
                    new { Label = "Off, weekly max, balance 999999", Weekly = CompanionSuite.Allowance.AllowanceAccount.MaxPercent, Unlimited = false, Balance = 999999, Shops = false },
                };
                var fitProblems = new List<string>();
                var measured = new List<string>();
                foreach (var state in shoppingStates)
                {
                    if (state.Weekly < 0)
                    {
                        if (accountHad)
                        {
                            continue;
                        }
                    }
                    else
                    {
                        accountTouched = true;
                        CompanionSuite.UI.SuiteServices.AllowanceService.Save(hero,
                            new CompanionSuite.Allowance.AllowanceAccount(state.Weekly, state.Unlimited, state.Balance, state.Shops));
                    }

                    vm.Load(hero);
                    yield return ScenarioStep.Ticks(3);
                    Widget shoppingRow = detail == null ? null : detail.FindChild("DetailAllowanceRow", true);
                    Widget shoppingButton = detail == null ? null : detail.FindChild("DetailShoppingButton", true);
                    TextWidget shoppingButtonText = shoppingButton == null ? null : shoppingButton.GetAllChildrenOfTypeRecursive<TextWidget>().FirstOrDefault();
                    TextWidget allowanceText = detail == null ? null : detail.FindChild("DetailAllowanceText", true) as TextWidget;
                    bool shoppingShown = shoppingRow != null && shoppingRow.IsRecursivelyVisible() && shoppingButton != null && shoppingButton.IsRecursivelyVisible();
                    string buttonFit = !shoppingShown ? "shopping row not visible" : shoppingButtonText == null ? "button text widget missing" : TextFitProblem(shoppingButtonText);
                    string allowanceFit = !shoppingShown ? "shopping row not visible" : allowanceText == null ? "allowance text widget missing" : TextFitProblem(allowanceText);
                    measured.Add(state.Label + ": '" + vm.ShoppingText + "' / '" + vm.AllowanceText + "'");
                    if (buttonFit != null || allowanceFit != null)
                    {
                        fitProblems.Add(state.Label + " - button " + (buttonFit ?? "ok") + "; allowance " + (allowanceFit ?? "ok"));
                    }
                }

                ctx.Check("de.shopping.text-fits", fitProblems.Count == 0,
                    "the shopping button text and the allowance text are one line and not wider than their widgets in every state (no account, On with the maximum weekly amount and balance 999999, unlimited, Off)",
                    fitProblems.Count == 0 ? "ok: " + string.Join(" | ", measured) : string.Join(" | ", fitProblems));

                // ---- Develop (German): arm with a real click, screenshot, the Apply text must fit its button, Cancel applies nothing.
                if (!vm.DevelopEnabled)
                {
                    ctx.Log("de.develop.* skipped: no pending development for the hired companion (DevelopEnabled false)");
                }
                else
                {
                    string stateBefore = vm.Hero.HeroDeveloper.UnspentFocusPoints + "/" + vm.Hero.HeroDeveloper.UnspentAttributePoints;
                    Widget develop = detail == null ? null : detail.FindChild("DetailDevelopButton", true);
                    bool usable = develop != null && develop.IsRecursivelyVisible() && develop.IsEnabled;
                    ctx.Check("de.develop.arm.usable", usable, "the Review button is visible and enabled", develop == null ? "missing" : "visible " + develop.IsRecursivelyVisible() + ", enabled " + develop.IsEnabled);
                    if (usable)
                    {
                        UiClickResult arm = UiClick.Click(develop);
                        yield return ScenarioStep.Ticks(4);
                        ctx.Check("de.develop.arm.hit", arm.HitTarget && arm.Clicked && vm.IsArmed, "a real click hits the button and arms the preview",
                            arm.Describe() + "; armed " + vm.IsArmed);
                        string rawPreview = CompanionFixture.RawSkillIdsIn(vm.PreviewText);
                        ctx.Check("de.develop.preview-no-raw-skill-id", rawPreview.Length == 0, "the armed PreviewText has no raw skill StringId",
                            rawPreview.Length == 0 ? "ok" : "raw id(s) " + rawPreview);
                        RosterWindowScenario.CheckDetailGeometry(ctx, "de.geometry.detail-armed", o.Root, "armed development state", true);
                        foreach (ScenarioStep step in ctx.Screenshot("roster-detail-de-develop-armed"))
                        {
                            yield return step;
                        }

                        Widget confirm = detail.FindChild("DetailDevelopConfirmButton", true);
                        TextWidget confirmText = confirm == null ? null : confirm.GetAllChildrenOfTypeRecursive<TextWidget>().FirstOrDefault();
                        string fit = confirmText == null ? "confirm text widget missing" : TextFitProblem(confirmText);
                        ctx.Check("de.develop.confirm-text-fits", fit == null, "the Apply text '" + vm.DevelopConfirmText + "' is one line and not wider than its widget",
                            fit ?? "ok");

                        Widget cancel = detail.FindChild("DetailDevelopCancelButton", true);
                        bool cancelUsable = cancel != null && cancel.IsRecursivelyVisible() && cancel.IsEnabled;
                        ctx.Check("de.develop.cancel.usable", cancelUsable, "the Cancel button is visible and enabled", cancel == null ? "missing" : "visible " + cancel.IsRecursivelyVisible());
                        if (cancelUsable)
                        {
                            UiClickResult cancelClick = UiClick.Click(cancel);
                            yield return ScenarioStep.Ticks(4);
                            string stateAfter = vm.Hero.HeroDeveloper.UnspentFocusPoints + "/" + vm.Hero.HeroDeveloper.UnspentAttributePoints;
                            ctx.Check("de.develop.cancel", cancelClick.HitTarget && cancelClick.Clicked && !vm.IsArmed && stateAfter == stateBefore,
                                "a real click on Cancel disarms and applies nothing (unspent focus/attribute points unchanged)",
                                cancelClick.Describe() + "; armed " + vm.IsArmed + ", points " + stateBefore + " -> " + stateAfter);
                        }
                    }
                }

                // ---- The tallest state of the controls column: the hero away from the party as governor.
                accountTouched = true;
                foreach (ScenarioStep step in AwayTallDetail(ctx, o, vm, hero))
                {
                    yield return step;
                }

                vm.ExecuteBack();
                yield return ScenarioStep.Ticks(3);
                o.Vm.ExecuteClose();
                bool closed = false;
                foreach (ScenarioStep step in RosterWindowScenario.WaitClosed(r => closed = r))
                {
                    yield return step;
                }

                ctx.Check("de.closed", closed, "Close pops the roster screen", closed ? "popped" : "still " + ScreenManager.TopScreen);

                foreach (ScenarioStep step in AllowancePanelDe(ctx, german))
                {
                    yield return step;
                }
            }
            finally
            {
                string closeError = CompanionFixture.CloseRosterWindows();
                if (closeError != null)
                {
                    ctx.Log("CloseRosterWindows failed: " + closeError);
                }

                if (hero != null && accountTouched)
                {
                    try
                    {
                        if (accountHad)
                        {
                            CompanionSuite.UI.SuiteServices.AllowanceService.Save(hero,
                                new CompanionSuite.Allowance.AllowanceAccount(foundWeekly, foundUnlimited, foundBalance, foundShops));
                        }
                        else
                        {
                            CompanionSuite.UI.SuiteServices.AllowanceService.RemoveAccount(hero);
                        }
                    }
                    catch (Exception ex)
                    {
                        accountRestoreError = ex.GetType().Name + " " + ex.Message;
                    }
                }

                if (hero != null)
                {
                    if (hero.Clan == Clan.PlayerClan)
                    {
                        RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, hero);
                    }
                }

                // Restored last and checked, so a failure above cannot leave the next scenarios in German.
                bool restored = MBTextManager.ChangeLanguage(original);
                ctx.Check("restore.language", restored && MBTextManager.ActiveTextLanguage == original,
                    "active language back to " + original, restored + ", active = " + MBTextManager.ActiveTextLanguage);
            }

            if (accountTouched)
            {
                CompanionSuite.Allowance.AllowanceAccount nowAccount;
                CompanionSuite.Integration.AllowanceBehavior store = Campaign.Current.GetCampaignBehavior<CompanionSuite.Integration.AllowanceBehavior>();
                bool has = store != null && store.TryGetAccount(hero, out nowAccount);
                bool same = accountRestoreError == null && has == accountHad;
                if (same && has)
                {
                    store.TryGetAccount(hero, out nowAccount);
                    same = nowAccount.Percent == foundWeekly && nowAccount.Unlimited == foundUnlimited
                        && nowAccount.Balance == foundBalance && nowAccount.ShopsOnOwn == foundShops;
                }

                ctx.Check("cleanup.account-restored", same, "the companion's allowance account is back to what it was before the text checks (" + (accountHad ? "an account" : "none") + ")",
                    accountRestoreError ?? (same ? "ok" : "differs (has account " + has + ")"));
            }

            bool noWindow = !(ScreenManager.TopScreen is RosterGauntletScreen);
            ctx.Check("cleanup.no-window", noWindow, "no roster window left on top", noWindow ? "ok" : "still " + ScreenManager.TopScreen);
            if (hero != null)
            {
                bool gone = hero.Clan != Clan.PlayerClan && !behavior.ManagedHeroes().Contains(hero);
                ctx.Check("cleanup.companion-removed", gone, "the hired companion is no longer in the clan or managed", gone ? "ok" : "still there");
            }
        }

        /// <summary>
        /// The controls column at its tallest: the hero governs a town of the player (not in the party, so the reason lines
        /// under equipment and party job show), pool off with a large saved amount (shopping row and note), development
        /// automation on Auto (note), then the same with the development confirmation armed. Town, governor, party and pool
        /// percent are put back; the caller restores the allowance account.
        /// </summary>
        private static IEnumerable<ScenarioStep> AwayTallDetail(IScenarioContext ctx, RosterWindowScenario.Opened o, HeroDetailVM vm, Hero hero)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            Settlement town = Settlement.All.Where(t => t.IsTown && !t.IsUnderSiege && t.OwnerClan != Clan.PlayerClan)
                .OrderBy(t => t.StringId, StringComparer.Ordinal).FirstOrDefault();
            ctx.Check("de.away.setup", service != null && town != null, "the allowance service and a town to hand over exist",
                "service " + (service != null) + ", town " + (town == null ? "none" : town.StringId));
            if (service == null || town == null)
            {
                yield break;
            }

            Hero previousOwner = town.OwnerClan.Leader;
            int poolFound = service.EquipPoolPercent;
            try
            {
                ChangeOwnerOfSettlementAction.ApplyByDefault(Hero.MainHero, town);
                TeleportHeroAction.ApplyImmediateTeleportToSettlement(hero, town);
                ChangeGovernorAction.Apply(town.Town, hero);
                service.EquipPoolPercent = 0;
                service.Save(hero, new AllowanceAccount(AllowanceAccount.MaxPercent, false, 999999, false));
                vm.Load(hero);
                yield return ScenarioStep.Ticks(3);

                // Off, Suggest, Auto: Auto shows its note while irreversible automation is off.
                for (int i = 0; i < 3 && !vm.HasAutoNote; i++)
                {
                    vm.ExecuteCycleDevelopment();
                    yield return ScenarioStep.Ticks(1);
                }

                yield return ScenarioStep.Ticks(5);
                bool tall = hero.PartyBelongedTo == null && vm.HasEquipNote && vm.ShowPartyReason && vm.ShowShoppingRow && vm.ShowShoppingNote;
                ctx.Check("de.away.arranged", tall, "away from the party with the equip reason, party reason, shopping row and shopping note",
                    "party " + (hero.PartyBelongedTo == null ? "none" : "some") + ", equip note " + vm.HasEquipNote + ", party reason " + vm.ShowPartyReason
                    + ", shopping row " + vm.ShowShoppingRow + ", shopping note " + vm.ShowShoppingNote);
                ctx.Log("de.away: development automation note shown " + vm.HasAutoNote);

                RosterWindowScenario.CheckDetailGeometry(ctx, "de.geometry.detail-away", o.Root, "hero away from the party");
                foreach (ScenarioStep step in ctx.Screenshot("roster-detail-de-away"))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in RosterWindowScenario.CheckDetailReachable(ctx, "de.geometry.detail-away-reachable", o.Root))
                {
                    yield return step;
                }

                // The lowest button takes a real click once it is scrolled into view.
                ButtonWidget party = o.Root.FindChild("DetailPartyAutoButton", true) as ButtonWidget;
                var scroll = o.Root.FindChild("DetailControlsScroll", true) as ScrollablePanel;
                if (party != null && scroll != null)
                {
                    scroll.ScrollToChild(party);
                    yield return ScenarioStep.Ticks(8);
                }

                // Never click a button that is not in view: under the footer the press would land on Close and end the window.
                Widget footer = o.Root.FindChild("RosterCloseFooter", true);
                bool inView = party != null && footer != null && (scroll != null
                    ? RosterWindowScenario.IsInside(party, scroll.ClipRect)
                    : party.GlobalPosition.Y + party.Size.Y <= footer.GlobalPosition.Y);
                string partyBefore = vm.PartyAutoText;
                UiClickResult click = inView ? UiClick.Click(party) : null;
                yield return ScenarioStep.Ticks(3);
                ctx.Check("de.away.lowest-button-click", click != null && click.HitTarget && click.Clicked && vm.PartyAutoText != partyBefore,
                    "a real click hits the party-role button and changes its text", click == null ? "button missing or not in view"
                    : click.Describe() + "; '" + partyBefore + "' -> '" + vm.PartyAutoText + "'");
                foreach (ScenarioStep step in ctx.Screenshot("roster-detail-de-away-bottom"))
                {
                    yield return step;
                }

                // A newly shown hero starts at the top. The same tall hero is shown again, so the content still overflows and
                // the scroll area cannot fall back to the top on its own.
                if (scroll != null)
                {
                    scroll.VerticalScrollbar.ValueFloat = scroll.VerticalScrollbar.MaxValue;
                    yield return ScenarioStep.Ticks(5);
                    float scrolled = scroll.VerticalScrollbar.ValueFloat;
                    o.Vm.CloseHeroDetail();
                    yield return ScenarioStep.Ticks(5);
                    o.Vm.OpenHeroDetail(hero);
                    yield return ScenarioStep.Ticks(8);
                    Widget column = o.Root.FindChild("DetailControls", true);
                    bool overflows = column != null && column.Size.Y > scroll.ClipRect.Size.Y + 1f;
                    float after = scroll.VerticalScrollbar.ValueFloat;
                    ctx.Check("de.away.scroll-reset", scrolled > scroll.VerticalScrollbar.MinValue && overflows && after <= scroll.VerticalScrollbar.MinValue + 0.5f,
                        "a column scrolled down is at the top again when the hero detail is shown anew",
                        "before " + scrolled + ", after " + after + ", content overflows " + overflows);
                }

                if (!vm.DevelopEnabled)
                {
                    ctx.Log("de.geometry.detail-away-armed skipped: no pending development");
                    yield break;
                }

                vm.ExecuteDevelop();
                yield return ScenarioStep.Ticks(5);
                ctx.Check("de.away.armed", vm.IsArmed, "the development confirmation is armed", "armed " + vm.IsArmed);
                RosterWindowScenario.CheckDetailGeometry(ctx, "de.geometry.detail-away-armed", o.Root, "hero away, development armed");
                foreach (ScenarioStep step in RosterWindowScenario.CheckDetailReachable(ctx, "de.geometry.detail-away-armed-reachable", o.Root))
                {
                    yield return step;
                }

                vm.ExecuteDevelopCancel();
                yield return ScenarioStep.Ticks(3);
            }
            finally
            {
                service.EquipPoolPercent = poolFound;
                if (hero.GovernorOf != null)
                {
                    ChangeGovernorAction.RemoveGovernorOf(hero);
                }

                ChangeOwnerOfSettlementAction.ApplyByDefault(previousOwner, town);
                if (hero.PartyBelongedTo != MobileParty.MainParty)
                {
                    AddHeroToPartyAction.Apply(hero, MobileParty.MainParty, false);
                }
            }
        }

        /// <summary>
        /// The allowance panel of Clan > Parties in German: a party leader's row is selected on the real Clan screen, the geometry
        /// checks of <see cref="AllowancePanelLayout"/> run with prefix "de.allowance." and one screenshot is taken. The Clan
        /// screen, the party and the account are removed again in the finally.
        /// </summary>
        private static IEnumerable<ScenarioStep> AllowancePanelDe(IScenarioContext ctx, Dictionary<string, string> german)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            string expectedAutonomous = Lookup(german, "CMS_Allowance_AutonomousLabel");
            bool wired = service != null && parties != null && expectedAutonomous != null;
            ctx.Check("de.allowance.setup", wired, "allowance services and the German autonomous label available",
                wired ? "ok" : "services " + (service != null && parties != null) + ", label " + (expectedAutonomous != null));
            if (!wired)
            {
                yield break;
            }

            AllowanceSettings settings = AllowanceSettings.Current;
            bool enabled = settings.Enabled;
            int defaultWeekly = settings.DefaultPercent;
            Hero leader = CompanionFixture.Hire(ctx, "DE2");
            try
            {
                if (!CompanionFixture.CheckJoined(ctx, leader, "DE2"))
                {
                    yield break;
                }

                bool created = parties.CreatePartyFor(leader);
                ctx.Check("de.allowance.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
                if (!created)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(1);
                PartyBase leaderParty = leader.PartyBelongedTo?.Party;
                if (leaderParty == null || !HeroEligibility.IsOwnPartyLeader(leader))
                {
                    ctx.Check("de.allowance.eligible", false, "the companion leads an own party", "no party or not eligible");
                    yield break;
                }

                settings.Enabled = true;
                settings.DefaultPercent = 10;
                Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<ClanState>(), 0);
                GauntletClanScreen screen = null;
                GauntletLayer layer = null;
                for (int tick = 0; tick < 60 && screen == null; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    GauntletClanScreen top = ScreenManager.TopScreen as GauntletClanScreen;
                    layer = top == null ? null : top.Layers.OfType<GauntletLayer>().FirstOrDefault(l => l.UIContext != null && l.UIContext.Root != null);
                    if (top != null && top._dataSource != null && layer != null)
                    {
                        screen = top;
                    }
                }

                ctx.Check("de.allowance.clan-screen", screen != null, "GauntletClanScreen on top with a data source and layer",
                    screen != null ? "ok" : "top " + ScreenManager.TopScreen);
                if (screen == null)
                {
                    yield break;
                }

                screen._dataSource.SelectParty(leaderParty);
                Widget root = layer.UIContext.Root;
                for (int tick = 0; tick < 15 && root.FindChild(AllowancePanelLayout.PanelId, true) == null; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                }

                yield return ScenarioStep.Ticks(3);
                AllowancePanelLayout.Check(ctx, "de.allowance.", root, expectedAutonomous);
                // No account yet: the panel shows the default percentage (10, set above) and nothing reserved.
                AllowancePanelLayout.CheckTexts(ctx, "de.allowance.", root, true, settings.DefaultPercent, service.WeeklyIncomeBasis, 0);
                foreach (ScenarioStep step in ctx.Screenshot("de-allowance-panel"))
                {
                    yield return step;
                }
            }
            finally
            {
                if (Game.Current != null && Game.Current.GameStateManager.ActiveState is ClanState)
                {
                    Game.Current.GameStateManager.PopState(0);
                }

                settings.Enabled = enabled;
                settings.DefaultPercent = defaultWeekly;
                if (leader != null)
                {
                    service.RemoveAccount(leader);
                    MobileParty party = leader.PartyBelongedTo;
                    if (party != null && party != MobileParty.MainParty)
                    {
                        DestroyPartyAction.Apply(null, party);
                    }

                    // The companion itself is removed by the caller's finally only for its own hero; this one goes here.
                    if (leader.Clan == Clan.PlayerClan)
                    {
                        RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, leader);
                    }
                }
            }

            bool cleaned = leader == null || (leader.Clan != Clan.PlayerClan && leader.PartyBelongedTo == null);
            ctx.Check("de.allowance.cleanup", cleaned, "the hired companion is no longer in the clan and its party is gone",
                cleaned ? "ok" : "clan " + leader.Clan + ", party " + leader.PartyBelongedTo);
        }

        internal static string Lookup(Dictionary<string, string> map, string key)
        {
            string value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        /// <summary>
        /// Null when the text renders on one line within the widget's width, else what was seen. Reads the widget's internal Text
        /// (LineCount, Width) by reflection; unreadable = a problem, so a changed engine cannot pass silently.
        /// </summary>
        internal static string TextFitProblem(TextWidget widget)
        {
            FieldInfo field = typeof(TextWidget).GetField("_text", BindingFlags.Instance | BindingFlags.NonPublic);
            object text = field == null ? null : field.GetValue(widget);
            if (text == null)
            {
                return "TextWidget._text not readable";
            }

            PropertyInfo lines = text.GetType().GetProperty("LineCount");
            PropertyInfo width = text.GetType().GetProperty("Width");
            if (lines == null || width == null)
            {
                return "Text.LineCount/Width not readable";
            }

            int lineCount = Convert.ToInt32(lines.GetValue(text, null));
            float textWidth = Convert.ToSingle(width.GetValue(text, null));
            return lineCount <= 1 && textWidth <= widget.Size.X + 0.5f
                ? null : "lines " + lineCount + ", text width " + textWidth + ", widget width " + widget.Size.X;
        }

        /// <summary>The text of the first TextWidget below the button, or null.</summary>
        private static string VisibleText(Widget button)
        {
            TextWidget text = button.GetAllChildrenOfTypeRecursive<TextWidget>(t => t.IsRecursivelyVisible()).FirstOrDefault();
            return text == null ? null : text.Text;
        }

        // Module folder = two levels above CompanionSuite.dll (<module>\bin\Win64_Shipping_Client\CompanionSuite.dll).
        internal static Dictionary<string, string> ReadGermanXml(IScenarioContext ctx)
        {
            try
            {
                string dll = typeof(CompanionSuiteBehavior).Assembly.Location;
                DirectoryInfo module = new FileInfo(dll).Directory.Parent.Parent;
                string path = Path.Combine(module.FullName, "ModuleData", "Languages", "DE", "CompanionSuite_strings_de.xml");
                ctx.Log("German XML: " + path);
                if (!File.Exists(path))
                {
                    return null;
                }

                var doc = new XmlDocument();
                doc.Load(path);
                var result = new Dictionary<string, string>();
                foreach (XmlNode node in doc.SelectNodes("//strings/string"))
                {
                    result[node.Attributes["id"].Value] = node.Attributes["text"].Value;
                }

                return result;
            }
            catch (Exception ex)
            {
                ctx.Log("reading the German XML failed: " + ex.Message);
                return null;
            }
        }
    }
}
