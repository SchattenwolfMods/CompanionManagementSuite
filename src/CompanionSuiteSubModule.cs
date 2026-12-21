using System;
using TaleWorlds.Core;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Config;
using CompanionSuite.Diagnostics;
using CompanionSuite.Persistence;
using CompanionSuite.UI;

namespace CompanionSuite
{
    /// <summary>
    /// Module entry point. Slice 0 wires up the campaign behavior that owns companion profiles;
    /// equip/development/party-role/task automation are added in later slices.
    /// </summary>
    public class CompanionSuiteSubModule : MBSubModuleBase
    {
        private const string ModuleVersion =
            "0.6.0 (equip, party roles, development, governors, building, clan parties, lord gear)";

        // Rising-edge latch so holding the combo opens the roster once, not every tick.
        private bool _rosterHotkeyDown;
        private InventoryOpenListener _inventoryListener;
        private AutoEquipService _equipService;
        private PartyRoleService _roleService;
        private DevelopmentService _developmentService;
        private CompanionSuiteBehavior _behavior;

        // Settle time on the map before the session start runs, so the chat line is not dropped while the
        // screen is still fading in. Real time, not frames: frame rate varies a lot while a save opens.
        private const int SessionStartSettleMs = 1500;
        private int _mapReadySince;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            SuiteLog.Start(ModuleVersion, SuiteBuildInfo.Commit, ModuleList.LoadedIds());

            // Mixins must be registered before any screen is built, hence at module load.
            UiExtensionBridge.Register();
        }

        protected override void OnSubModuleUnloaded()
        {
            SuiteLog.Stop();
            base.OnSubModuleUnloaded();
        }

        public override void OnGameInitializationFinished(Game game)
        {
            base.OnGameInitializationFinished(game);
            SettingsBridge.ResetChangeTracking();
            SuiteLog.DayProvider = () => (int)CampaignTime.Now.ToDays;
            SuiteLog.ResetSkips();
            SuiteLog.Section("Game initialization finished");
            SuiteLog.Kv("game type", game?.GameType?.GetType().Name);

            // Register here, not in InitializeGameStarter: at that point the game is still being
            // constructed and Game.Current is not set yet, so the listener was silently never hooked
            // up and the inventory-open pass never ran.
            RegisterInventoryListener(game);
            SettingsBridge.Apply();
            SuiteLog.EndSection();

            // No chat lines on load (T-0622); errors still reach the chat through their own paths.
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            if (Campaign.Current == null)
            {
                return;
            }

            // Alt+A, not Alt+C: vanilla fires its own map shortcuts (C = character screen) without
            // checking whether Alt is held, so any modifier combo over a bound letter opens both screens.
            bool combo = Input.IsKeyDown(InputKey.LeftAlt) && Input.IsKeyDown(InputKey.A);
            // The context check (map active or roster already open to toggle it; no mission, loading, saving,
            // conversation, escape menu or time-locking overlay) is the same one Open() applies.
            if (combo && !_rosterHotkeyDown && UI.Gauntlet.RosterGauntletScreen.IsHotkeyContext()
                && !InformationManager.IsAnyInquiryActive())
            {
                SuiteLog.Line("hotkey Alt+A - opening companion roster");
                UI.Gauntlet.RosterGauntletScreen.Open();
            }

            _rosterHotkeyDown = combo;

            // Session start: the first application tick with the campaign on the map (character creation
            // done). Chosen over an hourly campaign tick because it also fires while the game is paused,
            // which is how a save usually opens; the cost is one bool test per frame until it has run.
            // _behavior belongs to the campaign being built/loaded, so a reloaded session starts afresh.
            if (_behavior != null && !_behavior.SessionStartDone)
            {
                if (!IsOnMap() || TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive)
                {
                    _mapReadySince = 0;
                }
                else if (_mapReadySince == 0)
                {
                    _mapReadySince = Environment.TickCount | 1;
                }
                else if (unchecked(Environment.TickCount - _mapReadySince) >= SessionStartSettleMs)
                {
                    _behavior.RunSessionStart();
                }
            }
        }

        public override void OnGameEnd(Game game)
        {
            _behavior = null;
            _mapReadySince = 0;
            base.OnGameEnd(game);
        }

        private static bool IsOnMap()
        {
            var stateManager = Game.Current?.GameStateManager;
            return stateManager != null && stateManager.ActiveState is MapState;
        }

        protected override void InitializeGameStarter(Game game, IGameStarter gameStarterObject)
        {
            base.InitializeGameStarter(game, gameStarterObject);
            if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter campaignStarter)
            {
                AddBehaviors(campaignStarter);

                // Replaces vanilla's random draw from the lord equipment templates with a role-scored
                // pick. Extends the vanilla model, so its behaviour stays available as the fallback.
                campaignStarter.AddModel(new RoleAwareEquipmentSelectionModel());
                SuiteLog.Line("role-aware lord equipment model registered");

                // Steers AI troop upgrades of plan-managed parties. Decorates whatever upgrade model is registered
                // before it (vanilla or NavalDLC's), so the wrapped type in the log proves the load order.
                var upgradeModel = new PlanAwareTroopUpgradeModel();
                campaignStarter.AddModel<TaleWorlds.CampaignSystem.ComponentInterfaces.PartyTroopUpgradeModel>(upgradeModel);
                SuiteLog.Line("plan-aware troop upgrade model registered, wraps "
                    + (upgradeModel.WrappedModelTypeName ?? "(unknown)"));

                // Stops vanilla's AI recruiting for plan-managed parties (the MusterRecruiter buys the planned troops instead).
                var volunteerModel = new PlanAwareVolunteerModel();
                campaignStarter.AddModel<TaleWorlds.CampaignSystem.ComponentInterfaces.VolunteerModel>(volunteerModel);
                if (SuiteServices.MusterRecruiter != null)
                {
                    SuiteServices.MusterRecruiter.VolunteerModel = volunteerModel;
                }

                SuiteLog.Line("plan-aware volunteer model registered, wraps "
                    + (volunteerModel.WrappedModelTypeName ?? "(unknown)"));
            }
        }

        private void AddBehaviors(CampaignGameStarter campaignStarter)
        {
            // Single registration seam; later slices add their behaviors alongside this one.
            var behavior = new CompanionSuiteBehavior();
            _behavior = behavior;
            campaignStarter.AddBehavior(behavior);

            var applier = new EquipApplier(new ArmorSelector(), new WeaponSelector());
            _equipService = new AutoEquipService(behavior, applier);
            _roleService = new PartyRoleService(behavior);
            _developmentService = new DevelopmentService(behavior, new DevelopmentApplier());
            SuiteServices.EquipService = _equipService;
            SuiteServices.RoleService = _roleService;
            SuiteServices.DevelopmentService = _developmentService;
            SuiteServices.GovernorService = new GovernorService(behavior);
            SuiteServices.ClanPartyService = new ClanPartyService(behavior);
            campaignStarter.AddBehavior(new AutoBuildBehavior());
            var allowanceBehavior = new AllowanceBehavior();
            campaignStarter.AddBehavior(allowanceBehavior);
            SuiteServices.AllowanceService = new AllowanceService(allowanceBehavior);
            SuiteServices.LeaderSetupService = new LeaderSetupService(behavior, SuiteServices.AllowanceService);
            var shopping = new LeaderShoppingService(
                behavior,
                SuiteServices.AllowanceService,
                new MarketGateway(),
                new LeaderEquipApplier(),
                new Shopping.ShoppingPlanner(),
                _equipService);
            allowanceBehavior.Shopping = shopping;
            allowanceBehavior.Profiles = behavior;
            var mainPartyShopping = new MainPartyShoppingService(behavior, _equipService, shopping, SuiteServices.AllowanceService);
            allowanceBehavior.MainPartyShopping = mainPartyShopping;
            SuiteServices.MainPartyShoppingService = mainPartyShopping;
            SuiteServices.AwayEquipService = new AwayEquipService(behavior, _equipService, applier, shopping);
            var troopTree = new CultureTroopTree();
            SuiteServices.MusterService = new MusterService(allowanceBehavior, troopTree, new MusterPresetStore(troopTree));
            var recruiter = new MusterRecruiter();
            allowanceBehavior.Recruiter = recruiter;
            SuiteServices.MusterRecruiter = recruiter;
            var releaser = new MusterReleaser();
            allowanceBehavior.Releaser = releaser;
            SuiteServices.MusterReleaser = releaser;
            SuiteServices.ShoppingService = shopping;
            var tripService = new TripService(allowanceBehavior, new PartyTripController());
            allowanceBehavior.Trips = tripService;
            recruiter.Trips = tripService;
            SuiteServices.TripService = tripService;
            LeaderDialogs.Register(campaignStarter);
            SuiteLog.Line("behaviors registered; equip, role, development and governor services ready");
        }

        /// <summary>
        /// Hook the automatic passes onto the inventory screen opening. Re-registering on a new
        /// campaign replaces the previous listener so a reloaded session never accumulates duplicates.
        /// </summary>
        private void RegisterInventoryListener(Game game)
        {
            var stateManager = game?.GameStateManager;
            if (stateManager == null || _equipService == null || _roleService == null)
            {
                SuiteLog.Warn("inventory listener NOT registered - "
                    + (stateManager == null ? "no game state manager" : "services not created (not a campaign?)")
                    + "; the automatic pass will not run");
                return;
            }

            if (_inventoryListener != null)
            {
                stateManager.UnregisterListener(_inventoryListener);
            }

            _inventoryListener = new InventoryOpenListener(_equipService, _roleService, _developmentService);
            stateManager.RegisterListener(_inventoryListener);
            SuiteLog.Line("inventory listener registered - automatic passes will run when the inventory opens");
        }
    }
}
