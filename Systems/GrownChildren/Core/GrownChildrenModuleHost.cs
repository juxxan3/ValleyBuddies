using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Single lifecycle host for all Systems/GrownChildren services.
/// Centralizes initialization, save-load, day start/end, save hooks, tick updates,
/// world change hooks, live config cancellation, and custom menu recognition
/// while preserving the exact v8.0.0 execution order.
/// </summary>
public sealed class GrownChildrenModuleHost
{
    public static GrownChildrenModuleHost Instance { get; } = new();

    private bool _externalTerritoryHooksRegistered;

    private GrownChildrenModuleHost() { }

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        GrownChildRegistryService.Instance.Initialize(helper, monitor);
        GrownChildBuildingCatalogService.Instance.Initialize(helper, monitor);
        GrownChildTravelService.Instance.Initialize(helper, monitor);
        if (helper != null)
            GrownChildFamilyStatusService.Instance.DetectCompanionInventoryButtons(helper.ModRegistry);

        if (!_externalTerritoryHooksRegistered && helper != null)
        {
            _externalTerritoryHooksRegistered = true;
            helper.Events.GameLoop.UpdateTicked += OnRawUpdateTicked;
            helper.Events.Display.MenuChanged += OnMenuChanged;
            helper.Events.World.ObjectListChanged += OnExternalTerritoryObjectListChanged;
            helper.Events.World.TerrainFeatureListChanged += OnExternalTerritoryTerrainFeatureListChanged;
            helper.Events.Multiplayer.PeerConnected += OnPeerConnected;
        }
    }

    /// <summary>
    /// v9.0 A farmhand joined: flush any coalesced child-profile mutations so the host save data and the
    /// newcomer's snapshot are both current (host only; farmhands never hold dirty marks).
    /// </summary>
    private static void OnPeerConnected(object? sender, PeerConnectedEventArgs e)
    {
        if (!Context.IsMainPlayer)
            return;
        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
    }

    private static void OnRawUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        GrownChildMenuLauncher.OnUpdateTicked(e.Ticks);
        // v9.4.1 The main module tick is paused during events, and festivals are events
        GrownChildFestivalService.Instance.Update(e.Ticks);
    }

    private static void OnMenuChanged(object? sender, MenuChangedEventArgs e)
    {
        if (e.OldMenu is CarpenterMenu)
        {
            // v9.2.1 Robin/Wizard CarpenterMenu can move buildings in-place without firing BuildingListChanged
            GrownChildTerritoryHelper.InvalidateReachabilityCache();
        }

        if (e.OldMenu is IGrownChildAerialCameraMenu aerial)
        {
            aerial.EnsureCameraRestored();
        }
        else if (e.NewMenu == null && e.OldMenu != null)
        {
            GrownChildFamilyStatusService.Instance.InvalidateHudLayoutCache();
        }
    }

    private static void OnExternalTerritoryObjectListChanged(object? sender, ObjectListChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || e.Location == null || !e.Location.IsOutdoors || e.Location is Farm)
            return;
        if (e.Added == null)
            return;

        foreach (var kv in e.Added)
        {
            GrownChildParentHelpReactionService.Instance.OnTerritoryObjectPlaced(e.Location, kv.Key, kv.Value);
        }
    }

    private static void OnExternalTerritoryTerrainFeatureListChanged(object? sender, TerrainFeatureListChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || e.Location == null || !e.Location.IsOutdoors || e.Location is Farm)
            return;
        if (e.Added == null)
            return;

        foreach (var kv in e.Added)
        {
            GrownChildParentHelpReactionService.Instance.OnTerritoryFlooringPlaced(e.Location, kv.Key, kv.Value);
        }
    }

    public void RegisterGameStateQueries()
    {
        GrownChildBuildingCatalogService.Instance.RegisterGameStateQueries();
    }

    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        GrownChildRegistryService.Instance.OnAssetRequested(e);
        GrownChildBuildingCatalogService.Instance.OnAssetRequested(e);
        GrownChildTravelService.Instance.OnAssetRequested(e);
    }

    public void OnReturnedToTitle()
    {
        ResetModuleState(preserveClientSyncedRegistry: false);
    }

    private void ResetModuleState(bool preserveClientSyncedRegistry)
    {
        // v9.0 Coalesced save: settle any pending dirty marks first (dropped safely when no world is loaded)
        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
        GrownChildAerialCameraSession.ResetOnReturnToTitle();
        GrownChildMenuLauncher.ClearAll();
        if (!preserveClientSyncedRegistry)
            GrownChildRegistryService.Instance.OnReturnedToTitle();
        GrownChildGrowthTriggerService.Instance.OnReturnedToTitle();
        GrownChildHouseholdRoutineService.Instance.OnReturnedToTitle();
        GrownChildIndependenceService.Instance.OnReturnedToTitle();
        GrownChildMiniFarmService.Instance.OnReturnedToTitle();
        GrownChildEconomyService.Instance.OnReturnedToTitle();
        GrownChildRanchService.Instance.OnReturnedToTitle();
        GrownChildMarriageService.Instance.OnReturnedToTitle();
        GrownChildSiblingService.Instance.OnReturnedToTitle();
        GrownChildFamilyPortraitService.Instance.OnReturnedToTitle();
        GrownChildApproachService.Instance.OnReturnedToTitle();
        GrownChildHomeDecorService.Instance.OnReturnedToTitle();
        GrownChildFamilyStatusService.Instance.OnReturnedToTitle();
        GrownChildFamilyBondService.Instance.OnReturnedToTitle();
        GrownChildLettersService.Instance.OnReturnedToTitle();
        GrownChildParentHelpReactionService.Instance.OnReturnedToTitle();
        GrownChildCelebrationsService.Instance.OnReturnedToTitle();
        GrownChildFisherService.Instance.OnReturnedToTitle();
        GrownChildExpansionService.Instance.OnReturnedToTitle();
        GrownChildTerritoryWorkDirector.Instance.OnReturnedToTitle();
        GrownChildResourceGatheringService.Instance.OnReturnedToTitle();
        GrownChildOffscreenSimService.Instance.OnReturnedToTitle();
        GrownChildEstateBuilderService.Instance.OnReturnedToTitle();
        GrownChildBranchSignService.Instance.OnReturnedToTitle();
        GrownChildTravelService.Instance.OnReturnedToTitle();
        GrownChildNavigationService.Instance.Reset();
        GrownChildBootstrapGoals.ClearCache();
        GrownChildTerritoryHelper.ClearAllStaticCaches();
        GrownChildFamilyHubMenu.ClearStaticTextCaches();
        GrownChildFarmZoneMenu.ClearStaticTextCaches();
        GrownChildLedgerMenu.ClearStaticTextCaches();
    }

    public void OnSaveLoaded(Farmer? localPlayer)
    {
        _ = localPlayer;

        // v9.3.14 Remote Co-op farmhands may receive MsgSyncChildAppearance during loadingMode before
        // SaveLoaded fires; preserve those freshly synced profiles instead of wiping them (prior sessions
        // already cleared them in ModEntry.OnReturnedToTitle), while still requesting a fresh sync below.
        bool preserveClientSynced = !Context.IsMainPlayer && !Context.IsSplitScreen && Game1.IsMultiplayer;
        ResetModuleState(preserveClientSyncedRegistry: preserveClientSynced);

        // v9.5.0 Before the registry: a child on the road must not be placed in the world
        GrownChildTravelService.Instance.OnSaveLoaded();
        GrownChildRegistryService.Instance.OnSaveLoaded();
        GrownChildHouseholdRoutineService.Instance.OnSaveLoaded();
        GrownChildIndependenceService.Instance.OnSaveLoaded();
        GrownChildEconomyService.Instance.OnSaveLoaded();
        GrownChildRanchService.Instance.OnSaveLoaded();
        GrownChildMarriageService.Instance.OnSaveLoaded();
        GrownChildCelebrationsService.Instance.OnSaveLoaded();
        GrownChildFisherService.Instance.OnSaveLoaded();
        GrownChildExpansionService.Instance.OnSaveLoaded();
        GrownChildTerritoryWorkDirector.Instance.OnSaveLoaded();
        GrownChildResourceGatheringService.Instance.OnSaveLoaded();
        GrownChildOffscreenSimService.Instance.OnSaveLoaded();
        GrownChildEstateBuilderService.Instance.OnSaveLoaded();
        GrownChildBranchSignService.Instance.OnSaveLoaded();
    }

    public void OnDayStarted()
    {
        GrownChildLiveQaService.Instance.PrepareMorningBeforeServices();
        GrownChildNavigationService.Instance.Reset();
        GrownChildTerritoryHelper.InvalidateReachabilityCache();
        GrownChildApproachService.Instance.OnDayStarted();
        GrownChildIndependenceService.Instance.OnDayStarted();
        GrownChildRegistryService.Instance.OnDayStarted();
        GrownChildGrowthTriggerService.Instance.OnDayStarted();
        GrownChildHouseholdRoutineService.Instance.OnDayStarted();
        GrownChildMiniFarmService.Instance.OnDayStarted();
        GrownChildEconomyService.Instance.OnDayStarted();
        GrownChildHomeDecorService.Instance.OnDayStarted();
        GrownChildRanchService.Instance.OnDayStarted();
        GrownChildMarriageService.Instance.OnDayStarted();
        GrownChildSiblingService.Instance.OnDayStarted();
        GrownChildFamilyPortraitService.Instance.OnDayStarted();
        GrownChildFamilyBondService.Instance.OnDayStarted();
        GrownChildLettersService.Instance.OnDayStarted();
        GrownChildParentHelpReactionService.Instance.OnDayStarted();
        GrownChildCelebrationsService.Instance.OnDayStarted();
        GrownChildFisherService.Instance.OnDayStarted();
        GrownChildExpansionService.Instance.OnDayStarted();
        GrownChildTerritoryWorkDirector.Instance.OnDayStarted();
        GrownChildResourceGatheringService.Instance.OnDayStarted();
        GrownChildOffscreenSimService.Instance.OnDayStarted();
        GrownChildEstateBuilderService.Instance.OnDayStarted();
        GrownChildBranchSignService.Instance.OnDayStarted();
        GrownChildTravelService.Instance.OnDayStarted();
        GrownChildLiveQaService.Instance.OnDayStartedAfterServices();
        GrownChildFamilyStatusService.Instance.OnDayStarted();
    }

    public void OnDayEnding()
    {
        // v9.0 Coalesced save: persist pending burst mutations before the end-of-day flows run
        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
        GrownChildHouseholdRoutineService.Instance.ProcessPendingRobinErrandsBeforeSleep();
        GrownChildHouseholdRoutineService.Instance.OnDayEnding();
        GrownChildMiniFarmService.Instance.FlushAllPendingBinSalesBeforeSleep();
        GrownChildRanchService.Instance.FlushAllPendingBinSalesBeforeSleep();
        GrownChildFisherService.Instance.FlushAllPendingBinSalesBeforeSleep();
        GrownChildExpansionService.Instance.OnDayEnding();
        GrownChildTerritoryWorkDirector.Instance.OnDayEnding();
        GrownChildResourceGatheringService.Instance.OnDayEnding();
        GrownChildOffscreenSimService.Instance.OnDayEnding();
        GrownChildEstateBuilderService.Instance.OnDayEnding();
        GrownChildBranchSignService.Instance.OnDayEnding();
        GrownChildFamilyPortraitService.Instance.OnDayEnding();
        GrownChildTravelService.Instance.OnDayEnding();
        GrownChildNavigationService.Instance.Reset();
        GrownChildMenuLauncher.ClearAll();
        GrownChildTerritoryHelper.InvalidateReachabilityCache();
    }

    public void OnSaving()
    {
        // v9.0 Coalesced save: 100% save-safety, every dirty profile is written before the game saves
        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true);
        GrownChildMarriageService.Instance.RestoreAllPartnerScheduleFlagsBeforeSave();
        GrownChildTravelService.Instance.OnSaving();
        GrownChildRegistryService.Instance.OnSaving();
    }

    public void OnSaved()
    {
        GrownChildRegistryService.Instance.OnSaved();
        GrownChildMarriageService.Instance.OnSaved();
        GrownChildTravelService.Instance.OnSaved();
    }

    public void OnTimeChanged(int newTime)
    {
        GrownChildRegistryService.Instance.OnTimeChanged();
        GrownChildOffscreenSimService.Instance.OnTimeChanged(newTime);
    }

    public void OnUpdateTicked(ulong ticks)
    {
        GrownChildNavigationService.Instance.TickExpirations(ticks);
        GrownChildApproachService.Instance.Update(ticks);
        GrownChildGrowthTriggerService.Instance.Update(ticks);
        GrownChildHouseholdRoutineService.Instance.Update(ticks);
        GrownChildIndependenceService.Instance.Update(ticks);
        GrownChildMiniFarmService.Instance.Update(ticks);
        GrownChildEconomyService.Instance.Update(ticks);
        GrownChildRanchService.Instance.Update(ticks);
        GrownChildMarriageService.Instance.Update(ticks);
        GrownChildSiblingService.Instance.Update(ticks);
        GrownChildFamilyPortraitService.Instance.Update(ticks);
        GrownChildFamilyStatusService.Instance.Update(ticks);
        GrownChildFamilyBondService.Instance.Update(ticks);
        GrownChildParentHelpReactionService.Instance.Update(ticks);
        GrownChildCelebrationsService.Instance.Update(ticks);
        GrownChildFisherService.Instance.Update(ticks);
        GrownChildExpansionService.Instance.Update(ticks);
        GrownChildTerritoryWorkDirector.Instance.Update(ticks);
        GrownChildResourceGatheringService.Instance.Update(ticks);
        GrownChildTravelService.Instance.Update(ticks);
        // v9.0 Coalesced save: at most one persist + Co-op broadcast per second for burst mutations
        GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: false);
    }

    public void OnPlayerWarped(GameLocation? newLocation)
    {
        GrownChildRegistryService.Instance.OnPlayerWarped(newLocation);
        GrownChildCelebrationsService.Instance.OnPlayerWarped(newLocation);
    }

    public void OnFarmObjectAdded(Farm farm, Vector2 tile, StardewValley.Object obj)
    {
        GrownChildParentHelpReactionService.Instance.OnFarmObjectPlaced(farm, tile, obj);
    }

    public void OnFarmTerrainFeatureAdded(Farm farm, Vector2 tile, TerrainFeature tf)
    {
        GrownChildParentHelpReactionService.Instance.OnFarmFlooringPlaced(farm, tile, tf);
    }

    public void OnBuildingListChanged(BuildingListChangedEventArgs e)
    {
        GrownChildTerritoryHelper.InvalidateReachabilityCache(e.Location?.NameOrUniqueName);
        GrownChildIndependenceService.Instance.OnBuildingListChanged(e);
        GrownChildRanchService.Instance.OnBuildingListChanged(e);
        GrownChildEstateBuilderService.Instance.OnBuildingListChanged(e);
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren)
        {
            GrownChildNavigationService.Instance.Reset();
        }
        if (cfg != null)
        {
            GrownChildRegistryService.Instance.CancelIfDisabled(cfg);
        }
        GrownChildGrowthTriggerService.Instance.CancelIfDisabled(cfg);
        GrownChildHouseholdRoutineService.Instance.CancelIfDisabled(cfg);
        GrownChildIndependenceService.Instance.CancelIfDisabled(cfg);
        GrownChildMiniFarmService.Instance.CancelIfDisabled(cfg);
        GrownChildEconomyService.Instance.CancelIfDisabled(cfg);
        GrownChildRanchService.Instance.CancelIfDisabled(cfg);
        GrownChildMarriageService.Instance.CancelIfDisabled(cfg);
        GrownChildSiblingService.Instance.CancelIfDisabled(cfg);
        GrownChildFamilyPortraitService.Instance.CancelIfDisabled(cfg);
        GrownChildApproachService.Instance.CancelIfDisabled(cfg);
        GrownChildHomeDecorService.Instance.CancelIfDisabled(cfg);
        GrownChildFamilyStatusService.Instance.CancelIfDisabled(cfg);
        GrownChildFamilyBondService.Instance.CancelIfDisabled(cfg);
        GrownChildLettersService.Instance.CancelIfDisabled(cfg);
        GrownChildParentHelpReactionService.Instance.CancelIfDisabled(cfg);
        GrownChildCelebrationsService.Instance.CancelIfDisabled(cfg);
        GrownChildFisherService.Instance.CancelIfDisabled(cfg);
        GrownChildExpansionService.Instance.CancelIfDisabled(cfg);
        GrownChildTerritoryWorkDirector.Instance.CancelIfDisabled(cfg);
        GrownChildResourceGatheringService.Instance.CancelIfDisabled(cfg);
        GrownChildOffscreenSimService.Instance.CancelIfDisabled(cfg);
        GrownChildEstateBuilderService.Instance.CancelIfDisabled(cfg);
        GrownChildTravelService.Instance.CancelIfDisabled(cfg);
    }

    public bool IsGrownChildCustomMenu(IClickableMenu? menu)
    {
        return menu is GrownChildLedgerMenu
            or GrownChildFamilyHubMenu
            or GrownChildCreatorMenu
            or GrownChildPortraitPickerMenu
            or GrownChildFarmZoneMenu
            or GrownChildRanchPlacementMenu
            or GrownChildCottageThankYouMenu
            or GrownChildGrowthCutsceneMenu
            or GrownChildWeddingCutsceneMenu
            or GrownChildBranchNameMenu;
    }
}
