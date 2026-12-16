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

        // Gold per slider step (ClanPartyAllowanceMixin.GoldPerStep, internal to the mod assembly).
        private const int GoldPerStep = 500;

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

            float screenW = root.Size.X;
            float screenH = root.Size.Y;
            float scale = screenH / 1080f;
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
                Pair("autonomous-off-text", panel.FindChild("CmsAutonomousGlobalOffText", true)),
                Pair("shops-row", panel.FindChild("CmsShopsLabel", true)?.ParentWidget),
                Pair("send-button", panel.FindChild("CmsSendToMarketButton", true)),
            };

            // The balance row is hidden while the treasury option is on; every other widget must be visible.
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
                    if (entry.Key != "balance-row" && entry.Key != "autonomous-off-text")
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
                int fromSlider = ours.ValueInt * GoldPerStep;
                ctx.Check(prefix + "slider-matches-amount", shown == fromSlider,
                    "slider ValueInt * 500 == the weekly amount in the text",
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
                int expectedMax = AllowanceAccount.MaxWeeklyAmount / GoldPerStep;
                ctx.Check(prefix + "slider-max", ours.MaxValueInt == expectedMax, "slider MaxValueInt == " + expectedMax,
                    "MaxValueInt " + ours.MaxValueInt);
            }

            TextWidget autonomous = panel.FindChild("CmsAutonomousLabel", true) as TextWidget;
            ctx.Check(prefix + "autonomous-label", autonomous != null && autonomous.Text == expectedAutonomousLabel,
                "autonomous label reads '" + expectedAutonomousLabel + "'", autonomous == null ? "missing" : "'" + autonomous.Text + "'");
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
