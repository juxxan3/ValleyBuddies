using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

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
        Parts.Do("GrownChildRegistryService", () => GrownChildRegistryService.Instance.Initialize(helper, monitor));
        Parts.Do("GrownChildBuildingCatalogService", () => GrownChildBuildingCatalogService.Instance.Initialize(helper, monitor));
        Parts.Do("GrownChildTravelService", () => GrownChildTravelService.Instance.Initialize(helper, monitor));
        if (helper != null)
            Parts.Do("GrownChildFamilyStatusService", () => GrownChildFamilyStatusService.Instance.DetectCompanionInventoryButtons(helper.ModRegistry));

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
        Parts.Do("GrownChildMenuLauncher", static now => GrownChildMenuLauncher.OnUpdateTicked(now), e.Ticks);
        // v9.4.1 The main module tick is paused during events, and festivals are events
        Parts.Do("GrownChildFestivalService", static now => GrownChildFestivalService.Instance.Update(now), e.Ticks);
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
        Parts.Do("GrownChildRegistryService", static what => GrownChildRegistryService.Instance.OnAssetRequested(what), e);
        Parts.Do("GrownChildBuildingCatalogService", static what => GrownChildBuildingCatalogService.Instance.OnAssetRequested(what), e);
        Parts.Do("GrownChildTravelService", static what => GrownChildTravelService.Instance.OnAssetRequested(what), e);
    }

    public void OnReturnedToTitle()
    {
        ResetModuleState(preserveClientSyncedRegistry: false);
    }

    private void ResetModuleState(bool preserveClientSyncedRegistry)
    {
        // v9.0 Coalesced save: settle any pending dirty marks first (dropped safely when no world is loaded)
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true));
        Parts.Do("GrownChildAerialCameraSession", static () => GrownChildAerialCameraSession.ResetOnReturnToTitle());
        Parts.Do("GrownChildMenuLauncher", static () => GrownChildMenuLauncher.ClearAll());
        if (!preserveClientSyncedRegistry)
            Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildGrowthTriggerService", static () => GrownChildGrowthTriggerService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildHouseholdRoutineService", static () => GrownChildHouseholdRoutineService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildIndependenceService", static () => GrownChildIndependenceService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildMiniFarmService", static () => GrownChildMiniFarmService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildEconomyService", static () => GrownChildEconomyService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildRanchService", static () => GrownChildRanchService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildMarriageService", static () => GrownChildMarriageService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildSiblingService", static () => GrownChildSiblingService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildFamilyPortraitService", static () => GrownChildFamilyPortraitService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildApproachService", static () => GrownChildApproachService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildHomeDecorService", static () => GrownChildHomeDecorService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildFamilyStatusService", static () => GrownChildFamilyStatusService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildFamilyBondService", static () => GrownChildFamilyBondService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildLettersService", static () => GrownChildLettersService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildParentHelpReactionService", static () => GrownChildParentHelpReactionService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildCelebrationsService", static () => GrownChildCelebrationsService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildFisherService", static () => GrownChildFisherService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildExpansionService", static () => GrownChildExpansionService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildTerritoryWorkDirector", static () => GrownChildTerritoryWorkDirector.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildResourceGatheringService", static () => GrownChildResourceGatheringService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildOffscreenSimService", static () => GrownChildOffscreenSimService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildEstateBuilderService", static () => GrownChildEstateBuilderService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildBranchSignService", static () => GrownChildBranchSignService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildTravelService", static () => GrownChildTravelService.Instance.OnReturnedToTitle());
        Parts.Do("GrownChildNavigationService", static () => GrownChildNavigationService.Instance.Reset());
        Parts.Do("GrownChildBootstrapGoals", static () => GrownChildBootstrapGoals.ClearCache());
        Parts.Do("GrownChildTerritoryHelper", static () => GrownChildTerritoryHelper.ClearAllStaticCaches());
        Parts.Do("GrownChildFamilyHubMenu", static () => GrownChildFamilyHubMenu.ClearStaticTextCaches());
        Parts.Do("GrownChildFarmZoneMenu", static () => GrownChildFarmZoneMenu.ClearStaticTextCaches());
        Parts.Do("GrownChildLedgerMenu", static () => GrownChildLedgerMenu.ClearStaticTextCaches());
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
        Parts.Do("GrownChildTravelService", static () => GrownChildTravelService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildHouseholdRoutineService", static () => GrownChildHouseholdRoutineService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildIndependenceService", static () => GrownChildIndependenceService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildEconomyService", static () => GrownChildEconomyService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildRanchService", static () => GrownChildRanchService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildMarriageService", static () => GrownChildMarriageService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildCelebrationsService", static () => GrownChildCelebrationsService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildFisherService", static () => GrownChildFisherService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildExpansionService", static () => GrownChildExpansionService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildTerritoryWorkDirector", static () => GrownChildTerritoryWorkDirector.Instance.OnSaveLoaded());
        Parts.Do("GrownChildResourceGatheringService", static () => GrownChildResourceGatheringService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildOffscreenSimService", static () => GrownChildOffscreenSimService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildEstateBuilderService", static () => GrownChildEstateBuilderService.Instance.OnSaveLoaded());
        Parts.Do("GrownChildBranchSignService", static () => GrownChildBranchSignService.Instance.OnSaveLoaded());
    }

    public void OnDayStarted()
    {
        Parts.Do("GrownChildLiveQaService", static () => GrownChildLiveQaService.Instance.PrepareMorningBeforeServices());
        Parts.Do("GrownChildNavigationService", static () => GrownChildNavigationService.Instance.Reset());
        Parts.Do("GrownChildTerritoryHelper", static () => GrownChildTerritoryHelper.InvalidateReachabilityCache());
        Parts.Do("GrownChildApproachService", static () => GrownChildApproachService.Instance.OnDayStarted());
        Parts.Do("GrownChildIndependenceService", static () => GrownChildIndependenceService.Instance.OnDayStarted());
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.OnDayStarted());
        Parts.Do("GrownChildGrowthTriggerService", static () => GrownChildGrowthTriggerService.Instance.OnDayStarted());
        Parts.Do("GrownChildHouseholdRoutineService", static () => GrownChildHouseholdRoutineService.Instance.OnDayStarted());
        Parts.Do("GrownChildMiniFarmService", static () => GrownChildMiniFarmService.Instance.OnDayStarted());
        Parts.Do("GrownChildEconomyService", static () => GrownChildEconomyService.Instance.OnDayStarted());
        Parts.Do("GrownChildHomeDecorService", static () => GrownChildHomeDecorService.Instance.OnDayStarted());
        Parts.Do("GrownChildRanchService", static () => GrownChildRanchService.Instance.OnDayStarted());
        Parts.Do("GrownChildMarriageService", static () => GrownChildMarriageService.Instance.OnDayStarted());
        Parts.Do("GrownChildSiblingService", static () => GrownChildSiblingService.Instance.OnDayStarted());
        Parts.Do("GrownChildFamilyPortraitService", static () => GrownChildFamilyPortraitService.Instance.OnDayStarted());
        Parts.Do("GrownChildFamilyBondService", static () => GrownChildFamilyBondService.Instance.OnDayStarted());
        Parts.Do("GrownChildLettersService", static () => GrownChildLettersService.Instance.OnDayStarted());
        Parts.Do("GrownChildParentHelpReactionService", static () => GrownChildParentHelpReactionService.Instance.OnDayStarted());
        Parts.Do("GrownChildCelebrationsService", static () => GrownChildCelebrationsService.Instance.OnDayStarted());
        Parts.Do("GrownChildFisherService", static () => GrownChildFisherService.Instance.OnDayStarted());
        Parts.Do("GrownChildExpansionService", static () => GrownChildExpansionService.Instance.OnDayStarted());
        Parts.Do("GrownChildTerritoryWorkDirector", static () => GrownChildTerritoryWorkDirector.Instance.OnDayStarted());
        Parts.Do("GrownChildResourceGatheringService", static () => GrownChildResourceGatheringService.Instance.OnDayStarted());
        Parts.Do("GrownChildOffscreenSimService", static () => GrownChildOffscreenSimService.Instance.OnDayStarted());
        Parts.Do("GrownChildEstateBuilderService", static () => GrownChildEstateBuilderService.Instance.OnDayStarted());
        Parts.Do("GrownChildBranchSignService", static () => GrownChildBranchSignService.Instance.OnDayStarted());
        Parts.Do("GrownChildTravelService", static () => GrownChildTravelService.Instance.OnDayStarted());
        Parts.Do("GrownChildLiveQaService", static () => GrownChildLiveQaService.Instance.OnDayStartedAfterServices());
        Parts.Do("GrownChildFamilyStatusService", static () => GrownChildFamilyStatusService.Instance.OnDayStarted());
    }

    public void OnDayEnding()
    {
        // v9.0 Coalesced save: persist pending burst mutations before the end-of-day flows run
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true));
        Parts.Do("GrownChildHouseholdRoutineService", static () => GrownChildHouseholdRoutineService.Instance.ProcessPendingRobinErrandsBeforeSleep());
        Parts.Do("GrownChildHouseholdRoutineService", static () => GrownChildHouseholdRoutineService.Instance.OnDayEnding());
        Parts.Do("GrownChildMiniFarmService", static () => GrownChildMiniFarmService.Instance.FlushAllPendingBinSalesBeforeSleep());
        Parts.Do("GrownChildRanchService", static () => GrownChildRanchService.Instance.FlushAllPendingBinSalesBeforeSleep());
        Parts.Do("GrownChildFisherService", static () => GrownChildFisherService.Instance.FlushAllPendingBinSalesBeforeSleep());
        Parts.Do("GrownChildExpansionService", static () => GrownChildExpansionService.Instance.OnDayEnding());
        Parts.Do("GrownChildTerritoryWorkDirector", static () => GrownChildTerritoryWorkDirector.Instance.OnDayEnding());
        Parts.Do("GrownChildResourceGatheringService", static () => GrownChildResourceGatheringService.Instance.OnDayEnding());
        Parts.Do("GrownChildOffscreenSimService", static () => GrownChildOffscreenSimService.Instance.OnDayEnding());
        Parts.Do("GrownChildEstateBuilderService", static () => GrownChildEstateBuilderService.Instance.OnDayEnding());
        Parts.Do("GrownChildBranchSignService", static () => GrownChildBranchSignService.Instance.OnDayEnding());
        Parts.Do("GrownChildFamilyPortraitService", static () => GrownChildFamilyPortraitService.Instance.OnDayEnding());
        Parts.Do("GrownChildTravelService", static () => GrownChildTravelService.Instance.OnDayEnding());
        Parts.Do("GrownChildNavigationService", static () => GrownChildNavigationService.Instance.Reset());
        Parts.Do("GrownChildMenuLauncher", static () => GrownChildMenuLauncher.ClearAll());
        Parts.Do("GrownChildTerritoryHelper", static () => GrownChildTerritoryHelper.InvalidateReachabilityCache());
    }

    public void OnSaving()
    {
        // v9.0 Coalesced save: 100% save-safety, every dirty profile is written before the game saves
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: true));
        Parts.Do("GrownChildMarriageService", static () => GrownChildMarriageService.Instance.RestoreAllPartnerScheduleFlagsBeforeSave());
        Parts.Do("GrownChildTravelService", static () => GrownChildTravelService.Instance.OnSaving());
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.OnSaving());
    }

    public void OnSaved()
    {
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.OnSaved());
        Parts.Do("GrownChildMarriageService", static () => GrownChildMarriageService.Instance.OnSaved());
        Parts.Do("GrownChildTravelService", static () => GrownChildTravelService.Instance.OnSaved());
    }

    public void OnTimeChanged(int newTime)
    {
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.OnTimeChanged());
        Parts.Do("GrownChildOffscreenSimService", () => GrownChildOffscreenSimService.Instance.OnTimeChanged(newTime));
    }

    public void OnUpdateTicked(ulong ticks)
    {
        Parts.Do("GrownChildTrail", static now => GrownChildTrail.Tick(now), ticks);
        Parts.Do("GrownChildNavigationService", static now => GrownChildNavigationService.Instance.TickExpirations(now), ticks);
        Parts.Do("GrownChildApproachService", static now => GrownChildApproachService.Instance.Update(now), ticks);
        Parts.Do("GrownChildGrowthTriggerService", static now => GrownChildGrowthTriggerService.Instance.Update(now), ticks);
        Parts.Do("GrownChildHouseholdRoutineService", static now => GrownChildHouseholdRoutineService.Instance.Update(now), ticks);
        Parts.Do("GrownChildIndependenceService", static now => GrownChildIndependenceService.Instance.Update(now), ticks);
        Parts.Do("GrownChildMiniFarmService", static now => GrownChildMiniFarmService.Instance.Update(now), ticks);
        Parts.Do("GrownChildEconomyService", static now => GrownChildEconomyService.Instance.Update(now), ticks);
        Parts.Do("GrownChildRanchService", static now => GrownChildRanchService.Instance.Update(now), ticks);
        Parts.Do("GrownChildMarriageService", static now => GrownChildMarriageService.Instance.Update(now), ticks);
        Parts.Do("GrownChildSiblingService", static now => GrownChildSiblingService.Instance.Update(now), ticks);
        Parts.Do("GrownChildFamilyPortraitService", static now => GrownChildFamilyPortraitService.Instance.Update(now), ticks);
        Parts.Do("GrownChildFamilyStatusService", static now => GrownChildFamilyStatusService.Instance.Update(now), ticks);
        Parts.Do("GrownChildFamilyBondService", static now => GrownChildFamilyBondService.Instance.Update(now), ticks);
        Parts.Do("GrownChildParentHelpReactionService", static now => GrownChildParentHelpReactionService.Instance.Update(now), ticks);
        Parts.Do("GrownChildCelebrationsService", static now => GrownChildCelebrationsService.Instance.Update(now), ticks);
        Parts.Do("GrownChildFisherService", static now => GrownChildFisherService.Instance.Update(now), ticks);
        Parts.Do("GrownChildExpansionService", static now => GrownChildExpansionService.Instance.Update(now), ticks);
        Parts.Do("GrownChildTerritoryWorkDirector", static now => GrownChildTerritoryWorkDirector.Instance.Update(now), ticks);
        Parts.Do("GrownChildResourceGatheringService", static now => GrownChildResourceGatheringService.Instance.Update(now), ticks);
        Parts.Do("GrownChildTravelService", static now => GrownChildTravelService.Instance.Update(now), ticks);
        // v9.0 Coalesced save: at most one persist + Co-op broadcast per second for burst mutations
        Parts.Do("GrownChildRegistryService", static () => GrownChildRegistryService.Instance.FlushDirtyProfilesIfNeeded(force: false));
    }

    public void OnPlayerWarped(GameLocation? newLocation)
    {
        Parts.Do("GrownChildRegistryService", () => GrownChildRegistryService.Instance.OnPlayerWarped(newLocation));
        Parts.Do("GrownChildCelebrationsService", () => GrownChildCelebrationsService.Instance.OnPlayerWarped(newLocation));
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
        if (!Context.IsMainPlayer && e.Removed.Any())
            DevicePieces.ForgetRooms();
        Parts.Do("GrownChildTerritoryHelper", () => GrownChildTerritoryHelper.InvalidateReachabilityCache(e.Location?.NameOrUniqueName));
        Parts.Do("GrownChildIndependenceService", static what => GrownChildIndependenceService.Instance.OnBuildingListChanged(what), e);
        Parts.Do("GrownChildRanchService", static what => GrownChildRanchService.Instance.OnBuildingListChanged(what), e);
        Parts.Do("GrownChildEstateBuilderService", static what => GrownChildEstateBuilderService.Instance.OnBuildingListChanged(what), e);
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren)
        {
            Parts.Do("GrownChildNavigationService", static () => GrownChildNavigationService.Instance.Reset());
        }
        if (cfg != null)
        {
            Parts.Do("GrownChildRegistryService", static now => GrownChildRegistryService.Instance.CancelIfDisabled(now), cfg);
        }
        Parts.Do("GrownChildGrowthTriggerService", static now => GrownChildGrowthTriggerService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildHouseholdRoutineService", static now => GrownChildHouseholdRoutineService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildIndependenceService", static now => GrownChildIndependenceService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildMiniFarmService", static now => GrownChildMiniFarmService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildEconomyService", static now => GrownChildEconomyService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildRanchService", static now => GrownChildRanchService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildMarriageService", static now => GrownChildMarriageService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildSiblingService", static now => GrownChildSiblingService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildFamilyPortraitService", static now => GrownChildFamilyPortraitService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildApproachService", static now => GrownChildApproachService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildHomeDecorService", static now => GrownChildHomeDecorService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildFamilyStatusService", static now => GrownChildFamilyStatusService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildFamilyBondService", static now => GrownChildFamilyBondService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildLettersService", static now => GrownChildLettersService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildParentHelpReactionService", static now => GrownChildParentHelpReactionService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildCelebrationsService", static now => GrownChildCelebrationsService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildFisherService", static now => GrownChildFisherService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildExpansionService", static now => GrownChildExpansionService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildTerritoryWorkDirector", static now => GrownChildTerritoryWorkDirector.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildResourceGatheringService", static now => GrownChildResourceGatheringService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildOffscreenSimService", static now => GrownChildOffscreenSimService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildEstateBuilderService", static now => GrownChildEstateBuilderService.Instance.CancelIfDisabled(now), cfg);
        Parts.Do("GrownChildTravelService", static now => GrownChildTravelService.Instance.CancelIfDisabled(now), cfg);
    }

    public bool IsGrownChildCustomMenu(IClickableMenu? menu)
    {
        return menu is GrownChildLedgerMenu
            or GrownChildFamilyHubMenu
            or GrownChildCreatorMenu
            or GrownChildPortraitPickerMenu
            or GrownChildFarmZoneMenu
            or GrownChildRanchPlacementMenu
            or KeyRoom
            or GrowthRoom
            or GrownChildWeddingCutsceneMenu
            or GrownChildBranchNameMenu;
    }
}
