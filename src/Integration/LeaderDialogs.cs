using System;
using CompanionSuite.Allowance;
using CompanionSuite.Diagnostics;
using CompanionSuite.Trips;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Dialog orders for party leaders of the player's clan (slice A3): ask about the allowance, send the
    /// leader to the market, hand the allowance back. The player lines hang on <c>hero_main_options</c> like
    /// vanilla's companion lines and show only when the conversation hero is a leader of a clan party other
    /// than the main party and the allowance feature is on. The condition and action methods are public so a
    /// test rig can evaluate and run them without the conversation UI.
    /// </summary>
    public static class LeaderDialogs
    {
        private const string OptionsToken = "hero_main_options";
        private const string BackToken = "lord_pretalk";
        private const string CloseToken = "close_window";
        private const string AllowanceAnswerToken = "cms_allowance_answer";
        private const string SendAnswerToken = "cms_send_answer";
        private const string HandBackAnswerToken = "cms_handback_answer";

        // The outcome of the last send order, read by the NPC answer lines of the same conversation turn.
        private static TripResult _lastSend;

        /// <summary>Adds the player and NPC lines; call once per campaign start.</summary>
        public static void Register(CampaignGameStarter starter)
        {
            // a) Ask about the allowance.
            starter.AddPlayerLine("cms_ask_allowance", OptionsToken, AllowanceAnswerToken,
                "{=CMS_Trip_AskAllowance}Ask about your allowance.", CanShowAllowanceLine, null, 100);
            starter.AddDialogLine("cms_allowance_answer_unlimited", AllowanceAnswerToken, BackToken,
                "{=CMS_Trip_AllowanceAnswerUnlimited}I draw on the clan purse as I need, and I never go below your reserve.",
                () => AnswerKind() == 2, null, 120);
            starter.AddDialogLine("cms_allowance_answer_set", AllowanceAnswerToken, BackToken,
                "{=CMS_Trip_AllowanceAnswerSet}I have {BALANCE} denars set aside, and {AMOUNT} more come every week.",
                () => AnswerKind() == 1 && SetAnswerVariables(), null, 110);
            starter.AddDialogLine("cms_allowance_answer_balance", AllowanceAnswerToken, BackToken,
                "{=CMS_Trip_AllowanceAnswerBalanceOnly}I have {BALANCE} denars set aside, but nothing more comes in.",
                () => AnswerKind() == 3 && SetAnswerVariables(), null, 115);
            starter.AddDialogLine("cms_allowance_answer_none", AllowanceAnswerToken, BackToken,
                "{=CMS_Trip_AllowanceAnswerNone}I have no allowance to spend.",
                () => true, null, 100);

            // b) Go to the market.
            starter.AddPlayerLine("cms_send_market", OptionsToken, SendAnswerToken,
                "{=CMS_Trip_SendOrder}Go to the market and buy better gear.", CanShowSendLine, OnSendOrdered, 100);
            starter.AddDialogLine("cms_send_answer_here", SendAnswerToken, CloseToken,
                "{=CMS_Trip_SendHere}We are in {TOWN} already. I'll look around the market now.",
                () => _lastSend != null && _lastSend.Started && _lastSend.ArrivedAtOnce && SetTownVariable(), null, 130);
            starter.AddDialogLine("cms_send_answer_ok", SendAnswerToken, CloseToken,
                "{=CMS_Trip_SendOk}Understood. I'll head for {TOWN} and see what the market has.",
                () => _lastSend != null && _lastSend.Started && SetTownVariable(), null, 120);
            starter.AddDialogLine("cms_send_answer_refused", SendAnswerToken, BackToken,
                "{=CMS_Trip_SendRefused}I can't do that now: {REASON}.",
                () => SetReasonVariable(), null, 100);

            // c) Hand the allowance back.
            starter.AddPlayerLine("cms_hand_back", OptionsToken, HandBackAnswerToken,
                "{=CMS_Trip_HandBackOrder}Hand your allowance back to the clan purse.", CanShowHandBackLine, OnHandBackOrdered, 100);
            starter.AddDialogLine("cms_hand_back_answer", HandBackAnswerToken, BackToken,
                "{=CMS_Trip_HandBackDone}Done. The {AMOUNT} denars I had set aside are back with the clan.",
                () => true, null, 100);
        }

        #region Conditions and actions (public for the rig)

        /// <summary>True when the hero leads a party of the player's clan other than the main party.</summary>
        public static bool IsClanPartyLeader(Hero hero)
        {
            try
            {
                return hero != null
                    && HeroEligibility.IsOwnPartyLeader(hero)
                    && hero.PartyBelongedTo != MobileParty.MainParty;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("dialog leader check", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
                return false;
            }
        }

        /// <summary>The allowance and the market line show for such a leader while the allowance feature is on.</summary>
        public static bool ShouldShowAllowanceLine(Hero hero)
        {
            return AllowanceSettings.Current.Enabled && IsClanPartyLeader(hero);
        }

        public static bool ShouldShowSendLine(Hero hero)
        {
            return ShouldShowAllowanceLine(hero);
        }

        /// <summary>The hand-back line additionally needs something set aside.</summary>
        public static bool ShouldShowHandBackLine(Hero hero)
        {
            try
            {
                AllowanceAccount account;
                return ShouldShowAllowanceLine(hero)
                    && SuiteServices.AllowanceService != null
                    && SuiteServices.AllowanceService.TryGetAccount(hero, out account)
                    && account.Balance > 0;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("dialog hand back check", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
                return false;
            }
        }

        /// <summary>The "send to market" order of the dialog line; null when the trip service is unavailable.</summary>
        public static TripResult SendOrder(Hero hero)
        {
            return SuiteServices.TripService?.SendToMarket(hero);
        }

        /// <summary>The "hand back" order of the dialog line: ledger to 0. Returns the amount handed back (0 if none).</summary>
        public static int HandBackOrder(Hero hero)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            AllowanceAccount account;
            if (service == null || !service.TryGetAccount(hero, out account))
            {
                return 0;
            }

            int amount = account.HandBack();
            service.Save(hero, account);
            SuiteLog.Decision("allowance", hero.Name.ToString(), "dialog order", "hand back balance",
                "balance " + amount, "balance 0");
            SuiteLog.Count("allowance", ProofOutcome.Changed);
            return amount;
        }

        #endregion

        private static bool CanShowAllowanceLine()
        {
            return ShouldShowAllowanceLine(Hero.OneToOneConversationHero);
        }

        private static bool CanShowSendLine()
        {
            return ShouldShowSendLine(Hero.OneToOneConversationHero);
        }

        private static bool CanShowHandBackLine()
        {
            return ShouldShowHandBackLine(Hero.OneToOneConversationHero);
        }

        private static void OnSendOrdered()
        {
            try
            {
                SuiteLog.UiClick("dialog", "send to market (" + (Hero.OneToOneConversationHero != null ? Hero.OneToOneConversationHero.Name.ToString() : "no hero") + ")");
                _lastSend = SendOrder(Hero.OneToOneConversationHero);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("dialog send to market", ex);
                SuiteLog.Count("trip", ProofOutcome.Failed);
                _lastSend = TripResult.Refused(TripRefusal.Error);
            }
        }

        private static void OnHandBackOrdered()
        {
            try
            {
                SuiteLog.UiClick("dialog", "hand back allowance (" + (Hero.OneToOneConversationHero != null ? Hero.OneToOneConversationHero.Name.ToString() : "no hero") + ")");
                MBTextManager.SetTextVariable("AMOUNT", HandBackOrder(Hero.OneToOneConversationHero));
            }
            catch (Exception ex)
            {
                SuiteLog.Error("dialog hand back", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
            }
        }

        // 0 = no allowance, 1 = weekly amount (and balance), 2 = unlimited, 3 = balance only (weekly amount 0).
        private static int AnswerKind()
        {
            try
            {
                AllowanceAccount account;
                if (SuiteServices.AllowanceService == null
                    || !SuiteServices.AllowanceService.TryGetAccount(Hero.OneToOneConversationHero, out account))
                {
                    return 0;
                }

                if (account.Unlimited)
                {
                    return 2;
                }

                // A percentage without a surplus brings in nothing: answer as "nothing more comes in".
                if (SuiteServices.AllowanceService.WeeklyAmountFor(account.Percent) > 0)
                {
                    return 1;
                }

                return account.Balance > 0 ? 3 : 0;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("dialog allowance answer", ex);
                SuiteLog.Count("allowance", ProofOutcome.Failed);
                return 0;
            }
        }

        private static bool SetAnswerVariables()
        {
            AllowanceAccount account;
            if (!SuiteServices.AllowanceService.TryGetAccount(Hero.OneToOneConversationHero, out account))
            {
                return false;
            }

            MBTextManager.SetTextVariable("BALANCE", account.Balance);
            MBTextManager.SetTextVariable("AMOUNT", SuiteServices.AllowanceService.WeeklyAmountFor(account.Percent));
            return true;
        }

        private static bool SetTownVariable()
        {
            MBTextManager.SetTextVariable("TOWN", _lastSend.TownName ?? string.Empty);
            return true;
        }

        private static bool SetReasonVariable()
        {
            TextObject reason = PlayerMessages.TripRefusalText(
                _lastSend != null ? _lastSend.Refusal : TripRefusal.Error, _lastSend?.TownName);
            MBTextManager.SetTextVariable("REASON", reason);
            return true;
        }
    }
}
