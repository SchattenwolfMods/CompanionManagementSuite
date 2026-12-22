using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CompanionSuite.Allowance;
using TaleWorlds.GauntletUI.BaseTypes;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// Geometry and consistency checks of the allowance panel in Clan > Parties, shared by the English
    /// (AllowancePanelScenario) and the German (DetailDeScenario) scenario. Widgets are found by the ids of
    /// GUI/Prefabs/CompanionSuiteAllowancePanel.xml; the layer root is the screen (its Size is the resolution).
    /// </summary>
    internal static class AllowancePanelLayout
    {
        internal const string PanelId = "CmsAllowancePanel";
        internal const string WageParentId = "PartiesWageCapParent";

        // Tolerance of the rect and column comparisons, in pixels.
        private const float Tolerance = 2f;

        // Income percent per slider step (the Clan panel slider runs 0..AllowanceAccount.MaxPercent in steps of 1).
        private const int PercentPerStep = 1;

        /// <summary>
        /// Checks (ids are <paramref name="prefix"/> + name): every widget of the block lies fully inside the screen and above the
        /// vanilla bottom band of the Clan screen content frame (MarginBottom 75 at 1080p in vanilla ClanScreen.xml; scaled with the
        /// screen height), no row sticks out of the right pane, the slider
        /// has the left edge and width of the vanilla wage slider, the slider position matches the displayed weekly amount and
        /// the thumb sits where the position says, and the autonomous label has the expected text.
        /// </summary>
        internal static void Check(IScenarioContext ctx, string prefix, Widget root, string expectedAutonomousLabel)
        {
            Widget panel = root?.FindChild(PanelId, true);
            if (panel == null)
            {
                ctx.Check(prefix + "panel-found", false, PanelId + " in the Clan widget tree", "missing");
                return;
            }

            // The screen is the render size (the root's suggested size); root.Size is that value times the UI scale.
            float screenW = root.SuggestedWidth;
            float screenH = root.SuggestedHeight;
            float scale = root.Context.Scale;
            float bottomLimit = screenH - 75f * scale;
            float rightLimit = panel.GlobalPosition.X + panel.Size.X;
            var named = new List<KeyValuePair<string, Widget>>
            {
                Pair("header", panel.FindChild("CmsAllowanceTitle", true)),
                Pair("autonomous-row", panel.FindChild("CmsAutonomousLabel", true)?.ParentWidget),
                Pair("amount-row", panel.FindChild("CmsAmountRow", true)),
                Pair("slider", panel.FindChild("CmsAllowanceSlider", true)),
                Pair("treasury-checkbox", panel.FindChild("CmsTreasuryBox", true)),
                Pair("treasury-label", panel.FindChild("CmsTreasuryLabel", true)),
                Pair("balance-row", panel.FindChild("CmsBalanceRow", true)),
                Pair("balance-text", panel.FindChild("CmsBalanceText", true)),
                Pair("release-row", panel.FindChild("CmsReleaseRow", true)),
                Pair("release-button", panel.FindChild("CmsReleaseButton", true)),
                Pair("autonomous-off-text", panel.FindChild("CmsAutonomousGlobalOffText", true)),
                Pair("shops-row", panel.FindChild("CmsShopsLabel", true)?.ParentWidget),
                Pair("send-button", panel.FindChild("CmsSendToMarketButton", true)),
            };

            // The reservation rows are hidden while the treasury option is on; every other widget must be visible.
            var mayHide = new HashSet<string> { "balance-row", "balance-text", "release-row", "release-button", "autonomous-off-text" };
            var problems = new List<string>();
            foreach (KeyValuePair<string, Widget> entry in named)
            {
                Widget w = entry.Value;
                if (w == null)
                {
                    problems.Add(entry.Key + " missing");
                    continue;
                }

                if (!w.IsRecursivelyVisible())
                {
                    if (!mayHide.Contains(entry.Key))
                    {
                        problems.Add(entry.Key + " not visible");
                    }

                    continue;
                }

                float left = w.GlobalPosition.X;
                float top = w.GlobalPosition.Y;
                float right = left + w.Size.X;
                float bottom = top + w.Size.Y;
                if (left < -0.5f || top < -0.5f || right > screenW + 0.5f || right > rightLimit + 1f || bottom > bottomLimit + 0.5f)
                {
                    problems.Add(entry.Key + " rect " + Rect(w) + " outside 0,0.." + System.Math.Min(screenW, rightLimit).ToString("0") + "," + bottomLimit.ToString("0"));
                }
            }

            ctx.Check(prefix + "inside-screen", problems.Count == 0,
                "every widget of the block is visible and lies inside the " + screenW.ToString("0") + "x" + screenH.ToString("0")
                + " screen, above the vanilla bottom band (bottom <= " + bottomLimit.ToString("0") + ")",
                problems.Count == 0 ? "ok" : string.Join("; ", problems));

            // The reservation tooltip overlay covers its whole row (fixed height, not inflated), so hovering the text shows it.
            Widget balanceRow = panel.FindChild("CmsBalanceRow", true);
            Widget balanceHint = panel.FindChild("CmsBalanceHint", true);
            Widget balanceText = panel.FindChild("CmsBalanceText", true);
            if (balanceRow != null && balanceRow.IsRecursivelyVisible())
            {
                bool covers = balanceHint != null && balanceText != null && balanceRow.Size.Y > 0f
                    && System.Math.Abs(balanceHint.GlobalPosition.X - balanceRow.GlobalPosition.X) <= Tolerance
                    && System.Math.Abs(balanceHint.GlobalPosition.Y - balanceRow.GlobalPosition.Y) <= Tolerance
                    && System.Math.Abs(balanceHint.Size.X - balanceRow.Size.X) <= Tolerance
                    && System.Math.Abs(balanceHint.Size.Y - balanceRow.Size.Y) <= Tolerance
                    && balanceText.GlobalPosition.X + balanceText.Size.X <= balanceHint.GlobalPosition.X + balanceHint.Size.X + Tolerance
                    && balanceText.GlobalPosition.Y + balanceText.Size.Y <= balanceHint.GlobalPosition.Y + balanceHint.Size.Y + Tolerance;
                ctx.Check(prefix + "balance-hint-covers-row", covers,
                    "the reservation tooltip overlay has the rect of its row and the text lies inside it",
                    "row " + (balanceRow == null ? "missing" : Rect(balanceRow)) + ", hint " + (balanceHint == null ? "missing" : Rect(balanceHint))
                    + ", text " + (balanceText == null ? "missing" : Rect(balanceText)));
            }

            // Same column as the vanilla wage slider directly above.
            Widget wage = root.FindChild(WageParentId, true);
            if (wage == null || !wage.IsRecursivelyVisible())
            {
                ctx.Check(prefix + "slider-column", false, "the vanilla wage slider parent " + WageParentId + " is visible to compare columns with",
                    wage == null ? "missing" : "not visible");
                wage = null;
            }

            SliderWidget vanilla = wage?.GetAllChildrenOfTypeRecursive<SliderWidget>(s => true).FirstOrDefault();
            SliderWidget ours = panel.FindChild("CmsAllowanceSlider", true) as SliderWidget;
            if (wage == null)
            {
                // already reported above
            }
            else if (vanilla == null || ours == null)
            {
                ctx.Check(prefix + "slider-column", false, "our slider has the left edge and width of the vanilla wage slider",
                    "vanilla " + (vanilla == null ? "missing" : "found") + ", ours " + (ours == null ? "missing" : "found"));
            }
            else
            {
                bool same = System.Math.Abs(ours.GlobalPosition.X - vanilla.GlobalPosition.X) <= Tolerance
                    && System.Math.Abs(ours.Size.X - vanilla.Size.X) <= Tolerance;
                ctx.Check(prefix + "slider-column", same, "slider left and width equal the vanilla wage slider's (tolerance " + Tolerance + " px)",
                    "ours x " + ours.GlobalPosition.X.ToString("0.0") + " w " + ours.Size.X.ToString("0.0")
                    + ", vanilla x " + vanilla.GlobalPosition.X.ToString("0.0") + " w " + vanilla.Size.X.ToString("0.0"));
            }

            // Slider position, displayed amount and thumb agree.
            TextWidget amountText = panel.FindChild("CmsAmountText", true) as TextWidget;
            Widget handle = ours?.FindChild("SliderHandle", true);
            if (ours == null || amountText == null || handle == null)
            {
                ctx.Check(prefix + "slider-matches-amount", false, "slider, amount text and thumb found",
                    "slider " + (ours != null) + ", amount text " + (amountText != null) + ", thumb " + (handle != null));
            }
            else
            {
                Match digits = Regex.Match(amountText.Text ?? string.Empty, "\\d+");
                int shown = digits.Success ? int.Parse(digits.Value, CultureInfo.InvariantCulture) : -1;
                int fromSlider = ours.ValueInt * PercentPerStep;
                ctx.Check(prefix + "slider-matches-amount", shown == fromSlider,
                    "slider ValueInt == the income percentage in the text (first number)",
                    "ValueInt " + ours.ValueInt + " -> " + fromSlider + ", text '" + amountText.Text + "'");

                float travel = ours.Size.X - handle.Size.X;
                float expected = ours.MaxValueInt <= 0 ? 0f : (float)ours.ValueInt / ours.MaxValueInt;
                float actual = travel <= 0f ? 0f : (handle.GlobalPosition.X - ours.GlobalPosition.X) / travel;
                float tolerancePx = 2f * scale;
                float expectedX = ours.GlobalPosition.X + expected * travel + handle.Size.X / 2f;
                float actualX = handle.GlobalPosition.X + handle.Size.X / 2f;
                ctx.Check(prefix + "thumb-at-value", System.Math.Abs(actualX - expectedX) <= tolerancePx,
                    "thumb center sits at ValueInt/MaxValueInt of the track (tolerance " + tolerancePx.ToString("0.0") + " px)",
                    "ValueInt " + ours.ValueInt + "/" + ours.MaxValueInt + ", expected center x " + expectedX.ToString("0.0") + ", thumb at " + actualX.ToString("0.0"));
                int expectedMax = AllowanceAccount.MaxPercent / PercentPerStep;
                ctx.Check(prefix + "slider-max", ours.MaxValueInt == expectedMax, "slider MaxValueInt == " + expectedMax,
                    "MaxValueInt " + ours.MaxValueInt);
            }

            TextWidget autonomous = panel.FindChild("CmsAutonomousLabel", true) as TextWidget;
            ctx.Check(prefix + "autonomous-label", autonomous != null && autonomous.Text == expectedAutonomousLabel,
                "autonomous label reads '" + expectedAutonomousLabel + "'", autonomous == null ? "missing" : "'" + autonomous.Text + "'");
        }

        /// <summary>
        /// Checks the amount and reservation lines against the expected English or German wording (T-0682): "P % of income
        /// (about-equal sign) A per week" or "P % of income (no surplus)", and "Reserved: B (still in your purse)". "~" is accepted in place of
        /// the about-equal sign (the string tables may switch to it if the font lacks the glyph).
        /// </summary>
        internal static void CheckTexts(IScenarioContext ctx, string prefix, Widget root, bool german, int percent, int weeklyBasis, int balance)
        {
            Widget panel = root?.FindChild(PanelId, true);
            TextWidget amountText = panel?.FindChild("CmsAmountText", true) as TextWidget;
            TextWidget balanceText = panel?.FindChild("CmsBalanceText", true) as TextWidget;
            string expectedAmount = ExpectedAmountText(german, percent, weeklyBasis);
            string shownAmount = amountText?.Text?.Replace("~", "\u2248");
            ctx.Check(prefix + "amount-text", shownAmount == expectedAmount,
                "amount line reads '" + expectedAmount + "' (percent " + percent + ", basis " + weeklyBasis + "/week)",
                amountText == null ? "missing" : "'" + amountText.Text + "'");

            string expectedBalance = german
                ? "Reserviert: " + balance + " (noch in deiner Kasse)"
                : "Reserved: " + balance + " (still in your purse)";
            ctx.Check(prefix + "reserved-text", balanceText != null && balanceText.Text == expectedBalance,
                "reservation line reads '" + expectedBalance + "'", balanceText == null ? "missing" : "'" + balanceText.Text + "'");
        }

        /// <summary>The amount line the mod should show for this percentage and basis.</summary>
        internal static string ExpectedAmountText(bool german, int percent, int weeklyBasis)
        {
            if (weeklyBasis <= 0)
            {
                return german ? percent + " % des Einkommens (kein \u00dcberschuss)" : percent + " % of income (no surplus)";
            }

            int amount = AllowanceIncome.AmountFor(percent, weeklyBasis);
            return german
                ? percent + " % des Einkommens \u2248 " + amount + " pro Woche"
                : percent + " % of income \u2248 " + amount + " per week";
        }

        private static KeyValuePair<string, Widget> Pair(string name, Widget widget)
        {
            return new KeyValuePair<string, Widget>(name, widget);
        }

        private static string Rect(Widget w)
        {
            return w.GlobalPosition.X.ToString("0") + "," + w.GlobalPosition.Y.ToString("0") + " " + w.Size.X.ToString("0") + "x" + w.Size.Y.ToString("0");
        }
    }
}
