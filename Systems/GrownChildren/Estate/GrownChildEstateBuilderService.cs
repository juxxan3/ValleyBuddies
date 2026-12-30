using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed class EstateNextBuildForecast
{
    public string StatusKind { get; set; } = "locked"; // under_construction | cooldown | needs_resources | ready_next_day | no_space | all_done | locked | non_buildable | paused_by_player
    public string TargetName { get; set; } = string.Empty;
    /// <summary>v9.1.1 (Q01) Localized territory label for the honest "non_buildable" status.</summary>
    public string LocationLabel { get; set; } = string.Empty;
    public int RequiredGold { get; set; }
    public int CurrentGold { get; set; }
    public int RequiredWood { get; set; }
    public int CurrentWood { get; set; }
    public int RequiredStone { get; set; }
    public int CurrentStone { get; set; }
    public int DaysRemaining { get; set; }
}

/// <summary>
/// v8.4.0 Act 3 Autonomous Estate Builder, Fish Pond / Shed Workshop Manager & Aerial Relocator:
/// - Progressively invests the child's own SavingsGold + WoodCount + StoneCount into 100% vanilla buildings
///   inside their TerritoryBounds (Shipping Bin -> Fish Pond -> Shed -> Big Shed -> Expansion Coop),
///   or an orderly outdoor artisan patio on non-buildable maps (e.g. IslandWest vanilla).
/// - Sends a warm mailbox letter via DynamicMailService upon each completed project inviting the parent
///   to relocate any owned building from the Family Hub if they prefer another spot.
/// - Powers real FishPond.output collection and SDV 1.6 native PlaceInMachine artisan reloading
///   for both physical real-time work and 60 FPS 10-minute offscreen batches.
/// 100% Host-authoritative, 0 Game1.viewport, 0 Game1.ticks, 0 Harmony patches.
/// </summary>
public sealed class GrownChildEstateBuilderService
{
    public static GrownChildEstateBuilderService Instance { get; } = new();

    public const string EstateOwnerModDataKey = "Juxxan.ValleyBuddies/EstateOwnerChildId";
    public const string EstateKindModDataKey = "Juxxan.ValleyBuddies/EstateBuildingKind";
    public const string EstateNotifiedModDataKey = "Juxxan.ValleyBuddies/EstateCompletionNotified";
    /// <summary>v9.3.10 (A1a): per-child count of workshop machines already handed out for free in a Shed interior.</summary>
    public const string ShedMachinesProvisionedModDataKey = "Juxxan.ValleyBuddies/ShedMachinesProvisioned";

    public const int AutonomousBuildCooldownDays = 5;
    private const int MaxPatioArtisanMachines = 6;
    private const int PatioMachineCostGold = 1800;
    private const int PatioMachineCostWood = 40;

    // Building economic ladder (authentic vanilla costs)
    private const int ShippingBinCostGold = 250;
    private const int ShippingBinCostWood = 150;
    private const int FishPondCostGold = 5000;
    private const int FishPondCostStone = 200;
    private const int ShedCostGold = 15000;
    private const int ShedCostWood = 300;
    private const int BigShedCostGold = 20000;
    private const int BigShedCostWood = 550;
    private const int BigShedCostStone = 300;
    private const int ExpansionCoopCostGold = 4000;
    private const int ExpansionCoopCostWood = 300;
    private const int ExpansionCoopCostStone = 100;

    private readonly HashSet<string> _reloadedMachinesToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _didPondBubbleToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reviewedPlacementKeysThisSession = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _approachingPlacementReviewKeys = new(StringComparer.OrdinalIgnoreCase);
    // v9.3.10 (A3c): buildings the mod itself is about to remove (liquidation / internal demolition): their
    // BuildingListChanged removal must never be recorded as a "removed by the player" tombstone.
    private static readonly HashSet<Building> _expectedInternalBuildingRemovals = new(ReferenceEqualityComparer.Instance);

    private GrownChildEstateBuilderService() { }

    private void ResetDailyArtisanEconomyState()
    {
        _workshopPantry.Clear();
        _workshopPantryDemand.Clear();
        _workshopCropMachineCount.Clear();
        _roomToday.Clear();
    }

    public void OnReturnedToTitle()
    {
        _reloadedMachinesToday.Clear();
        _didPondBubbleToday.Clear();
        _reviewedPlacementKeysThisSession.Clear();
        _approachingPlacementReviewKeys.Clear();
        _expectedInternalBuildingRemovals.Clear();
        ResetDailyArtisanEconomyState();
        _workshopPantryClosed = false;
    }

    public void OnSaveLoaded()
    {
        _reloadedMachinesToday.Clear();
        _didPondBubbleToday.Clear();
        _reviewedPlacementKeysThisSession.Clear();
        _approachingPlacementReviewKeys.Clear();
        _expectedInternalBuildingRemovals.Clear();
        ResetDailyArtisanEconomyState();
        _workshopPantryClosed = false;
        if (Context.IsWorldReady && Context.IsMainPlayer)
            ReconcileAllCompletedEstateBuildings();
    }

    public void OnDayStarted()
    {
        _reloadedMachinesToday.Clear();
        _didPondBubbleToday.Clear();
        _reviewedPlacementKeysThisSession.Clear();
        _approachingPlacementReviewKeys.Clear();
        _expectedInternalBuildingRemovals.Clear();
        ResetDailyArtisanEconomyState();
        _workshopPantryClosed = false;

        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;

        ReconcileAllCompletedEstateBuildings();

        // v9.2.2 Clean zone migration: machines already empty at day start move into the new artisan zones BEFORE the
        // autonomous builder looks for free patio tiles.
        var dayProfiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < dayProfiles.Count; i++)
        {
            var p = dayProfiles[i];
            if (p == null || !p.IsIndependent || string.IsNullOrWhiteSpace(p.ChildNpcId))
                continue;
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
            int movedMachines = RelocateIdleDisplacedArtisanMachines(p, terrLoc, int.MaxValue, collectReadyOutput: true);
            if (movedMachines > 0)
            {
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][ZoneMigration] Day start for '{p.DisplayName}': relocated {movedMachines} idle outdoor machine(s) into the new zones.",
                    LogLevel.Info);
            }
        }

        ReopenBlockedRoutes();
        TryRunDailyAutonomousExpansion();
    }

    /// <summary>
    /// v9.4.1 Older versions placed buildings on the nearest free rectangle, which could wall off a map exit, a door or a
    /// piece of the farm. Each building a child raised before the site planner existed is looked at once: when it cuts
    /// something off it is moved, interior and animals included, to a sensible place. Spots chosen or confirmed by a
    /// parent are never touched, and the parent is told about every move. Host only, at day start.
    /// </summary>
    public int ReopenBlockedRoutes()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return 0;

        int moved = 0;
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            moved += MoveMachinesOutOfTheWay(profile);
            var owned = GetAllOwnedBuildingsForChild(profile, out _);
            for (int j = 0; j < owned.Count; j++)
            {
                var b = owned[j];
                if (b == null || GrownChildBuildingCatalogService.IsChildCottage(b)
                    || b.modData.ContainsKey(GrownChildSitePlanner.SiteCheckedModDataKey)
                    || b.daysOfConstructionLeft.Value > 0 || b.daysUntilUpgrade.Value > 0)
                {
                    continue;
                }
                var loc = FindLocationContainingBuilding(b, profile);
                if (loc == null || !loc.IsBuildableLocation())
                    continue;
                if (!GrownChildSitePlanner.IsCuttingOffSomething(loc, profile, b, out string blocked))
                {
                    b.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
                    continue;
                }

                string label = GetLocalizedBuildingName(b);
                bool isRanch = GrownChildRanchService.IsOwnedRanchBuilding(b, profile.ChildNpcId);
                if (!TryFindClearEstateSpot(loc, profile, Math.Max(1, b.tilesWide.Value), Math.Max(1, b.tilesHigh.Value), out Point spot, ignoreBuilding: b,
                        preferredZoneKind: isRanch ? TerritoryColoredZone.KindRanch : TerritoryColoredZone.KindBuildings)
                    || !MoveKeepingAssignedSlots(profile, b, loc, spot))
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] '{profile.DisplayName}''s {label} at {loc.NameOrUniqueName}({b.tileX.Value},{b.tileY.Value}) blocks the way to {blocked}, but it cannot be moved today; trying again tomorrow.", LogLevel.Info);
                    continue;
                }

                moved++;
                GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] '{profile.DisplayName}''s {label} was blocking the way to {blocked}: moved to {loc.NameOrUniqueName}({spot.X},{spot.Y}).", LogLevel.Info);
                ModEntry.MultiplayerSync?.SendPrivateNotice(
                    profile.OwnerFarmerId,
                    I18n.Get("grown_child.estate.moved_hud", new { buildingName = label, childName = profile.DisplayName }),
                    isError: false,
                    hudType: HUDMessage.newQuest_type);
            }
        }
        return moved;
    }

    /// <summary>Moves a building on its own map; a second Coop / Barn never takes the slot of the assigned one.</summary>
    private static bool MoveKeepingAssignedSlots(GrownChildProfile profile, Building b, GameLocation loc, Point spot)
    {
        string coopName = profile.AssignedCoopIndoorsName, barnName = profile.AssignedBarnIndoorsName;
        int coopX = profile.AssignedCoopTileX, coopY = profile.AssignedCoopTileY, coopTier = profile.CoopTier;
        int barnX = profile.AssignedBarnTileX, barnY = profile.AssignedBarnTileY, barnTier = profile.BarnTier;
        if (!GrownChildRanchService.TryRelocateRanchBuildingAcrossMaps(profile, b, loc, loc, spot))
            return false;

        string name = b.GetIndoorsName() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(coopName) && !string.Equals(coopName, name, StringComparison.OrdinalIgnoreCase))
        {
            profile.AssignedCoopIndoorsName = coopName;
            profile.AssignedCoopTileX = coopX;
            profile.AssignedCoopTileY = coopY;
            profile.CoopTier = coopTier;
        }
        if (!string.IsNullOrWhiteSpace(barnName) && !string.Equals(barnName, name, StringComparison.OrdinalIgnoreCase))
        {
            profile.AssignedBarnIndoorsName = barnName;
            profile.AssignedBarnTileX = barnX;
            profile.AssignedBarnTileY = barnY;
            profile.BarnTier = barnTier;
        }
        return true;
    }

    public void OnDayEnding()
    {
        // v9.1.1 (Q07): unused own ranch produce is sold honestly before sleep (never lost, never sold twice)
        FlushWorkshopPantryAsSales();
        _workshopPantryClosed = true;
        _workshopPantryDemand.Clear();
        _workshopCropMachineCount.Clear();
        _reloadedMachinesToday.Clear();
        _approachingPlacementReviewKeys.Clear();
        _expectedInternalBuildingRemovals.Clear();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren)
        {
            FlushWorkshopPantryAsSales();
            ResetDailyArtisanEconomyState();
            _reloadedMachinesToday.Clear();
            _didPondBubbleToday.Clear();
            _reviewedPlacementKeysThisSession.Clear();
            _approachingPlacementReviewKeys.Clear();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. Owned Buildings Inventory & Localized Labels
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsOwnedEstateBuilding(Building? b, string? childNpcId)
    {
        if (b?.modData == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;

        return b.modData.TryGetValue(EstateOwnerModDataKey, out string? oid)
            && string.Equals(oid, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    public static GameLocation? FindLocationContainingBuilding(Building? target, GrownChildProfile? profile = null)
    {
        if (target == null)
            return null;

        var searchLocs = new List<GameLocation>();
        var primary = profile != null ? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) : null;
        if (primary != null)
            searchLocs.Add(primary);

        foreach (var extra in GrownChildIndependenceService.GetAllBuildableOutdoorLocations())
        {
            if (extra != null && !searchLocs.Any(l => ReferenceEquals(l, extra)))
                searchLocs.Add(extra);
        }

        return FindLocationContainingBuilding(searchLocs, target);
    }

    public static bool HasAnyMovableOwnedBuilding(GrownChildProfile? profile)
    {
        var owned = GetAllOwnedBuildingsForChild(profile, out _);
        for (int i = 0; i < owned.Count; i++)
        {
            var loc = FindLocationContainingBuilding(owned[i], profile);
            if (loc != null && loc.IsBuildableLocation())
                return true;
        }
        return false;
    }

    /// <summary>v9.1.1 (Q03) Non-animal estate buildings that follow the child to a new buildable territory.</summary>
    private static bool IsRelocatableEstateBuilding(Building b)
    {
        if (b == null || GrownChildBuildingCatalogService.IsChildCottage(b))
            return false;
        if (b is ShippingBin || b is FishPond)
            return true;
        string bt = (b.buildingType.Value ?? string.Empty).Trim();
        return bt.Equals("Shipping Bin", StringComparison.OrdinalIgnoreCase)
            || bt.Equals("Fish Pond", StringComparison.OrdinalIgnoreCase)
            || bt.Equals("Shed", StringComparison.OrdinalIgnoreCase)
            || bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v9.1.1 (Q03) Host-only: moves the child's own Shed / Big Shed, Fish Pond and Shipping Bin (same instances: machines,
    /// fish and contents preserved) from other maps into clear spots of <paramref name="destLoc"/>, using the strict estate
    /// footprint validator. Buildings under construction, occupied by a farmer or without a free spot stay intact where
    /// they are (<paramref name="keptCount"/>). Coop / Barn are handled by the ranch service.
    /// </summary>
    public static int RelocateOwnedEstateBuildingsToTerritory(GrownChildProfile? profile, GameLocation? destLoc, out int keptCount)
    {
        keptCount = 0;
        if (!Context.IsMainPlayer || profile == null || destLoc == null || !destLoc.IsBuildableLocation())
            return 0;

        int moved = 0;
        var owned = GetAllOwnedBuildingsForChild(profile, out _);
        for (int i = 0; i < owned.Count; i++)
        {
            var b = owned[i];
            if (!IsOwnedEstateBuilding(b, profile.ChildNpcId) || !IsRelocatableEstateBuilding(b))
                continue;
            var originLoc = FindLocationContainingBuilding(b, profile);
            if (originLoc == null
                || ReferenceEquals(originLoc, destLoc)
                || string.Equals(originLoc.NameOrUniqueName, destLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string label = GetLocalizedBuildingName(b);
            var indoors = b.GetIndoors();
            if (b.daysOfConstructionLeft.Value > 0 || b.daysUntilUpgrade.Value > 0 || (indoors != null && indoors.farmers.Any()))
            {
                keptCount++;
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Kept '{profile.DisplayName}''s {label} on '{originLoc.NameOrUniqueName}': under construction / upgrade or a farmer is inside.", LogLevel.Info);
                continue;
            }

            int footW = Math.Max(1, b.tilesWide.Value);
            int footH = Math.Max(1, b.tilesHigh.Value);
            if (!TryFindClearEstateSpot(destLoc, profile, footW, footH, out Point spot, ignoreBuilding: b, preferredZoneKind: TerritoryColoredZone.KindBuildings))
            {
                keptCount++;
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Kept '{profile.DisplayName}''s {label} on '{originLoc.NameOrUniqueName}': no clear {footW}x{footH + 1} spot in '{destLoc.NameOrUniqueName}'.", LogLevel.Info);
                continue;
            }

            if (GrownChildRanchService.TryRelocateRanchBuildingAcrossMaps(profile, b, originLoc, destLoc, spot))
                moved++;
            else
                keptCount++;
        }

        if (moved > 0)
            GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
        return moved;
    }

    /// <summary>What has happened to the shop of a child who lives on another map now.</summary>
    internal enum ShopMove { None, Moved, NoPlace, SomebodyInside }

    /// <summary>
    /// The shop always stands on the map where the child lives. It is the same building, so its box, its shelves and
    /// whoever works in it go along. It is asked for after a move and every morning, on the host only.
    /// </summary>
    internal static ShopMove BringShop(GrownChildProfile? profile, out GameLocation? home)
    {
        home = null;
        if (!Context.IsMainPlayer || profile is not { IsIndependent: true } || ShopHouse.Of(profile) is not { } shop || !ShopHouse.IsFinished(shop.House))
            return ShopMove.None;
        home = ShopHouse.HomeMap(profile);
        if (home == null && profile.Territory?.UsesExistingHouse == true)
            home = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (home == null || ReferenceEquals(home, shop.Place) || string.Equals(home.NameOrUniqueName, shop.Place.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return ShopMove.None;
        if (!home.IsBuildableLocation())
            return ShopMove.NoPlace;
        if (shop.House.GetIndoors()?.farmers.Any() == true)
            return ShopMove.SomebodyInside;
        const int wide = ShopHouse.Cols, tall = ShopHouse.Rows;
        // on their land, as close to the house as a sensible place allows, and otherwise wherever it fits near the house
        if (!TryFindClearEstateSpot(home, profile, wide, tall, out Point at, ignoreBuilding: shop.House, preferredZoneKind: TerritoryColoredZone.KindBuildings)
            && !GrownChildRanchService.TryFindClearRanchSpot(home, GrownChildIndependenceService.GetCottageDoorExteriorTile(profile), wide, tall, out at, ignoreCharactersAndAnimals: true, profile: profile))
        {
            ModEntry.ModMonitor?.Log($"[Shop] {profile.DisplayName}: no room for the shop in {home.NameOrUniqueName}, it stays in {shop.Place.NameOrUniqueName}.", LogLevel.Info);
            return ShopMove.NoPlace;
        }
        if (!GrownChildRanchService.TryRelocateRanchBuildingAcrossMaps(profile, shop.House, shop.Place, home, at))
            return ShopMove.NoPlace;
        ShopHouse.HasMoved(shop.House);
        GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
        GrownChildYard.Tidy(profile);
        return ShopMove.Moved;
    }

    /// <summary>
    /// v9.1.1 (Q03) The child's own Shed / Big Shed, Fish Pond and Shipping Bin standing outside the current territory
    /// map (e.g. left on the Farm after moving to a map without buildings).
    /// </summary>
    public static List<(GameLocation Loc, Building Building)> CollectRemoteEstateBuildings(GrownChildProfile? profile)
    {
        var result = new List<(GameLocation, Building)>(2);
        if (profile == null)
            return result;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var owned = GetAllOwnedBuildingsForChild(profile, out _);
        for (int i = 0; i < owned.Count; i++)
        {
            var b = owned[i];
            if (!IsOwnedEstateBuilding(b, profile.ChildNpcId) || !IsRelocatableEstateBuilding(b))
                continue;
            var loc = FindLocationContainingBuilding(b, profile);
            if (loc == null
                || (terrLoc != null && (ReferenceEquals(loc, terrLoc)
                    || string.Equals(loc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }
            result.Add((loc, b));
        }
        return result;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.2.2 Clean Zone Migration for already-built buildings (same buildable map)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// v9.2.2 Zone kind an owned building belongs in: Coop / Barn -> <c>ranch</c>; Shed / Big Shed, Fish Pond and
    /// Shipping Bin -> <c>buildings</c>. The child's cottage and any building not owned by the child -> null.
    /// </summary>
    private static string? ResolveZoneKindForOwnedBuilding(Building? b, string childNpcId)
    {
        if (b?.modData == null || GrownChildBuildingCatalogService.IsChildCottage(b))
            return null;
        bool owned = (b.modData.TryGetValue(GrownChildRanchService.RanchOwnerModDataKey, out string? ranchOid)
                && string.Equals(ranchOid, childNpcId, StringComparison.OrdinalIgnoreCase))
            || IsOwnedEstateBuilding(b, childNpcId);
        if (!owned)
            return null;

        string bt = (b.buildingType.Value ?? string.Empty).Trim();
        if (bt.Contains("Coop", StringComparison.OrdinalIgnoreCase) || bt.Contains("Barn", StringComparison.OrdinalIgnoreCase))
            return TerritoryColoredZone.KindRanch;
        if (IsRelocatableEstateBuilding(b) || ShopHouse.IsOne(b))
            return TerritoryColoredZone.KindBuildings;
        return null;
    }

    /// <summary>
    /// v9.2.2 The child's own buildings on its buildable territory map standing (even partly) outside the matching
    /// painted zone kind, finished (no construction / upgrade) and with no farmer inside.
    /// </summary>
    public static List<(Building Building, string ZoneKind)> CollectZoneRelocationCandidates(GrownChildProfile? profile, GameLocation? terrLoc)
    {
        var result = new List<(Building, string)>(2);
        if (profile == null || terrLoc?.buildings == null || !terrLoc.IsBuildableLocation()
            || string.IsNullOrWhiteSpace(profile.ChildNpcId)
            || !string.Equals(terrLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            return result;
        }

        for (int i = 0; i < terrLoc.buildings.Count; i++)
        {
            var b = terrLoc.buildings[i];
            string? kind = ResolveZoneKindForOwnedBuilding(b, profile.ChildNpcId);
            if (kind == null || !GrownChildTerritoryHelper.HasColoredZones(profile, kind))
                continue;
            if (b.daysOfConstructionLeft.Value > 0 || b.daysUntilUpgrade.Value > 0)
                continue;
            var indoors = b.GetIndoors();
            // the child spends every afternoon in their shop: it moves with whoever works in it
            if (indoors != null && (indoors.farmers.Any() || indoors.characters.Any() && !ShopHouse.IsOne(b)))
                continue;

            int footW = Math.Max(1, b.tilesWide.Value);
            int footH = Math.Max(1, b.tilesHigh.Value);
            if (GrownChildTerritoryHelper.IsRectInsideColoredZones(profile, kind, b.tileX.Value, b.tileY.Value, footW, footH))
                continue;
            result.Add((b, kind));
        }
        return result;
    }

    /// <summary>
    /// v9.2.2 Host-only: moves each candidate building (same instance: animals, Shed interiors, pond fish / roe kept)
    /// to a valid footprint STRICTLY inside its painted zone kind (entrance / mailbox margin, siblings and reachability
    /// respected). Outdoor animals are tucked inside first. Buildings that do not fit stay intact (<paramref name="keptCount"/>).
    /// </summary>
    public static int RelocateOwnedBuildingsIntoColoredZones(GrownChildProfile? profile, out int keptCount)
    {
        keptCount = 0;
        if (!Context.IsMainPlayer || profile == null)
            return 0;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var candidates = CollectZoneRelocationCandidates(profile, terrLoc);
        if (terrLoc == null || candidates.Count == 0)
            return 0;

        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
        int moved = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            var (b, kind) = candidates[i];
            int footW = Math.Max(1, b.tilesWide.Value);
            int footH = Math.Max(1, b.tilesHigh.Value);
            string label = GetLocalizedBuildingName(b);

            bool spotOk = TryFindClearEstateSpot(terrLoc, profile, footW, footH, out Point spot, ignoreBuilding: b, preferredZoneKind: kind)
                && GrownChildTerritoryHelper.IsRectInsideColoredZones(profile, kind, spot.X, spot.Y, footW, footH)
                && (spot.X != b.tileX.Value || spot.Y != b.tileY.Value);
            if (spotOk && reachable.Count > 0)
            {
                bool frontReachable = false;
                for (int dx = 0; dx < footW && !frontReachable; dx++)
                    frontReachable = reachable.Contains(new Point(spot.X + dx, spot.Y + footH));
                spotOk = frontReachable;
            }
            if (!spotOk)
            {
                keptCount++;
                ModEntry.ModMonitor?.Log($"[GrownChildren][ZoneMigration] Kept '{profile.DisplayName}''s {label} at {terrLoc.NameOrUniqueName}({b.tileX.Value},{b.tileY.Value}): no valid {footW}x{footH + 1} spot inside the painted '{kind}' zone.", LogLevel.Info);
                continue;
            }

            // A secondary Coop / Barn must never steal the assigned Coop / Barn slot of the profile
            string assignedName = string.Equals(kind, TerritoryColoredZone.KindRanch, StringComparison.OrdinalIgnoreCase)
                ? ((b.buildingType.Value ?? string.Empty).Contains("Barn", StringComparison.OrdinalIgnoreCase)
                    ? profile.AssignedBarnIndoorsName
                    : profile.AssignedCoopIndoorsName)
                : string.Empty;
            bool isAssigned = string.IsNullOrWhiteSpace(assignedName)
                || string.Equals(assignedName, b.GetIndoorsName(), StringComparison.OrdinalIgnoreCase);
            string keepCoopName = profile.AssignedCoopIndoorsName, keepBarnName = profile.AssignedBarnIndoorsName;
            int keepCoopX = profile.AssignedCoopTileX, keepCoopY = profile.AssignedCoopTileY, keepCoopTier = profile.CoopTier;
            int keepBarnX = profile.AssignedBarnTileX, keepBarnY = profile.AssignedBarnTileY, keepBarnTier = profile.BarnTier;

            if (GrownChildRanchService.TryRelocateRanchBuildingAcrossMaps(profile, b, terrLoc, terrLoc, spot))
            {
                moved++;
                // v9.3.1 (P1-2): Refresh BFS reachability immediately so subsequent buildings see the updated footprint.
                GrownChildTerritoryHelper.InvalidateReachabilityCache(terrLoc.NameOrUniqueName);
                reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile);
                if (!isAssigned)
                {
                    profile.AssignedCoopIndoorsName = keepCoopName;
                    profile.AssignedCoopTileX = keepCoopX;
                    profile.AssignedCoopTileY = keepCoopY;
                    profile.CoopTier = keepCoopTier;
                    profile.AssignedBarnIndoorsName = keepBarnName;
                    profile.AssignedBarnTileX = keepBarnX;
                    profile.AssignedBarnTileY = keepBarnY;
                    profile.BarnTier = keepBarnTier;
                }
            }
            else
            {
                keptCount++;
            }
        }

        if (moved > 0)
        {
            GrownChildTerritoryHelper.InvalidateReachabilityCache(terrLoc.NameOrUniqueName);
            GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
            GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
            GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
            GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
        ModEntry.ModMonitor?.Log($"[GrownChildren][ZoneMigration] '{profile.DisplayName}' zone building relocation on '{terrLoc.NameOrUniqueName}': moved={moved}, kept={keptCount}.", LogLevel.Info);
        return moved;
    }

    /// <summary>
    /// v9.2.2 Asks the child's owner (FIFO launcher, never over another dialogue) whether the existing buildings should
    /// move into the newly painted ranch / buildings zones. Host owner applies directly; a Co-op Farmhand owner sends a
    /// clean request and the Host revalidates everything.
    /// </summary>
    public const string FollowUpOfferZoneBuildingRelocation = "OfferZoneBuildingRelocation";

    /// <summary>
    /// v9.3.1 (P2-12): True when at least one candidate building has a matching painted zone whose dimensions can
    /// physically hold its footprint (and on Host, a genuinely clear reachable spot exists).
    /// </summary>
    internal static bool HasAnyCandidateBuildingToRelocateWithFit(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var candidates = CollectZoneRelocationCandidates(profile, terrLoc);
        return HasAnyCandidateWithPotentialZoneFit(profile, terrLoc, candidates);
    }

    private static bool HasAnyCandidateWithPotentialZoneFit(GrownChildProfile profile, GameLocation? terrLoc, List<(Building Building, string Kind)> candidates)
    {
        if (profile == null || terrLoc == null || candidates == null || candidates.Count == 0)
            return false;

        var reachable = Context.IsMainPlayer
            ? GrownChildTerritoryHelper.GetReachableTilesForTerritory(terrLoc, profile)
            : null;
        for (int i = 0; i < candidates.Count; i++)
        {
            var (b, kind) = candidates[i];
            int footW = Math.Max(1, b.tilesWide.Value);
            int footH = Math.Max(1, b.tilesHigh.Value);
            var zones = GrownChildTerritoryHelper.GetColoredZones(profile, kind);
            Rectangle bb = GrownChildTerritoryHelper.ComputeBoundingRect(zones);
            if (bb.Width < footW || bb.Height < footH)
                continue;

            if (!Context.IsMainPlayer)
                return true;

            if (TryFindClearEstateSpot(terrLoc, profile, footW, footH, out Point spot, ignoreBuilding: b, preferredZoneKind: kind)
                && GrownChildTerritoryHelper.IsRectInsideColoredZones(profile, kind, spot.X, spot.Y, footW, footH)
                && (spot.X != b.tileX.Value || spot.Y != b.tileY.Value))
            {
                if (reachable != null && reachable.Count > 0)
                {
                    bool frontReachable = false;
                    for (int dx = 0; dx < footW && !frontReachable; dx++)
                        frontReachable = reachable.Contains(new Point(spot.X + dx, spot.Y + footH));
                    if (!frontReachable)
                        continue;
                }
                return true;
            }
        }

        return false;
    }

    public static void OfferZoneBuildingRelocation(string? childNpcId, Farmer? owner)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || owner == null)
            return;
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var prof) || prof == null)
            return;
        var initialLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(prof);
        var initialCandidates = CollectZoneRelocationCandidates(prof, initialLoc);
        if (initialCandidates.Count == 0 || !HasAnyCandidateWithPotentialZoneFit(prof, initialLoc, initialCandidates))
            return;

        string cid = childNpcId;
        GrownChildMenuLauncher.Enqueue(
            tag: $"ZoneBuildingRelocation:{cid}",
            owner: owner,
            openAction: () =>
            {
                if (!Context.IsWorldReady || Game1.currentLocation == null)
                    return;
                if (!GrownChildRegistryService.Instance.TryGetProfile(cid, out var live) || live == null)
                    return;
                var liveLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(live);
                var liveCandidates = CollectZoneRelocationCandidates(live, liveLoc);
                if (liveCandidates.Count == 0 || !HasAnyCandidateWithPotentialZoneFit(live, liveLoc, liveCandidates))
                    return;

                var tokens = new { childName = live.DisplayName };
                var responses = new[]
                {
                    new Response("zone_buildings_move", I18n.Get("grown_child.territory.zone_buildings.opt_move", tokens)),
                    new Response("zone_buildings_keep", I18n.Get("grown_child.territory.zone_buildings.opt_keep", tokens))
                };
                NpcActionExecutor.MarkVbDialogueOpened();
                Game1.currentLocation.createQuestionDialogue(
                    I18n.Get("grown_child.territory.zone_buildings.question", tokens),
                    responses,
                    (_, answer) =>
                    {
                        if (answer != "zone_buildings_move")
                            return;
                        if (Context.IsMainPlayer)
                            ApplyZoneBuildingRelocationOnHost(cid, showLocalFeedback: true, notifyFarmerId: 0L);
                        else
                            ModEntry.MultiplayerSync?.SendChildZoneBuildingRelocationRequest(cid);
                    });
            },
            fromQuestionDialogue: false,
            maxWaitTicks: 1800UL);
    }

    /// <summary>v9.2.2 Host: runs the zone building relocation and reports the honest result (local HUD or private notice).</summary>
    public static void ApplyZoneBuildingRelocationOnHost(string? childNpcId, bool showLocalFeedback, long notifyFarmerId)
    {
        if (!Context.IsMainPlayer || string.IsNullOrWhiteSpace(childNpcId))
            return;
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;

        int moved = RelocateOwnedBuildingsIntoColoredZones(profile, out int kept);
        if (moved == 0 && kept == 0)
            return;

        string msg = moved > 0 && kept == 0
            ? I18n.Get("grown_child.territory.zone_buildings.moved", new { childName = profile.DisplayName, count = moved.ToString() })
            : moved > 0
                ? I18n.Get("grown_child.territory.zone_buildings.partial", new { childName = profile.DisplayName, moved = moved.ToString(), kept = kept.ToString() })
                : I18n.Get("grown_child.territory.zone_buildings.none_fit", new { childName = profile.DisplayName });
        int hudType = moved > 0 ? HUDMessage.achievement_type : HUDMessage.newQuest_type;

        if (showLocalFeedback)
        {
            Game1.playSound(moved > 0 ? "coin" : "cancel");
            Game1.addHUDMessage(new HudNotice(msg, hudType));
        }
        else if (notifyFarmerId != 0L)
        {
            ModEntry.MultiplayerSync?.SendPrivateNotice(notifyFarmerId, msg, isError: false, hudType: hudType);
        }
    }

    /// <summary>
    /// v9.1.1 (Q03) Fair resale value of a child-owned estate building on liquidation: half of its build cost, plus the
    /// fish living in a pond, the pond output and the child's own machines (and their output) inside a shed.
    /// </summary>
    public static int GetFairEstateLiquidationGold(Building? b, string childNpcId)
    {
        if (b == null)
            return 0;
        string bt = (b.buildingType.Value ?? string.Empty).Trim();
        int gold;
        if (b is ShippingBin || bt.Equals("Shipping Bin", StringComparison.OrdinalIgnoreCase))
            gold = ShippingBinCostGold / 2;
        else if (b is FishPond || bt.Equals("Fish Pond", StringComparison.OrdinalIgnoreCase))
            gold = FishPondCostGold / 2;
        else if (bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase))
            gold = (ShedCostGold + BigShedCostGold) / 2;
        else if (ShopHouse.IsOne(b))
            gold = ShopHouse.Price / 2;
        else
            gold = ShedCostGold / 2;

        if (b is FishPond pond)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(pond.fishType.Value) && pond.currentOccupants.Value > 0
                    && ItemRegistry.Create(pond.fishType.Value, 1, 0, allowNull: true) is StardewValley.Object fish)
                {
                    gold += GrownChildHarvestMath.GetNeutralSellPrice(fish) * pond.currentOccupants.Value;
                }
                if (pond.output.Value is StardewValley.Object pondOut)
                    gold += GrownChildHarvestMath.GetNeutralSellPrice(pondOut) * Math.Max(1, pondOut.Stack);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Fish pond liquidation value fallback: {ex.Message}", LogLevel.Trace);
            }
        }

        var indoors = b.GetIndoors();
        if (indoors?.objects != null)
        {
            foreach (var obj in indoors.objects.Values)
            {
                if (obj == null || !GrownChildTerritoryHelper.IsChildOwnedMachine(obj, childNpcId))
                    continue;
                gold += GrownChildHarvestMath.GetNeutralSellPrice(obj);
                if (obj.heldObject.Value is StardewValley.Object held && held is not StardewValley.Objects.Chest)
                    gold += GrownChildHarvestMath.GetNeutralSellPrice(held) * Math.Max(1, held.Stack);
            }
        }
        return gold;
    }

    /// <summary>
    /// v9.1.1 (Q01): when the child's territory does not allow buildings, the movable buildings live on another map
    /// (e.g. the Farm) and "Move building" opens the camera there. Returns that map's label (empty otherwise).
    /// </summary>
    public static string ResolveRemoteMoveMapLabel(GrownChildProfile? profile)
    {
        if (profile == null)
            return string.Empty;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || terrLoc.IsBuildableLocation())
            return string.Empty;

        var owned = GetAllOwnedBuildingsForChild(profile, out _);
        for (int i = 0; i < owned.Count; i++)
        {
            var loc = FindLocationContainingBuilding(owned[i], profile);
            if (loc != null && loc.IsBuildableLocation() && !ReferenceEquals(loc, terrLoc))
                return GrownChildTerritoryHelper.ResolveLocationDisplayLabel(loc, loc.NameOrUniqueName);
        }
        return string.Empty;
    }

    /// <summary>v9.1.1 (Q01) Tooltip of the "Move building" button, naming the remote map when it is not the territory.</summary>
    public static string ResolveMoveBuildingTooltip(GrownChildProfile? profile)
    {
        string remote = ResolveRemoteMoveMapLabel(profile);
        return string.IsNullOrEmpty(remote)
            ? I18n.Get("grown_child.hub.tip.btn_move")
            : I18n.Get("grown_child.hub.tip.btn_move_on_map", new { location = remote });
    }

    public static List<Building> GetAllOwnedBuildingsForChild(GrownChildProfile? profile, out GameLocation? hostLoc)
    {
        var result = new List<Building>();
        hostLoc = null;

        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return result;

        var seen = new HashSet<Building>();
        var primaryLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var searchLocs = new List<GameLocation>();
        if (primaryLoc != null)
            searchLocs.Add(primaryLoc);

        foreach (var extra in GrownChildIndependenceService.GetAllBuildableOutdoorLocations())
        {
            if (extra != null && !searchLocs.Any(l => ReferenceEquals(l, extra)))
                searchLocs.Add(extra);
        }

        // 1. Assigned cottage (only if built, never IslandFarmHouse)
        if (profile.Territory?.UsesExistingHouse != true)
        {
            var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
            if (cottage != null && seen.Add(cottage))
            {
                result.Add(cottage);
                hostLoc ??= FindLocationContainingBuilding(searchLocs, cottage);
            }
        }

        // 2. Ranch & Estate buildings
        for (int li = 0; li < searchLocs.Count; li++)
        {
            var loc = searchLocs[li];
            if (loc.buildings == null)
                continue;

            for (int bi = 0; bi < loc.buildings.Count; bi++)
            {
                var b = loc.buildings[bi];
                if (b == null)
                    continue;

                bool owned = (b.modData != null
                        && b.modData.TryGetValue(GrownChildRanchService.RanchOwnerModDataKey, out string? ranchOid)
                        && string.Equals(ranchOid, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))
                    || IsOwnedEstateBuilding(b, profile.ChildNpcId);
                if (!owned)
                    continue;

                if (seen.Add(b))
                {
                    result.Add(b);
                    hostLoc ??= loc;
                }
            }
        }

        hostLoc ??= primaryLoc;
        return result;
    }

    public static string GetLocalizedBuildingName(Building? b)
    {
        if (b == null)
            return I18n.Get("grown_child.estate.building.shed");

        if (GrownChildBuildingCatalogService.IsBigChildCottage(b))
            return I18n.Get("grown_child.big_cottage.name");
        if (GrownChildBuildingCatalogService.IsChildCottage(b))
            return I18n.Get("grown_child.estate.building.cottage");
        if (ShopHouse.IsOne(b))
            return I18n.Get("shop.child.name");

        string bt = (b.buildingType.Value ?? string.Empty).Trim();
        if (b is ShippingBin || bt.Equals("Shipping Bin", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.estate.building.shipping_bin");
        if (b is FishPond || bt.Equals("Fish Pond", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.estate.building.fish_pond");
        if (bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.estate.building.big_shed");
        if (bt.Equals("Shed", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.estate.building.shed");
        if (bt.Equals("Deluxe Barn", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.ledger.detail.deluxe_barn");
        if (bt.Equals("Big Barn", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.ledger.detail.big_barn");
        if (bt.Contains("Barn", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.ranch_place.building.barn");
        if (bt.Equals("Deluxe Coop", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.ledger.detail.deluxe_coop");
        if (bt.Equals("Big Coop", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.ledger.detail.big_coop");
        if (bt.Contains("Coop", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("grown_child.ranch_place.building.coop");

        return string.IsNullOrWhiteSpace(bt) ? I18n.Get("grown_child.estate.building.shed") : bt;
    }

    public static string GetLocalizedKindName(string estateKind) => I18n.Get(KeyOfKind(estateKind));

    private static string KeyOfKind(string estateKind)
    {
        return (estateKind ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "shippingbin" or "shipping bin" => "grown_child.estate.building.shipping_bin",
            "fishpond" or "fish pond" => "grown_child.estate.building.fish_pond",
            "bigshed" or "big shed" => "grown_child.estate.building.big_shed",
            "childshop" or "juxxan.valleybuddies_childshop" => "shop.child.name",
            "bigchildcottage" or "juxxan.valleybuddies_bigchildcottage" => "grown_child.big_cottage.name",
            "childcottage" or "juxxan.valleybuddies_childcottage" => "grown_child.estate.building.cottage",
            "coop" => "grown_child.ranch_place.building.coop",
            "bigcoop" or "big coop" => "grown_child.ledger.detail.big_coop",
            "deluxecoop" or "deluxe coop" => "grown_child.ledger.detail.deluxe_coop",
            "barn" => "grown_child.ranch_place.building.barn",
            "bigbarn" or "big barn" => "grown_child.ledger.detail.big_barn",
            "deluxebarn" or "deluxe barn" => "grown_child.ledger.detail.deluxe_barn",
            _ => "grown_child.estate.building.shed"
        };
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. Viewport-Free Estate Plot Planner
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsPatchValidForChildEstate(
        GameLocation loc,
        GrownChildProfile profile,
        int originX,
        int originY,
        int footW,
        int footH,
        Building? ignoreBuilding,
        out string? conflictingSiblingName,
        bool ignoreCharactersAndAnimals = false)
    {
        conflictingSiblingName = null;
        if (loc == null || profile == null)
            return false;

        if (!GrownChildRanchService.IsPatchClearForRanchBuilding(loc, originX, originY, footW, footH, ignoreBuilding, ignoreCharactersAndAnimals, allowClearableNaturalDebris: true, ownerChildNpcId: profile.ChildNpcId))
            return false;

        Rectangle fullRect = new(originX, originY, footW, footH + 1);
        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
            loc.NameOrUniqueName, fullRect, profile.ChildNpcId, out conflictingSiblingName))
        {
            return false;
        }

        // v9.2.1 Always enforce house-door and mailbox safety margin regardless of whether HasBounds is set
        for (int dy = 0; dy < footH + 1; dy++)
        {
            for (int dx = 0; dx < footW; dx++)
            {
                if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, originX + dx, originY + dy))
                    return false;
            }
        }

        if (profile.Territory != null
            && profile.Territory.HasBounds
            && string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            for (int dy = 0; dy < footH + 1; dy++)
            {
                for (int dx = 0; dx < footW; dx++)
                {
                    if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, new Point(originX + dx, originY + dy)))
                        return false;
                }
            }
        }

        return true;
    }

    public static bool TryFindClearEstateSpot(
        GameLocation loc,
        GrownChildProfile profile,
        int footW,
        int footH,
        out Point originTile,
        Building? ignoreBuilding = null,
        string? preferredZoneKind = null)
    {
        originTile = Point.Zero;
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0 || profile == null)
            return false;

        // v9.4.1 Every candidate tile is checked by the same rules as before; the planner then decides which one is the
        // sensible place (routes, lanes, roofs, gardens, tidy rows) instead of taking the nearest rectangle.
        Point anchor = ResolveTerritoryAnchor(loc, profile);
        var planner = new GrownChildSitePlanner(loc, profile, ignoreBuilding);
        bool onTerrMap = string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);
        bool hasBounds = profile.Territory != null && profile.Territory.HasBounds;

        // Origins whose footprint plus front row fit inside an area
        Rectangle OriginsInside(Rectangle area)
            => new(area.Left, area.Top, Math.Max(0, area.Width - footW + 1), Math.Max(0, area.Height - footH));

        bool InsideBounds(Point at)
            => !hasBounds || !onTerrMap || OriginsInside(profile.Territory!.GetBoundsRect()).Contains(at);

        // v9.2.0 Case 0: Prioritize matching colored zones (Amber "ranch" or Blue "buildings") before general bounds
        if (!string.IsNullOrWhiteSpace(preferredZoneKind)
            && onTerrMap
            && GrownChildTerritoryHelper.HasColoredZones(profile, preferredZoneKind))
        {
            var zones = GrownChildTerritoryHelper.GetColoredZones(profile, preferredZoneKind);
            Rectangle all = Rectangle.Empty;
            var origins = new List<Rectangle>(zones.Count);
            for (int zi = 0; zi < zones.Count; zi++)
            {
                Rectangle one = OriginsInside(zones[zi].ToRectangle());
                if (one.Width <= 0 || one.Height <= 0)
                    continue;
                origins.Add(one);
                all = all == Rectangle.Empty ? one : Rectangle.Union(all, one);
            }

            bool InsideZone(Point at)
            {
                for (int i = 0; i < origins.Count; i++)
                {
                    if (origins[i].Contains(at))
                        return InsideBounds(at);
                }
                return false;
            }

            if (origins.Count > 0 && planner.TryPick(all, footW, footH, anchor, InsideZone, out originTile))
                return true;
        }

        // Case A: Strict search inside assigned TerritoryBounds (or painted ColoredZones when present).
        // The bounds are places of the territory map: on any other map they would mean nothing.
        if (hasBounds && onTerrMap)
        {
            Rectangle territory = OriginsInside(profile.Territory!.GetBoundsRect());
            if (onTerrMap && GrownChildTerritoryHelper.HasColoredZones(profile))
            {
                // v9.2.1 Never leak into the empty gap between painted zones, and avoid stomping Crops (2 passes:
                // Pass 0 avoids both Crops and Artisan zones; Pass 1 allows Artisan zones as last resort, never Crops).
                static bool RectTouchesKind(GrownChildProfile p, string kind, int rx, int ry, int rw, int rh)
                {
                    if (!GrownChildTerritoryHelper.HasColoredZones(p, kind))
                        return false;
                    for (int dy = 0; dy < rh; dy++)
                    {
                        for (int dx = 0; dx < rw; dx++)
                        {
                            if (GrownChildTerritoryHelper.IsTileInsideColoredZones(p, kind, rx + dx, ry + dy))
                                return true;
                        }
                    }
                    return false;
                }

                for (int pass = 0; pass < 2; pass++)
                {
                    bool avoidArtisan = pass == 0;
                    bool Accept(Point at)
                        => GrownChildTerritoryHelper.IsRectInsideColoredZones(profile, null, at.X, at.Y, footW, footH + 1)
                            && !RectTouchesKind(profile, TerritoryColoredZone.KindCrops, at.X, at.Y, footW, footH + 1)
                            && !(avoidArtisan && RectTouchesKind(profile, TerritoryColoredZone.KindArtisan, at.X, at.Y, footW, footH + 1));
                    if (planner.TryPick(territory, footW, footH, anchor, Accept, out originTile))
                        return true;
                }

                return false;
            }

            return planner.TryPick(territory, footW, footH, anchor, accept: null, out originTile);
        }

        // Case B: No territory painted: as close to home as a sensible place allows
        return planner.TryPick(GrownChildSitePlanner.Around(anchor), footW, footH, anchor, accept: null, out originTile);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Progressive Autonomous Construction Ladder (Buildable & Patio Modes)
    // ─────────────────────────────────────────────────────────────────────────

    private void TryRunDailyAutonomousExpansion()
    {
        if (!GrownChildEconomyService.IsEconomyEnabled())
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent)
                continue;
            bool isArtisanWorkshop = GrownChildRanchService.IsArtisanWorkshopMode(profile);
            if (!profile.IsExpansionActive && !isArtisanWorkshop)
                continue;

            profile.Territory ??= new ChildTerritoryData();
            if (profile.Territory.LastAutonomousBuildTotalDay > 0
                && (Game1.Date.TotalDays - profile.Territory.LastAutonomousBuildTotalDay) < AutonomousBuildCooldownDays)
            {
                continue;
            }

            TryBuildNextStepForChild(profile, bypassCooldown: false, instantComplete: false, out _);
        }
    }

    /// <summary>
    /// Evaluates and executes the next autonomous construction (or patio artisan step on non-buildable maps)
    /// for <paramref name="profile"/>. Also invoked by QA command <c>vb_gc_estate build_next</c>.
    /// </summary>
    public bool TryBuildNextStepForChild(
        GrownChildProfile? profile,
        bool bypassCooldown,
        bool instantComplete,
        out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || !profile.IsIndependent)
        {
            report = "Requires Host and an independent grown child.";
            return false;
        }

        profile.Territory ??= new ChildTerritoryData();
        bool isArtisanWorkshop = GrownChildRanchService.IsArtisanWorkshopMode(profile);
        if (!profile.IsExpansionActive && !isArtisanWorkshop)
        {
            report = $"'{profile.DisplayName}' has not unlocked Act 3 Grand Expansion yet (run 'vb_gc_estate unlock_expansion').";
            return false;
        }

        if (!bypassCooldown
            && profile.Territory.LastAutonomousBuildTotalDay > 0
            && (Game1.Date.TotalDays - profile.Territory.LastAutonomousBuildTotalDay) < AutonomousBuildCooldownDays)
        {
            int rem = AutonomousBuildCooldownDays - (Game1.Date.TotalDays - profile.Territory.LastAutonomousBuildTotalDay);
            report = $"Build cooldown active ({rem} day(s) remaining).";
            return false;
        }

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
        {
            report = "Territory location is not loaded.";
            return false;
        }

        // Non-buildable territory (e.g. IslandWest vanilla): outdoor artisan patio progression!
        if (!terrLoc.IsBuildableLocation())
        {
            return TryExpandArtisanPatioInNonBuildableTerritory(profile, terrLoc, instantComplete, out report);
        }

        // v9.4.1: a Shipping Bin or a Fish Pond used to swallow the wood and stone of the first Coop again and again
        if (!instantComplete && GrownChildRanchService.IsPreparingFirstCoop(profile))
        {
            report = $"'{profile.DisplayName}' keeps every material for the first Coop.";
            return false;
        }

        // Max 1 building currently under construction or upgrading in the child's territory
        var ownedBuildings = GetAllOwnedBuildingsForChild(profile, out _);
        if (ownedBuildings.Any(b => b != null && (b.daysOfConstructionLeft.Value > 0 || b.daysUntilUpgrade.Value > 0)))
        {
            report = $"'{profile.DisplayName}' already has a building under construction or upgrade.";
            return false;
        }

        Point anchor = ResolveTerritoryAnchor(terrLoc, profile);

        // Step 1: Shipping Bin (if none on map or nearest > 35 tiles away)
        // v9.0 Steps the player vetoed by demolishing them are skipped until the matching task is re-enabled
        var terrData = profile.Territory;
        // v9.1.1 (Q03): steps only count buildings that stand in the CURRENT territory (a Shed / Pond left on another
        // map does not block or feed the estate where the child now lives and works).
        var terrOwned = ownedBuildings.Where(b => terrLoc.buildings.Contains(b)).ToList();
        bool hasOwnedBin = terrOwned.Any(b => b is ShippingBin || string.Equals(b.buildingType.Value, "Shipping Bin", StringComparison.OrdinalIgnoreCase));
        if (!hasOwnedBin && !terrData.IsEstateKindRemovedByPlayer("ShippingBin"))
        {
            Vector2 nearestBin = GrownChildMiniFarmService.FindNearestShippingBinTile(terrLoc, anchor.ToVector2());
            bool needsBin = nearestBin == Vector2.Zero || Vector2.Distance(nearestBin, anchor.ToVector2()) > 35f;
            if (needsBin)
            {
                if (!HasFundsAndMaterials(profile, ShippingBinCostGold, ShippingBinCostWood, 0, bypassResources: instantComplete))
                {
                    report = $"Needs {ShippingBinCostGold}g and {ShippingBinCostWood} Wood for Shipping Bin.";
                    return false;
                }
                return ConstructVanillaEstateBuilding(
                    profile, terrLoc, "Shipping Bin", "ShippingBin", footW: 2, footH: 1,
                    ShippingBinCostGold, ShippingBinCostWood, 0, constructionDays: 0, instantComplete, out report);
            }
        }

        // Step 2: Fish Pond (5x5, 5,000g + 200 Stone)
        bool hasOwnedPond = terrOwned.Any(b => b is FishPond || string.Equals(b.buildingType.Value, "Fish Pond", StringComparison.OrdinalIgnoreCase));
        if (profile.Territory.HasTask("fish_pond") && !hasOwnedPond && !terrData.IsEstateKindRemovedByPlayer("FishPond")
            && !ShouldFishPondWaitForStone(profile, terrOwned))
        {
            if (!HasFundsAndMaterials(profile, FishPondCostGold, 0, FishPondCostStone, bypassResources: instantComplete))
            {
                report = $"Needs {FishPondCostGold}g and {FishPondCostStone} Stone for Fish Pond.";
                return false;
            }
            return ConstructVanillaEstateBuilding(
                profile, terrLoc, "Fish Pond", "FishPond", footW: 5, footH: 5,
                FishPondCostGold, 0, FishPondCostStone, constructionDays: 2, instantComplete, out report);
        }

        // Step 3: Shed (7x3, 15,000g + 300 Wood)
        var ownedShed = terrOwned.FirstOrDefault(b =>
            string.Equals(b.buildingType.Value, "Shed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(b.buildingType.Value, "Big Shed", StringComparison.OrdinalIgnoreCase));
        bool shedVetoed = terrData.IsEstateKindRemovedByPlayer("Shed") || terrData.IsEstateKindRemovedByPlayer("BigShed");
        if (profile.Territory.HasTask("artisan") && ownedShed == null && !shedVetoed)
        {
            if (!HasFundsAndMaterials(profile, ShedCostGold, ShedCostWood, 0, bypassResources: instantComplete))
            {
                report = $"Needs {ShedCostGold}g and {ShedCostWood} Wood for Shed.";
                return false;
            }
            return ConstructVanillaEstateBuilding(
                profile, terrLoc, "Shed", "Shed", footW: 7, footH: 3,
                ShedCostGold, ShedCostWood, 0, constructionDays: 2, instantComplete, out report);
        }

        // Step 4: Big Shed upgrade in-place (when Shed is finished and has >= 4 child machines inside)
        if (profile.Territory.HasTask("artisan")
            && ownedShed != null
            && string.Equals(ownedShed.buildingType.Value, "Shed", StringComparison.OrdinalIgnoreCase)
            && ownedShed.daysOfConstructionLeft.Value <= 0
            && ownedShed.daysUntilUpgrade.Value <= 0)
        {
            var shedIndoors = ownedShed.GetIndoors();
            int machineCount = CountChildOwnedMachinesInLocation(shedIndoors, profile.ChildNpcId);
            if (machineCount >= 4 || instantComplete)
            {
                if (!HasFundsAndMaterials(profile, BigShedCostGold, BigShedCostWood, BigShedCostStone, bypassResources: instantComplete))
                {
                    report = $"Needs {BigShedCostGold}g, {BigShedCostWood} Wood and {BigShedCostStone} Stone for Big Shed upgrade.";
                    return false;
                }
                return UpgradeShedToBigShedInPlace(profile, terrLoc, ownedShed, instantComplete, out report);
            }
        }

        // Step 5: Expansion Coop (any career that unlocked ranching, already owns a Shed, and has no Coop flow
        // running through Robin errands; respects a parent's ranch deferral)
        bool hasAnyCoop = ownedBuildings.Any(b => (b.buildingType.Value ?? string.Empty).Contains("Coop", StringComparison.OrdinalIgnoreCase))
            || GrownChildRanchService.FindOwnedCoop(profile) != null;
        if (IsEligibleForAutonomousExpansionCoop(profile) && ownedShed != null && !hasAnyCoop
            && !terrData.IsEstateKindRemovedByPlayer("Coop"))
        {
            if (!HasFundsAndMaterials(profile, ExpansionCoopCostGold, ExpansionCoopCostWood, ExpansionCoopCostStone, bypassResources: instantComplete))
            {
                report = $"Needs {ExpansionCoopCostGold}g, {ExpansionCoopCostWood} Wood and {ExpansionCoopCostStone} Stone for Expansion Coop.";
                return false;
            }
            return ConstructVanillaEstateBuilding(
                profile, terrLoc, "Coop", "Coop", footW: 6, footH: 3,
                ExpansionCoopCostGold, ExpansionCoopCostWood, ExpansionCoopCostStone, constructionDays: 2, instantComplete, out report);
        }

        report = $"All autonomous estate milestones are already completed for '{profile.DisplayName}' on '{terrLoc.NameOrUniqueName}'.";
        return false;
    }

    /// <summary>
    /// v9.4.1 The Fish Pond needs 200 Stone and nothing else of the valley's; the Shed only needs Wood. While stone is out of
    /// reach (quarry closed, Robin too expensive) the Shed goes first: a child used to sit on 20,000g+ for seasons waiting
    /// for stone that did not exist. Shared by the real builder, the Hub forecast and, through it, the gathering trips.
    /// </summary>
    private static bool ShouldFishPondWaitForStone(GrownChildProfile profile, List<Building> ownedHere)
    {
        if (profile.Territory == null || profile.Territory.StoneCount >= FishPondCostStone || !profile.Territory.HasTask("artisan")
            || profile.Territory.IsEstateKindRemovedByPlayer("Shed") || profile.Territory.IsEstateKindRemovedByPlayer("BigShed"))
            return false;
        for (int i = 0; i < ownedHere.Count; i++)
        {
            string kind = ownedHere[i]?.buildingType.Value ?? string.Empty;
            if (kind.Equals("Shed", StringComparison.OrdinalIgnoreCase) || kind.Equals("Big Shed", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        // With the wood of the Shed already in the backpack there is nothing to wait for either
        return profile.Territory.WoodCount >= ShedCostWood
            || GrownChildResourceGatheringService.IsStoneOutOfReach(profile, FishPondCostStone - profile.Territory.StoneCount);
    }

    /// <summary>The shop of a child: where the parent has chosen, or beside their home. Nothing when there is no room for it.</summary>
    internal Building? RaiseShop(GrownChildProfile profile, GameLocation place, Point? chosen, int days)
    {
        const int wide = ShopHouse.Cols, tall = ShopHouse.Rows;
        Point at;
        if (chosen is { } spot
            && GrownChildRanchService.IsPatchClearForRanchBuilding(place, spot.X, spot.Y, wide, tall, ignoreCharactersAndAnimals: true, ownerChildNpcId: profile.ChildNpcId)
            && !GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(place.NameOrUniqueName, new Rectangle(spot.X, spot.Y, wide, tall + 1), profile.ChildNpcId, out _))
        {
            at = spot;
        }
        else if (!GrownChildRanchService.TryFindClearRanchSpot(place, GrownChildIndependenceService.GetCottageDoorExteriorTile(profile), wide, tall, out at, ignoreCharactersAndAnimals: true, profile: profile)
            && !TryFindClearEstateSpot(place, profile, wide, tall, out at, preferredZoneKind: TerritoryColoredZone.KindBuildings))
        {
            return null;
        }

        GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(place, at.X, at.Y, wide, tall, creditBackpackProfile: profile);
        if (Building.CreateInstanceFromId(ShopHouse.BuildingId, new Vector2(at.X, at.Y)) is not { } house)
            return null;
        house.owner.Value = profile.OwnerFarmerId;
        house.parentLocationName.Value = place.NameOrUniqueName;
        house.daysOfConstructionLeft.Value = days;
        house.modData[EstateOwnerModDataKey] = profile.ChildNpcId;
        house.modData[EstateKindModDataKey] = ShopHouse.Kind;
        house.modData[EstateNotifiedModDataKey] = "true";
        house.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
        ShopHouse.Dress(house, profile);
        place.buildings.Add(house);
        house.load();
        house.updateInteriorWarps();
        GrownChildRanchService.EvacuateEntitiesFromRanchFootprint(place, at.X, at.Y, wide, tall);
        InvalidateFootprintWalkability(place, at.X, at.Y, wide, tall);
        GrownChildTerritoryHelper.InvalidateReachabilityCache(place.NameOrUniqueName);
        if (days > 0)
            RobinWork.Send(house);
        GrownChildYard.Tidy(profile);
        ModEntry.ModMonitor?.Log($"[Shop] The shop of {profile.DisplayName} goes at ({at.X},{at.Y}) in {place.NameOrUniqueName}, ready in {days} days", LogLevel.Trace);
        return house;
    }

    private bool ConstructVanillaEstateBuilding(
        GrownChildProfile profile,
        GameLocation terrLoc,
        string vanillaBuildingType,
        string estateKind,
        int footW,
        int footH,
        int costGold,
        int costWood,
        int costStone,
        int constructionDays,
        bool instantComplete,
        out string report)
    {
        string preferredZone = string.Equals(estateKind, "Coop", StringComparison.OrdinalIgnoreCase)
            || string.Equals(estateKind, "Barn", StringComparison.OrdinalIgnoreCase)
            ? TerritoryColoredZone.KindRanch
            : TerritoryColoredZone.KindBuildings;
        if (!TryFindClearEstateSpot(terrLoc, profile, footW, footH, out Point buildTile, preferredZoneKind: preferredZone))
        {
            int obstaclesLeft = GrownChildTerritoryWorkDirector.IsZonePreparationEligible(profile)
                ? GrownChildTerritoryWorkDirector.CountRemainingZoneObstacles(terrLoc, profile, stopAt: 999)
                : 0;
            report = obstaclesLeft > 0
                ? $"Preparing expansion zone first: {obstaclesLeft} natural obstacle(s) left inside '{profile.DisplayName}'s territory on '{terrLoc.NameOrUniqueName}' before a {footW}x{footH + 1} {vanillaBuildingType} patch is free."
                : $"No clear {footW}x{footH + 1} patch found for {vanillaBuildingType} inside '{profile.DisplayName}'s territory on '{terrLoc.NameOrUniqueName}'.";
            return false;
        }

        // Clear validated natural debris & grass under footprint (matching Robin's vanilla construction behavior, 100% player-safe);
        // the child keeps the cleared Wood / Stone / Fiber in their Backpack.
        GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(terrLoc, buildTile.X, buildTile.Y, footW, footH, creditBackpackProfile: profile);

        Building? b = Building.CreateInstanceFromId(vanillaBuildingType, new Vector2(buildTile.X, buildTile.Y));
        if (b == null)
        {
            report = $"Building.CreateInstanceFromId(\"{vanillaBuildingType}\") returned null.";
            return false;
        }

        b.owner.Value = profile.OwnerFarmerId;
        b.parentLocationName.Value = terrLoc.NameOrUniqueName;
        b.daysOfConstructionLeft.Value = instantComplete ? 0 : constructionDays;
        b.modData[EstateOwnerModDataKey] = profile.ChildNpcId;
        b.modData[EstateKindModDataKey] = estateKind;
        b.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
        if (string.Equals(estateKind, "Coop", StringComparison.OrdinalIgnoreCase)
            || string.Equals(estateKind, "Barn", StringComparison.OrdinalIgnoreCase))
        {
            b.modData[GrownChildRanchService.RanchOwnerModDataKey] = profile.ChildNpcId;
            b.modData[GrownChildRanchService.RanchKindModDataKey] = vanillaBuildingType;
        }

        terrLoc.buildings.Add(b);
        b.load();
        try
        {
            // Point interior exits (Shed / Coop) back to THIS map, also on external modded farms and IslandWest
            b.updateInteriorWarps();
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] updateInteriorWarps failed for {vanillaBuildingType} on '{terrLoc.NameOrUniqueName}': {ex.Message}", LogLevel.Warn);
        }
        GrownChildRanchService.EvacuateEntitiesFromRanchFootprint(terrLoc, buildTile.X, buildTile.Y, footW, footH);
        InvalidateFootprintWalkability(terrLoc, buildTile.X, buildTile.Y, footW, footH);
        GrownChildTerritoryHelper.InvalidateReachabilityCache(terrLoc.NameOrUniqueName);

        if (!instantComplete && b.daysOfConstructionLeft.Value > 0)
        {
            try
            {
                Game1.netWorldState.Value?.UpdateUnderConstruction();
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] UpdateUnderConstruction failed: {ex.Message}", LogLevel.Debug);
            }
        }

        DeductFundsAndMaterials(profile, costGold, costWood, costStone, estateKind, instantComplete);
        profile.Territory.LastAutonomousBuildTotalDay = Game1.Date.TotalDays;

        if (string.Equals(estateKind, "Coop", StringComparison.OrdinalIgnoreCase))
        {
            profile.AssignedCoopIndoorsName = b.GetIndoorsName() ?? string.Empty;
            profile.AssignedCoopTileX = b.tileX.Value;
            profile.AssignedCoopTileY = b.tileY.Value;
            profile.CoopTier = Math.Max(1, profile.CoopTier);
            profile.CoopRequested = true;
        }

        if (b.daysOfConstructionLeft.Value <= 0)
        {
            ReconcileSingleCompletedBuilding(profile, terrLoc, b);
        }

        profile.Territory.NormalizeAndSanitize();
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        report = $"Constructed {vanillaBuildingType} for '{profile.DisplayName}' at ({buildTile.X},{buildTile.Y}) in '{terrLoc.NameOrUniqueName}' (daysLeft={b.daysOfConstructionLeft.Value}).";
        return true;
    }

    /// <summary>
    /// Positive, career-agnostic eligibility for the autonomous Act 3 Expansion Coop: ranching unlocked and enabled,
    /// no Coop flow already requested through Robin errands, and no active parental ranch deferral.
    /// </summary>
    private static bool IsEligibleForAutonomousExpansionCoop(GrownChildProfile profile)
    {
        return profile.Territory != null
            && profile.Territory.HasTask("ranching")
            && !profile.CoopRequested
            && string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind)
            && profile.RanchDeferredUntilTotalDay <= Game1.Date.TotalDays;
    }

    private bool UpgradeShedToBigShedInPlace(
        GrownChildProfile profile,
        GameLocation terrLoc,
        Building shed,
        bool instantComplete,
        out string report)
    {
        shed.modData[EstateOwnerModDataKey] = profile.ChildNpcId;
        shed.modData[EstateKindModDataKey] = "BigShed";
        shed.modData.Remove(EstateNotifiedModDataKey);

        if (instantComplete)
        {
            shed.upgradeName.Value = "Big Shed";
            shed.daysUntilUpgrade.Value = 1;
            try { shed.dayUpdate(Game1.dayOfMonth); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            if (shed.daysUntilUpgrade.Value > 0 || !string.Equals(shed.buildingType.Value, "Big Shed", StringComparison.OrdinalIgnoreCase))
            {
                shed.buildingType.Value = "Big Shed";
                shed.upgradeName.Value = null;
                shed.daysUntilUpgrade.Value = 0;
                try { shed.load(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }
        }
        else
        {
            shed.upgradeName.Value = "Big Shed";
            shed.daysUntilUpgrade.Value = 2;
            try { Game1.netWorldState.Value?.UpdateUnderConstruction(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        DeductFundsAndMaterials(profile, BigShedCostGold, BigShedCostWood, BigShedCostStone, "BigShed", instantComplete);
        profile.Territory.LastAutonomousBuildTotalDay = Game1.Date.TotalDays;

        if (shed.daysUntilUpgrade.Value <= 0)
        {
            ReconcileSingleCompletedBuilding(profile, terrLoc, shed);
        }

        profile.Territory.NormalizeAndSanitize();
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        report = $"Upgraded Shed to Big Shed for '{profile.DisplayName}' at ({shed.tileX.Value},{shed.tileY.Value}) in '{terrLoc.NameOrUniqueName}' (daysUntilUpgrade={shed.daysUntilUpgrade.Value}).";
        return true;
    }

    private bool TryExpandArtisanPatioInNonBuildableTerritory(
        GrownChildProfile profile,
        GameLocation terrLoc,
        bool instantComplete,
        out string report)
    {
        bool isArtisanWorkshop = GrownChildRanchService.IsArtisanWorkshopMode(profile);
        if (!isArtisanWorkshop && !profile.Territory.HasTask("artisan"))
        {
            report = $"'{profile.DisplayName}' does not have the 'artisan' capability unlocked.";
            return false;
        }

        profile.Territory ??= new ChildTerritoryData();
        if (profile.Territory.IsEstateKindRemovedByPlayer(ArtisanPatioEstateKind))
        {
            report = $"'{profile.DisplayName}': a patio machine was removed by the player; re-purchase paused until the 'artisan' task is re-enabled.";
            return false;
        }

        int existingCount = CountChildOwnedMachinesInLocation(terrLoc, profile.ChildNpcId);
        if (existingCount >= MaxPatioArtisanMachines)
        {
            report = $"Artisan patio on '{terrLoc.NameOrUniqueName}' already has {existingCount}/{MaxPatioArtisanMachines} machines.";
            return false;
        }

        if (!instantComplete && HasUnusedPatioMachine(terrLoc, profile.ChildNpcId))
        {
            report = $"'{profile.DisplayName}' wants to put the patio machines it already has to use before buying another.";
            return false;
        }

        if (!HasFundsAndMaterials(profile, PatioMachineCostGold, PatioMachineCostWood, 0, bypassResources: instantComplete))
        {
            report = $"Needs {PatioMachineCostGold}g and {PatioMachineCostWood} Wood for next artisan patio machine.";
            return false;
        }

        // v9.1.1 (Q07): a "ranch workshop" only installs animal-input machines while the child keeps live animals;
        // the Oil Maker is only installed when the child owns pigs producing real truffles (never bought truffles).
        bool workshopHasAnimals = isArtisanWorkshop && GrownChildRanchService.CountOwnedAnimals(profile) > 0;
        bool workshopHasPigs = workshopHasAnimals && GrownChildRanchService.HasOwnedAnimalType(profile, "Pig");
        string[] patioCatalog = workshopHasAnimals
            ? new[] { "(BC)16", "(BC)24", "(BC)17", workshopHasPigs ? "(BC)19" : "(BC)12", "(BC)16", "(BC)24" }
            : profile.IsFisher
                ? new[] { "(BC)FishSmoker", "(BC)15", "(BC)12", "(BC)15", "(BC)12", "(BC)FishSmoker" }
                // v9.4.1 Whoever lives off the land starts with what turns crops and fruit into gold
                : new[] { "(BC)15", "(BC)12", "(BC)FishSmoker", "(BC)15", "(BC)12", "(BC)15" };
        // v9.4.1 Only the machines of the patio itself set the order (a worm bin or a scarecrow used to skip the first one)
        string chosenQid = patioCatalog[CountPatioMachines(terrLoc, profile.ChildNpcId) % patioCatalog.Length];
        StardewValley.Object? machine = CreateVerifiedBigCraftable(chosenQid)
            ?? CreateVerifiedBigCraftable(workshopHasAnimals ? "(BC)16" : "(BC)15");
        if (machine == null)
        {
            report = "Could not create artisan BigCraftable item.";
            return false;
        }

        if (!TryFindClearOutdoorPatioTile(terrLoc, profile, out Vector2 tile))
        {
            report = $"No clear outdoor patio tile found near porch in '{terrLoc.NameOrUniqueName}'.";
            return false;
        }

        machine.TileLocation = tile;
        machine.modData[GrownChildMiniFarmService.MiniFarmOwnerModDataKey] = profile.ChildNpcId;
        machine.modData[PatioMachineModDataKey] = "1";
        terrLoc.objects[tile] = machine;
        NpcActionExecutor.InvalidateWalkabilityTile(terrLoc, tile.ToPoint());

        DeductFundsAndMaterials(profile, PatioMachineCostGold, PatioMachineCostWood, 0, "ArtisanPatio", instantComplete, machine.QualifiedItemId);
        profile.Territory.LastAutonomousBuildTotalDay = Game1.Date.TotalDays;

        int newCount = existingCount + 1;
        bool reachedMilestone = false;
        if (newCount >= 3 && profile.Territory.ExpansionLevel < 3)
        {
            profile.Territory.ExpansionLevel = 3;
            reachedMilestone = true;
        }
        if (newCount >= MaxPatioArtisanMachines && profile.Territory.ExpansionLevel < 4)
        {
            profile.Territory.ExpansionLevel = 4;
            reachedMilestone = true;
        }

        if (reachedMilestone || newCount == 1 || instantComplete)
        {
            string locLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
            SendAutonomousBuildLetter(profile, machine.DisplayName ?? chosenQid, locLabel, isPatioArtisan: true);
        }

        profile.Territory.NormalizeAndSanitize();
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        report = $"Placed outdoor artisan machine '{machine.DisplayName}' ({newCount}/{MaxPatioArtisanMachines}) at ({(int)tile.X},{(int)tile.Y}) in '{terrLoc.NameOrUniqueName}'.";
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. Reconcile Completed Buildings (Fish Pond Stocking, Shed Workshop, Mail)
    // ─────────────────────────────────────────────────────────────────────────

    public void OnBuildingListChanged(StardewModdingAPI.Events.BuildingListChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || e.Location == null || !e.Location.IsBuildableLocation())
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;
        if (e.Removed == null || !e.Removed.Any())
            return;

        RecordPlayerRemovedEstateBuildings(e.Removed);
        ReconcileAllCompletedEstateBuildings();
    }

    /// <summary>
    /// v9.0 Player-intent tombstones (host): an owned estate building removed from the world and NOT re-placed elsewhere
    /// (a demolition, not a move) is remembered so the autonomous builder never rebuilds it against the player's will.
    /// </summary>
    /// <summary>v9.3.10 (A3c): call right before the mod itself removes <paramref name="building"/> from a location.</summary>
    internal static void ExpectInternalBuildingRemoval(Building? building)
    {
        if (building != null && Context.IsMainPlayer)
            _expectedInternalBuildingRemovals.Add(building);
    }

    private static void RecordPlayerRemovedEstateBuildings(IEnumerable<Building> removed)
    {
        if (!Context.IsMainPlayer || removed == null)
            return;

        var reg = GrownChildRegistryService.Instance;
        foreach (var b in removed)
        {
            // v9.3.10 (A3c): the mod's own liquidation / demolition is never a player decision
            if (b != null && _expectedInternalBuildingRemovals.Remove(b))
                continue;
            if (b?.modData == null
                || !b.modData.TryGetValue(EstateOwnerModDataKey, out string? ownerId)
                || string.IsNullOrWhiteSpace(ownerId)
                || IsBuildingPlacedInAnyBuildableLocation(b))
            {
                continue;
            }

            string kind = b.modData.TryGetValue(EstateKindModDataKey, out string? savedKind) && !string.IsNullOrWhiteSpace(savedKind)
                ? savedKind.Trim()
                : ResolveEstateKindFromBuildingType(b);
            if (string.IsNullOrWhiteSpace(kind) || !reg.TryGetProfile(ownerId, out var profile) || profile == null)
                continue;

            if (kind == ShopHouse.Kind)
            {
                ShopHouse.Demolished(profile);
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                continue;
            }

            profile.Territory ??= new ChildTerritoryData();
            if (profile.Territory.AddPlayerRemovedEstateKind(kind))
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] '{profile.DisplayName}': player removed estate '{kind}'; autonomous rebuild paused until its task is re-enabled.", LogLevel.Info);
                profile.Territory.NormalizeAndSanitize();
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }
        }
    }

    internal static bool IsBuildingPlacedInAnyBuildableLocation(Building building)
    {
        var locs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        for (int i = 0; i < locs.Count; i++)
        {
            if (locs[i]?.buildings != null && locs[i].buildings.Contains(building))
                return true;
        }
        return false;
    }

    private static string ResolveEstateKindFromBuildingType(Building b)
    {
        if (b is ShippingBin) return "ShippingBin";
        if (b is FishPond) return "FishPond";
        string bt = (b.buildingType.Value ?? string.Empty).Trim();
        if (bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase)) return "BigShed";
        if (bt.Equals("Shed", StringComparison.OrdinalIgnoreCase)) return "Shed";
        if (bt.Contains("Coop", StringComparison.OrdinalIgnoreCase)) return "Coop";
        if (bt.Contains("Barn", StringComparison.OrdinalIgnoreCase)) return "Barn";
        if (ShopHouse.IsOne(b)) return ShopHouse.Kind;
        return string.Empty;
    }

    /// <summary>v9.0 Estate kinds whose tombstones are lifted when the parent re-enables <paramref name="taskId"/>.</summary>
    private static IReadOnlyList<string> GetEstateKindsAuthorizedByTask(string? taskId)
    {
        return (taskId ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "fish_pond" => FishPondTaskEstateKinds,
            "artisan" => ArtisanTaskEstateKinds,
            "ranching" => RanchingTaskEstateKinds,
            "farming" or "fishing" => SalesTaskEstateKinds,
            _ => Array.Empty<string>()
        };
    }

    private static readonly string[] FishPondTaskEstateKinds = { "FishPond" };
    private static readonly string[] ArtisanTaskEstateKinds = { "Shed", "BigShed", ArtisanPatioEstateKind };

    /// <summary>v9.1.1 (Q10) Tombstone kind for outdoor artisan patio machines picked up by the player.</summary>
    public const string ArtisanPatioEstateKind = "ArtisanPatio";
    public const string PatioMachineModDataKey = "Juxxan.ValleyBuddies/EstatePatioMachine";
    private const string MachineLastUsedModDataKey = "Juxxan.ValleyBuddies/EstateMachineLastUsedDay";
    private const int PatioMachineIdleDays = 7;

    /// <summary>
    /// v9.1.1 (Q10) Host: a child-owned outdoor patio machine removed by the player (pickaxe / axe) is remembered as a
    /// player-intent tombstone so the child never re-buys it in a loop (exploit: free 1,800g machines every 5 days).
    /// Re-enabling the "artisan" task in the Family Hub lifts the tombstone, like estate buildings.
    /// </summary>
    public static void OnLocationObjectsRemoved(GameLocation? loc, IEnumerable<KeyValuePair<Vector2, StardewValley.Object>>? removed)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || loc == null || removed == null)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;

        var reg = GrownChildRegistryService.Instance;
        foreach (var kv in removed)
        {
            var obj = kv.Value;
            if (obj?.modData == null || !obj.modData.ContainsKey(PatioMachineModDataKey))
                continue;
            if (!obj.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? ownerId)
                || string.IsNullOrWhiteSpace(ownerId)
                || !reg.TryGetProfile(ownerId, out var profile)
                || profile == null)
            {
                continue;
            }

            // Still somewhere in the same map (e.g. moved by a third-party mod): not a removal.
            if (loc.objects.TryGetValue(kv.Key, out var stillThere) && ReferenceEquals(stillThere, obj))
                continue;
            // v9.2.2 Same instance re-placed on another tile of this map (clean zone migration): not a removal either.
            if (obj.TileLocation != kv.Key
                && loc.objects.TryGetValue(obj.TileLocation, out var movedTo)
                && ReferenceEquals(movedTo, obj))
            {
                continue;
            }

            profile.Territory ??= new ChildTerritoryData();
            if (profile.Territory.AddPlayerRemovedEstateKind(ArtisanPatioEstateKind))
            {
                profile.Territory.NormalizeAndSanitize();
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] '{profile.DisplayName}': player removed patio machine '{obj.QualifiedItemId}' in '{loc.NameOrUniqueName}'; autonomous re-purchase paused until the 'artisan' task is re-enabled.", LogLevel.Info);
        }
    }
    private static readonly string[] RanchingTaskEstateKinds = { "Coop", "Barn" };
    private static readonly string[] SalesTaskEstateKinds = { "ShippingBin" };

    private static bool HasTombstonesForTask(GrownChildProfile profile, string? taskId)
    {
        var kinds = GetEstateKindsAuthorizedByTask(taskId);
        for (int i = 0; i < kinds.Count; i++)
        {
            if (profile.Territory?.IsEstateKindRemovedByPlayer(kinds[i]) == true)
                return true;
        }
        return false;
    }

    /// <summary>The 6 Act 3 productive territory tasks.</summary>
    private static readonly string[] ProductiveTaskIds = { "farming", "fishing", "ranching", "forestry", "artisan", "fish_pond" };

    /// <summary>
    /// v9.0 Anti-softlock: true when turning <paramref name="taskId"/> OFF must be refused because it is the career's
    /// core task, ranching while the child still owns animals, or the last productive task still enabled.
    /// </summary>
    public static bool IsTaskDisableLocked(GrownChildProfile? profile, string? taskId)
    {
        if (profile?.Territory == null || string.IsNullOrWhiteSpace(taskId))
            return false;

        string clean = taskId.Trim();
        string? coreTask = GrownChildCareerRegistry.Resolve(profile).CoreTaskId;
        if (!string.IsNullOrWhiteSpace(coreTask) && string.Equals(coreTask, clean, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(clean, "ranching", StringComparison.OrdinalIgnoreCase)
            && GrownChildRanchService.CountOwnedAnimals(profile) > 0)
        {
            return true;
        }

        for (int i = 0; i < ProductiveTaskIds.Length; i++)
        {
            string other = ProductiveTaskIds[i];
            if (string.Equals(other, clean, StringComparison.OrdinalIgnoreCase))
                continue;
            if (profile.Territory.HasTask(other))
                return false;
        }
        return true;
    }

    public void ReconcileAllCompletedEstateBuildings()
    {
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (profile == null || !profile.IsIndependent || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var owned = GetAllOwnedBuildingsForChild(profile, out _);
            bool profileChanged = false;

            // Prune orphaned Shed / Big Shed interior IDs if player demolished them externally at Robin/Wizard
            var trackedIds = profile.Territory?.OwnedEstateBuildingIds;
            if (trackedIds != null && trackedIds.Count > 0)
            {
                var liveIndoors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int bi = 0; bi < owned.Count; bi++)
                {
                    string? inName = owned[bi]?.GetIndoorsName();
                    if (!string.IsNullOrWhiteSpace(inName))
                        liveIndoors.Add(inName);
                }
                int removed = trackedIds.RemoveAll(id => string.IsNullOrWhiteSpace(id) || !liveIndoors.Contains(id));
                if (removed > 0)
                    profileChanged = true;
            }

            for (int bi = 0; bi < owned.Count; bi++)
            {
                var b = owned[bi];
                if (b == null || !IsOwnedEstateBuilding(b, profile.ChildNpcId))
                    continue;

                var bLoc = FindLocationContainingBuilding(b, profile);
                if (bLoc == null)
                    continue;

                if (b.daysOfConstructionLeft.Value <= 0 && b.daysUntilUpgrade.Value <= 0)
                {
                    if (ReconcileSingleCompletedBuilding(profile, bLoc, b))
                        profileChanged = true;
                }
            }

            if (profileChanged)
            {
                profile.Territory?.NormalizeAndSanitize();
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            }
        }
    }

    private bool ReconcileSingleCompletedBuilding(GrownChildProfile profile, GameLocation hostLoc, Building b)
    {
        bool changed = false;
        profile.Territory ??= new ChildTerritoryData();

        string bt = (b.buildingType.Value ?? string.Empty).Trim();
        string indoorsName = b.GetIndoorsName() ?? string.Empty;

        // 1. Register Shed / Big Shed interior and populate safe artisan workshop rows
        if (bt.Equals("Shed", StringComparison.OrdinalIgnoreCase) || bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(indoorsName)
                && !profile.Territory.OwnedEstateBuildingIds.Any(id => string.Equals(id, indoorsName, StringComparison.OrdinalIgnoreCase)))
            {
                profile.Territory.OwnedEstateBuildingIds.Add(indoorsName);
                changed = true;
            }

            bool isBig = bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase);
            int targetMachines = isBig ? 8 : 4;
            var indoors = b.GetIndoors();
            if (indoors != null)
            {
                EnsureShedWorkshopMachines(indoors, profile, targetMachines);
            }

            int desiredLevel = isBig ? 4 : 3;
            if (profile.Territory.ExpansionLevel < desiredLevel)
            {
                profile.Territory.ExpansionLevel = desiredLevel;
                changed = true;
            }
        }
        // 2. Stock Fish Pond with authentic map/season fish if empty
        else if (b is FishPond pond)
        {
            if (EnsureFishPondStocked(pond, hostLoc, Game1.currentSeason))
                changed = true;

            if (profile.Territory.ExpansionLevel < 3)
            {
                profile.Territory.ExpansionLevel = 3;
                changed = true;
            }
        }
        // 2B. Adopt starter animals & bind Expansion Coop/Barn so Act 3 non-Rancher children produce real eggs/milk
        else if (bt.Contains("Coop", StringComparison.OrdinalIgnoreCase) || bt.Contains("Barn", StringComparison.OrdinalIgnoreCase))
        {
            GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
            GrownChildRanchService.Instance.EnsureStarterAnimalsAndGrowth(profile);
            if (profile.Territory.ExpansionLevel < 4)
            {
                profile.Territory.ExpansionLevel = 4;
                changed = true;
            }
        }

        // 3. Send completion letter once via DynamicMailService
        bool alreadyNotified = b.modData.TryGetValue(EstateNotifiedModDataKey, out string? notif)
            && string.Equals(notif, "true", StringComparison.OrdinalIgnoreCase);
        if (!alreadyNotified)
        {
            b.modData[EstateNotifiedModDataKey] = "true";
            string locLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(hostLoc, profile.EffectiveTerritoryLocationName);
            string kindTag = b.modData.TryGetValue(EstateKindModDataKey, out string? savedKind) && !string.IsNullOrWhiteSpace(savedKind)
                ? savedKind
                : (b is ShippingBin ? "ShippingBin"
                    : (b is FishPond ? "FishPond"
                        : (bt.Equals("Big Shed", StringComparison.OrdinalIgnoreCase) ? "BigShed"
                            : (bt.Equals("Shed", StringComparison.OrdinalIgnoreCase) ? "Shed"
                                : (bt.Contains("Coop", StringComparison.OrdinalIgnoreCase) ? "Coop" : string.Empty)))));
            SendAutonomousBuildLetter(profile, GetLocalizedBuildingName(b), locLabel, isPatioArtisan: false, estateKind: kindTag);
            changed = true;
        }

        return changed;
    }

    private static bool EnsureFishPondStocked(FishPond pond, GameLocation loc, string? season)
    {
        if (pond == null || !string.IsNullOrWhiteSpace(pond.fishType.Value))
            return false;

        string fishId = ResolvePondFishIdForLocation(loc, season);
        var fishObj = ItemRegistry.Create<StardewValley.Object>($"(O){fishId}", 1, 0, allowNull: true)
            ?? ItemRegistry.Create<StardewValley.Object>("(O)138", 1, 0, allowNull: true);
        if (fishObj == null)
            return false;

        pond.fishType.Value = fishObj.ItemId;
        pond.currentOccupants.Value = Math.Max(1, pond.currentOccupants.Value);
        pond.maxOccupants.Value = Math.Max(3, pond.maxOccupants.Value);
        try
        {
            pond.Reseed();
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        return true;
    }

    private static string ResolvePondFishIdForLocation(GameLocation loc, string? season)
    {
        if (GrownChildTerritoryHelper.IsAllSeasonTerritory(loc))
            return "836"; // Blue Discus

        string s = (season ?? Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        return s switch
        {
            "summer" => "155", // Super Cucumber
            "fall" => "698",   // Sturgeon
            "winter" => "698", // Sturgeon
            _ => "138"         // Rainbow Trout
        };
    }

    private static void EnsureShedWorkshopMachines(GameLocation shedIndoors, GrownChildProfile profile, int targetCount)
    {
        int existing = CountChildOwnedMachinesInLocation(shedIndoors, profile.ChildNpcId);
        if (existing >= targetCount)
            return;

        // v9.3.10 (A1a): workshop machines are provisioned once (counter in the interior's modData). A machine the player
        // picks up is never regenerated for free; a Shed -> Big Shed upgrade only adds the 4 -> 8 delta. Legacy interiors
        // without a counter that already hold the child's machines count as fully provisioned.
        string provisionedKey = $"{ShedMachinesProvisionedModDataKey}/{profile.ChildNpcId}";
        int provisioned = shedIndoors.modData.TryGetValue(provisionedKey, out string? rawProvisioned)
            && int.TryParse(rawProvisioned, out int parsedProvisioned)
                ? Math.Max(0, parsedProvisioned)
                : (existing > 0 ? Math.Min(targetCount, Math.Max(existing, 4)) : 0);
        int toProvision = targetCount - provisioned;
        if (toProvision <= 0)
        {
            if (!shedIndoors.modData.ContainsKey(provisionedKey))
                shedIndoors.modData[provisionedKey] = provisioned.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return;
        }

        string[] workshopCatalog =
        {
            "(BC)15",        // Preserves Jar
            "(BC)12",        // Keg
            "(BC)FishSmoker",// Fish Smoker (fallback Preserves Jar)
            "(BC)24",        // Mayonnaise Machine
            "(BC)16",        // Cheese Press
            "(BC)12",        // Keg
            "(BC)15",        // Preserves Jar
            "(BC)12"         // Keg
        };

        // Safe orderly interior workshop spots (keeps center doorway aisle 100% clear)
        Point[] candidateTiles =
        {
            new(2, 4), new(4, 4), new(6, 4), new(8, 4),
            new(2, 6), new(4, 6), new(6, 6), new(8, 6),
            new(10, 4), new(12, 4), new(10, 6), new(12, 6),
            new(2, 8), new(4, 8), new(6, 8), new(8, 8)
        };

        int mapW = shedIndoors.map?.Layers?.Count > 0 ? shedIndoors.map.Layers[0].LayerWidth : 11;
        int mapH = shedIndoors.map?.Layers?.Count > 0 ? shedIndoors.map.Layers[0].LayerHeight : 9;

        int placed = existing;
        int newlyPlaced = 0;
        for (int i = 0; i < candidateTiles.Length && placed < targetCount && newlyPlaced < toProvision; i++)
        {
            Point pt = candidateTiles[i];
            if (pt.X < 1 || pt.Y < 3 || pt.X >= mapW - 1 || pt.Y >= mapH - 2)
                continue;

            Vector2 vTile = pt.ToVector2();
            if (shedIndoors.objects.ContainsKey(vTile))
                continue;
            if (!GrownChildHouseholdRoutineService.IsStaticPassable(shedIndoors, pt))
                continue;

            string qid = workshopCatalog[placed % workshopCatalog.Length];
            var machine = CreateVerifiedBigCraftable(qid) ?? CreateVerifiedBigCraftable("(BC)15");
            if (machine == null)
                continue;

            machine.TileLocation = vTile;
            machine.modData[GrownChildMiniFarmService.MiniFarmOwnerModDataKey] = profile.ChildNpcId;
            shedIndoors.objects[vTile] = machine;
            NpcActionExecutor.InvalidateWalkabilityTile(shedIndoors, pt);
            placed++;
            newlyPlaced++;
        }

        if (newlyPlaced > 0 || !shedIndoors.modData.ContainsKey(provisionedKey))
            shedIndoors.modData[provisionedKey] = (provisioned + newlyPlaced).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void SendAutonomousBuildLetter(
        GrownChildProfile profile,
        string buildingDisplayName,
        string locationLabel,
        bool isPatioArtisan,
        string? estateKind = null)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        if (owner == null)
            return;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        bool isFemale = string.Equals(profile.Appearance?.Pronouns, "Female", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(profile.Appearance?.Pronouns) && profile.Appearance?.IsMale == false);
        string gender = isFemale ? "f" : "m";

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            buildingName = buildingDisplayName,
            location = locationLabel
        };

        string titleKey = isPatioArtisan ? "grown_child.estate.patio_letter.title" : "grown_child.estate.build_letter.title";
        string bodyKey;
        if (isPatioArtisan)
        {
            bodyKey = $"grown_child.estate.patio_letter.{gender}";
        }
        else
        {
            bodyKey = estateKind switch
            {
                "ShippingBin" => $"grown_child.estate.letter_shipping_bin.{gender}",
                "FishPond" => $"grown_child.estate.letter_fish_pond.{gender}",
                "Shed" => $"grown_child.estate.letter_shed.{gender}",
                "BigShed" => $"grown_child.estate.letter_big_shed.{gender}",
                "Coop" => $"grown_child.estate.letter_coop.{gender}",
                _ => $"grown_child.estate.build_letter.{gender}"
            };
        }

        DynamicMailService.Instance?.QueueLetter(
            profile.ChildNpcId,
            I18n.Get(titleKey, tokens),
            I18n.Get(bodyKey, tokens),
            itemQualifiedId: null,
            targetPlayerId: owner.UniqueMultiplayerID,
            syncService: ModEntry.MultiplayerSync);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. Living Fish Pond Harvest & Native SDV 1.6 PlaceInMachine Reloading
    // ─────────────────────────────────────────────────────────────────────────

    public static bool TryHarvestOwnedFishPond(
        FishPond? pond,
        GameLocation? loc,
        GrownChildProfile? profile,
        NPC? npc,
        Farmer? owner,
        ulong gameTick,
        bool playVisualAndAudio,
        out int goldEarned)
    {
        goldEarned = 0;
        if (!Context.IsMainPlayer || pond == null || loc == null || profile == null)
            return false;

        if (!IsOwnedEstateBuilding(pond, profile.ChildNpcId))
            return false;

        Item? output = pond.output.Value;
        if (output == null)
            return false;

        int stack = Math.Max(1, output.Stack);
        // v9.3.11 (D1) neutral price: base x quality x difficulty, no player profession
        int unitPrice = GrownChildHarvestMath.GetNeutralSellPrice(output);

        goldEarned = Math.Max(0, unitPrice * stack);
        // v9.3.10 (A3g): never empty the pond for nothing. With the economy disabled, or an output that cannot be priced,
        // the roe / item stays in the pond for the player to collect.
        if (goldEarned <= 0 || !GrownChildEconomyService.IsEconomyEnabled())
        {
            goldEarned = 0;
            return false;
        }
        string itemName = !string.IsNullOrWhiteSpace(output.DisplayName)
            ? output.DisplayName
            : I18n.Get("grown_child.ledger.kind.sale_artisan");
        // v13.1.0 the shop of the child goes first: only the rest is sold now
        stack -= ShopStore.Put(profile, output);
        goldEarned = unitPrice * stack;
        ShopStore.Say(profile, npc, loc, gameTick);
        string detailText = LedgerWords.Thing(output.QualifiedItemId, stack);

        pond.output.Value = null;

        if (goldEarned > 0 && GrownChildEconomyService.IsEconomyEnabled())
        {
            profile.SavingsGold += goldEarned;
            profile.TotalGoldEarned += goldEarned;
            GrownChildEconomyService.Instance.EvaluateGrowthStageProgression(profile, announce: true);
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, goldEarned, "sale_artisan", detailText, notifyParentIfSale: true);
        }

        if (playVisualAndAudio)
        {
            Vector2 pondTile = new(pond.tileX.Value + 2, pond.tileY.Value + 2);
            try
            {
                if (Game1.currentLocation == loc)
                {
                    loc.playSound("dwop", pondTile);
                    if (goldEarned > 0)
                        loc.playSound("coin", pondTile);
                }
                npc?.doEmote(20);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            if (npc != null
                && goldEarned > 0
                && !Instance._didPondBubbleToday.Contains(profile.ChildNpcId)
                && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
            {
                Instance._didPondBubbleToday.Add(profile.ChildNpcId);
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
                int variant = Game1.random.Next(1, 5);
                string line = I18n.Get($"grown_child.estate.pond_bubble.v{variant}", new
                {
                    item = itemName,
                    gold = goldEarned.ToString("N0"),
                    parentTitle,
                    childName = profile.DisplayName
                });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000, isPrioritySpeech: false);
            }
        }

        return true;
    }

    /// <summary>
    /// Strict predicate validating whether <paramref name="machine"/> is one of the 5 supported
    /// child-owned artisan machines (Keg, Preserves Jar, Fish Smoker, Mayo Machine, Cheese Press),
    /// is currently idle, has not already been reloaded today, and the child can afford/supply inputs.
    /// Prevents physical A* loops toward scarecrows, sprinklers, worm bins, or already-reloaded machines.
    /// </summary>
    public static bool CanReloadOwnedArtisanMachine(
        GameLocation? loc,
        StardewValley.Object? machine,
        GrownChildProfile? profile)
    {
        if (!Context.IsMainPlayer || loc == null || machine == null || profile == null)
            return false;

        if (!GrownChildTerritoryHelper.IsChildOwnedMachine(machine, profile.ChildNpcId))
            return false;

        if (machine.heldObject.Value != null || machine.readyForHarvest.Value || machine.MinutesUntilReady > 0)
            return false;

        // v9.2.2 Clean zone migration: a machine left outside the purple artisan zones (or at the house door) is never
        // reloaded in place; once empty it moves into the new zones instead.
        if (IsDisplacedOutdoorArtisanMachine(loc, machine.TileLocation, machine, profile))
            return false;

        string machineKey = $"{profile.ChildNpcId}|{loc.NameOrUniqueName}|{(int)machine.TileLocation.X},{(int)machine.TileLocation.Y}";
        if (Instance._reloadedMachinesToday.Contains(machineKey))
            return false;

        if (!TryClassifySupportedArtisanMachine(machine, out bool isSmoker, out bool isKeg, out bool isJar, out bool isDehydrator, out bool isMayo, out bool isCheese, out bool isLoom, out bool isOilMaker))
            return false;

        // v9.3.6 100% real, traceable economy: reload ONLY when a real owned input exists in BackpackItems / FishBasket / Ranch Pantry!
        return TryPlanRealArtisanInput(loc, machine, profile, isSmoker, isKeg, isJar, isDehydrator, isMayo, isCheese, isLoom, isOilMaker,
            out _, out _, out _, out _);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.2.2 Clean Zone Migration for outdoor machines ("Wait -> Collect -> Relocate")
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// v9.2.2 True for this child's own OUTDOOR machine on its territory map standing inside the house-entrance
    /// margin or, once purple <c>artisan</c> zones exist, outside them. Never applies to interiors (Coop, Barn, Shed,
    /// cottage), the branch sign <c>(BC)37</c>, the Scarecrow <c>(BC)8</c>, chests or garden pots.
    /// </summary>
    public static bool IsDisplacedOutdoorArtisanMachine(GameLocation? loc, Vector2 tile, StardewValley.Object? machine, GrownChildProfile? profile)
    {
        if (!IsOwnOutdoorMachine(loc, machine, profile))
            return false;

        int tx = (int)tile.X;
        int ty = (int)tile.Y;
        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, tx, ty))
            return true;
        return GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindArtisan)
            && !GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindArtisan, tx, ty);
    }

    /// <summary>One of this child's working machines standing outdoors on its territory map (never signs, scarecrows, chests or pots).</summary>
    private static bool IsOwnOutdoorMachine(GameLocation? loc, StardewValley.Object? machine, GrownChildProfile? profile)
    {
        if (loc == null || machine == null || profile == null || !loc.IsOutdoors)
            return false;
        if (!string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!GrownChildTerritoryHelper.IsChildOwnedMachine(machine, profile.ChildNpcId))
            return false;
        if (machine is StardewValley.Objects.Sign || machine is StardewValley.Objects.Chest || machine is StardewValley.Objects.IndoorPot)
            return false;
        string qid = machine.QualifiedItemId ?? string.Empty;
        return !string.Equals(qid, "(BC)37", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(qid, "(BC)8", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v9.4.1 Patio machines placed before the site planner existed could stand shoulder to shoulder across the only way
    /// out of a small map. Each machine is looked at once; the ones that close a way are collected and moved when empty
    /// (a machine still working waits for another morning). Host only, at day start.
    /// </summary>
    private static int MoveMachinesOutOfTheWay(GrownChildProfile profile)
    {
        var loc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0 || !loc.IsOutdoors || loc.objects == null)
            return 0;

        List<Vector2>? fresh = null;
        foreach (var kv in loc.objects.Pairs)
        {
            if (kv.Value != null && !kv.Value.modData.ContainsKey(GrownChildSitePlanner.SiteCheckedModDataKey) && IsOwnOutdoorMachine(loc, kv.Value, profile))
                (fresh ??= new List<Vector2>()).Add(kv.Key);
        }
        if (fresh == null)
            return 0;

        var inTheWay = GrownChildSitePlanner.FindMachinesInTheWay(loc, profile, fresh);
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer;
        int moved = 0;
        for (int i = 0; i < fresh.Count; i++)
        {
            Vector2 tile = fresh[i];
            if (!loc.objects.TryGetValue(tile, out var machine) || machine == null)
                continue;
            if (inTheWay.Contains(tile))
            {
                if (machine.readyForHarvest.Value && machine.heldObject.Value != null)
                {
                    GrownChildTerritoryWorkDirector.TryHarvestArtisanMachine(
                        loc, tile, machine, profile, null, owner, ModEntry.CurrentTick, playVisualAndAudio: false, out _);
                }
                if (!IsArtisanMachineEmpty(machine) || !TryFindClearOutdoorPatioTile(loc, profile, out Vector2 newTile))
                    continue;
                MoveArtisanMachine(loc, tile, newTile, machine, profile, playVisualAndAudio: false);
                moved++;
            }
            machine.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
        }
        return moved;
    }

    private static bool IsArtisanMachineEmpty(StardewValley.Object machine)
        => machine.heldObject.Value == null && !machine.readyForHarvest.Value && machine.MinutesUntilReady <= 0;

    /// <summary>
    /// v9.2.2 Host-only: moves a displaced, EMPTY outdoor machine of the child (same instance, all modData kept) to a
    /// free tile inside the purple artisan zones (or, without artisan zones, out of the entrance margin via
    /// <see cref="TryFindClearOutdoorPatioTile"/>). A machine still holding / processing output never moves; when no
    /// free tile exists yet it stays where it is.
    /// </summary>
    public static bool TryRelocateDisplacedArtisanMachine(
        GameLocation? loc,
        Vector2 tile,
        StardewValley.Object? machine,
        GrownChildProfile? profile,
        bool playVisualAndAudio)
    {
        if (!Context.IsMainPlayer || loc?.objects == null || machine == null || profile == null)
            return false;
        if (!loc.objects.TryGetValue(tile, out var atTile) || !ReferenceEquals(atTile, machine))
            return false;
        if (!IsDisplacedOutdoorArtisanMachine(loc, tile, machine, profile) || !IsArtisanMachineEmpty(machine))
            return false;
        if (!TryFindClearOutdoorPatioTile(loc, profile, out Vector2 newTile) || newTile == tile)
            return false;

        int nx = (int)newTile.X;
        int ny = (int)newTile.Y;
        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, nx, ny))
            return false;
        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindArtisan)
            && !GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindArtisan, nx, ny))
        {
            return false;
        }

        MoveArtisanMachine(loc, tile, newTile, machine, profile, playVisualAndAudio);
        return true;
    }

    /// <summary>Moves one empty machine (same instance, all modData kept) to a tile that was already checked.</summary>
    private static void MoveArtisanMachine(GameLocation loc, Vector2 tile, Vector2 newTile, StardewValley.Object machine, GrownChildProfile profile, bool playVisualAndAudio)
    {
        int nx = (int)newTile.X;
        int ny = (int)newTile.Y;
        string oldKey = $"{profile.ChildNpcId}|{loc.NameOrUniqueName}|{(int)tile.X},{(int)tile.Y}";
        string newKey = $"{profile.ChildNpcId}|{loc.NameOrUniqueName}|{nx},{ny}";

        loc.objects.Remove(tile);
        machine.TileLocation = newTile;
        loc.objects[newTile] = machine;
        NpcActionExecutor.InvalidateWalkabilityTile(loc, tile.ToPoint());
        NpcActionExecutor.InvalidateWalkabilityTile(loc, newTile.ToPoint());
        if (Instance._reloadedMachinesToday.Remove(oldKey))
            Instance._reloadedMachinesToday.Add(newKey);

        if (playVisualAndAudio)
        {
            try
            {
                Vector2 puffPx = new(newTile.X * 64f, newTile.Y * 64f);
                loc.temporarySprites.Add(new TemporaryAnimatedSprite(5, puffPx, Color.White, 8, false, 60f)
                {
                    layerDepth = Math.Clamp((puffPx.Y + 64f) / 10000f, 0.001f, 0.999f)
                });
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][ZoneMigration] Non-critical relocation puff skipped: {ex.Message}", LogLevel.Trace);
            }
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][ZoneMigration] Moved '{profile.DisplayName}''s empty machine {machine.QualifiedItemId} {loc.NameOrUniqueName}({(int)tile.X},{(int)tile.Y}) -> ({nx},{ny}).",
            LogLevel.Info);
    }

    /// <summary>
    /// v9.2.2 Host-only sweep: relocates up to <paramref name="maxCount"/> displaced, already EMPTY outdoor machines of
    /// the child on its territory map (collected first, moved after the scan: the objects dictionary is never mutated
    /// while it is enumerated). Interiors are skipped by <see cref="IsDisplacedOutdoorArtisanMachine"/>.
    /// </summary>
    public static int RelocateIdleDisplacedArtisanMachines(GrownChildProfile? profile, GameLocation? loc, int maxCount, bool collectReadyOutput = false)
    {
        if (!Context.IsMainPlayer || profile == null || loc?.objects == null || loc.objects.Length == 0 || maxCount <= 0 || !loc.IsOutdoors)
            return 0;
        if (!string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
            return 0;

        List<(Vector2 Tile, StardewValley.Object Obj)>? displaced = null;
        foreach (var kv in loc.objects.Pairs)
        {
            var obj = kv.Value;
            if (obj == null || !IsDisplacedOutdoorArtisanMachine(loc, kv.Key, obj, profile))
                continue;
            displaced ??= new List<(Vector2, StardewValley.Object)>(2);
            displaced.Add((kv.Key, obj));
        }
        if (displaced == null)
            return 0;

        // Day start: self-refilling machines nobody else collects (e.g. a Fisher's Worm Bin) would never be empty, so
        // their READY output is collected first (sale credited to the child, 0 loss). Still-processing ones never move.
        Farmer? owner = collectReadyOutput
            ? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer
            : null;
        int moved = 0;
        for (int i = 0; i < displaced.Count && moved < maxCount; i++)
        {
            var (tile, obj) = displaced[i];
            if (collectReadyOutput && obj.readyForHarvest.Value && obj.heldObject.Value != null)
            {
                GrownChildTerritoryWorkDirector.TryHarvestArtisanMachine(
                    loc, tile, obj, profile, null, owner, ModEntry.CurrentTick, playVisualAndAudio: false, out _);
            }
            if (!IsArtisanMachineEmpty(obj))
                continue;
            if (TryRelocateDisplacedArtisanMachine(loc, tile, obj, profile, playVisualAndAudio: false))
                moved++;
            else
                break; // no free tile in the zones yet: the next empty machine would fail the same search
        }
        return moved;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.1.1 (Q07) Honest artisan economy: own ranch pantry + real market prices + ledger
    // ─────────────────────────────────────────────────────────────────────────

    private const string CoalQid = "(O)382";
    private const int PantryKindMayo = 0;
    private const int PantryKindCheese = 1;
    private const int PantryKindLoom = 2;
    private const int PantryKindOil = 3;

    private readonly Dictionary<string, List<StardewValley.Object>> _workshopPantry = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int[]> _workshopPantryDemand = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _workshopCropMachineCount = new(StringComparer.OrdinalIgnoreCase);
    private bool _workshopPantryClosed;

    private static int ResolvePantryKindForRawProduce(string? qid)
    {
        switch (qid)
        {
            case "(O)176": case "(O)180": case "(O)174": case "(O)182": case "(O)442": case "(O)305":
                return PantryKindMayo;
            case "(O)184": case "(O)186": case "(O)436": case "(O)438":
                return PantryKindCheese;
            case "(O)440":
                return PantryKindLoom;
            case "(O)430":
                return PantryKindOil;
            default:
                return -1;
        }
    }

    private static int ResolvePantryKindForMachine(bool isMayo, bool isCheese, bool isLoom, bool isOilMaker)
    {
        if (isMayo) return PantryKindMayo;
        if (isCheese) return PantryKindCheese;
        if (isLoom) return PantryKindLoom;
        if (isOilMaker) return PantryKindOil;
        return -1;
    }

    /// <summary>
    /// Host-only, called by the ranch harvest: keeps real eggs / milk / wool / truffles from the child's own animals
    /// for the child's own idle animal-input artisan machines (instead of selling them), up to one item per machine.
    /// Leftovers are sold honestly at <see cref="OnDayEnding"/>.
    /// </summary>
    public static bool TryDivertRanchProduceToWorkshopPantry(GrownChildProfile? profile, Item? item)
    {
        var self = Instance;
        if (!Context.IsMainPlayer || self._workshopPantryClosed || profile == null || item is not StardewValley.Object obj
            || string.IsNullOrWhiteSpace(profile.ChildNpcId))
        {
            return false;
        }

        int kind = ResolvePantryKindForRawProduce(obj.QualifiedItemId);
        if (kind < 0)
            return false;

        if (!self._workshopPantryDemand.TryGetValue(profile.ChildNpcId, out int[]? demand))
        {
            demand = ComputeWorkshopPantryDemand(profile);
            self._workshopPantryDemand[profile.ChildNpcId] = demand;
        }
        if (demand[kind] <= 0)
            return false;

        if (!self._workshopPantry.TryGetValue(profile.ChildNpcId, out var list))
        {
            list = new List<StardewValley.Object>(4);
            self._workshopPantry[profile.ChildNpcId] = list;
        }

        int stored = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (ResolvePantryKindForRawProduce(list[i].QualifiedItemId) == kind)
                stored++;
        }
        if (stored >= demand[kind])
            return false;

        list.Add(obj);
        return true;
    }

    private static int[] ComputeWorkshopPantryDemand(GrownChildProfile profile)
    {
        var demand = new int[4];
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc?.objects == null)
            return demand;

        foreach (var kv in terrLoc.objects.Pairs)
        {
            var obj = kv.Value;
            if (obj == null || !GrownChildTerritoryHelper.IsChildOwnedMachine(obj, profile.ChildNpcId))
                continue;
            if (!TryClassifySupportedArtisanMachine(obj, out _, out _, out _, out _, out bool isMayo, out bool isCheese, out bool isLoom, out bool isOilMaker))
                continue;
            int k = ResolvePantryKindForMachine(isMayo, isCheese, isLoom, isOilMaker);
            if (k >= 0)
                demand[k]++;
        }
        return demand;
    }

    private static int CountOwnedCropArtisanMachines(GrownChildProfile profile)
    {
        var self = Instance;
        if (string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return 0;
        if (self._workshopCropMachineCount.TryGetValue(profile.ChildNpcId, out int cached))
            return cached;

        int count = 0;
        void CountIn(GameLocation? loc)
        {
            if (loc?.objects == null || loc.objects.Length == 0)
                return;
            foreach (var kv in loc.objects.Pairs)
            {
                var obj = kv.Value;
                if (obj == null || !GrownChildTerritoryHelper.IsChildOwnedMachine(obj, profile.ChildNpcId))
                    continue;
                if (TryClassifySupportedArtisanMachine(obj, out _, out bool isKeg, out bool isJar, out bool isDehydrator, out _, out _, out _, out bool isOilMaker)
                    && (isKeg || isJar || isDehydrator || isOilMaker))
                {
                    count++;
                }
            }
        }

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        CountIn(terrLoc);
        var ownedBuildings = profile.Territory?.OwnedEstateBuildingIds;
        if (ownedBuildings != null)
        {
            for (int i = 0; i < ownedBuildings.Count; i++)
            {
                var interior = Game1.getLocationFromName(ownedBuildings[i]);
                if (interior != null && !ReferenceEquals(interior, terrLoc))
                    CountIn(interior);
            }
        }

        self._workshopCropMachineCount[profile.ChildNpcId] = count;
        return count;
    }

    private static bool IsRealArtisanCropOrForageProduce(Item? item)
    {
        if (item is not StardewValley.Object obj || obj.bigCraftable.Value)
            return false;
        int cat = obj.Category;
        if (cat == StardewValley.Object.FruitsCategory
            || cat == StardewValley.Object.VegetableCategory
            || cat == StardewValley.Object.GreensCategory
            || cat == StardewValley.Object.flowersCategory)
        {
            return true;
        }
        string qid = obj.QualifiedItemId ?? string.Empty;
        return qid is "(O)262" or "(O)304" or "(O)433" or "(O)815" or "(O)270" or "(O)421" or "(O)431";
    }

    /// <summary>
    /// v9.3.6 Host-only: when the child harvests a real crop/produce and owns crop-processing artisan machines
    /// (Keg, Preserves Jar, Dehydrator, Oil Maker), stores 1 real unit in <c>profile.BackpackItems</c> up to the
    /// workshop reserve cap (instead of selling it raw) so machines run exclusively on authentic own harvests.
    /// </summary>
    public static bool TryDivertRealCropToBackpackForWorkshop(GrownChildProfile? profile, string? qualifiedItemId)
    {
        if (!Context.IsMainPlayer || profile == null || string.IsNullOrWhiteSpace(qualifiedItemId))
            return false;

        int cropMachines = CountOwnedCropArtisanMachines(profile);
        if (cropMachines <= 0)
            return false;

        // v9.3.11 (D7): the entry may carry its real harvest quality ("qid|quality"); the backpack keeps it in the key
        if (!GrownChildHarvestMath.TryParseEntry(qualifiedItemId, out string rawQid, out int quality))
            return false;
        string qid = ItemRegistry.QualifyItemId(rawQid) ?? rawQid;
        Item? sample = null;
        try { sample = ItemRegistry.Create(qid, 1, quality, allowNull: true); }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Could not inspect harvested item '{qid}': {ex.Message}", LogLevel.Trace);
            return false;
        }
        if (!IsRealArtisanCropOrForageProduce(sample))
            return false;

        int reserveCap = Math.Clamp(cropMachines * 2, 2, 24);
        int currentProduceInBackpack = 0;
        if (profile.BackpackItems != null && profile.BackpackItems.Count > 0)
        {
            foreach (var kv in profile.BackpackItems)
            {
                if (kv.Value <= 0 || string.Equals(kv.Key, CoalQid, StringComparison.OrdinalIgnoreCase)
                    || GrownChildMiniFarmService.IsSpeedGroBackpackKey(kv.Key))
                    continue;
                if (kv.Key.StartsWith("(O)", StringComparison.OrdinalIgnoreCase))
                    currentProduceInBackpack += kv.Value;
            }
        }
        if (currentProduceInBackpack >= reserveCap)
            return false;

        return profile.AddMaterialToBackpack(GrownChildHarvestMath.EncodeEntry(qid, quality), 1) > 0;
    }

    /// <summary>
    /// v9.3.11 (N1): real Coal for the child's own Fish Smoker bought from Clint with the child's own spendable gold at
    /// the vanilla Blacksmith price (150g in Year 1, 250g from Year 2), only during Clint's opening hours (09:00-16:00,
    /// never on festival days) and only when it pays off: the smoked fish adds at least the coal price. Ledger-recorded.
    /// </summary>
    private static bool TryBuyCoalFromClintForSmoker(GrownChildProfile profile)
    {
        if (profile == null || !Context.IsMainPlayer || !GrownChildEconomyService.IsEconomyEnabled())
            return false;
        if (Game1.timeOfDay < 900 || Game1.timeOfDay >= 1600 || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return false;
        if (!GrownChildFisherService.HasPhysicalOwnedCatalogMachine(profile, smoker: true))
            return false;

        // The smoker doubles the fish value: buying coal is only worth it when the best fish on hand leaves a real gain
        // over the coal (v9.4.1: at least a fifth of its price, it used to accept a profit of zero)
        int coalPrice = Game1.year <= 1 ? 150 : 250;
        if (!TryFindBestFishInBasket(profile, out _, out int bestFishGold) || bestFishGold < coalPrice * 6 / 5)
            return false;
        if (GrownChildEconomyService.GetSpendableGold(profile) < coalPrice)
            return false;

        if (profile.AddMaterialToBackpack(CoalQid, 1) <= 0)
            return false;
        profile.SavingsGold = Math.Max(0, profile.SavingsGold - coalPrice);
        GrownChildEconomyService.Instance.RecordLedgerTransaction(
            profile,
            -coalPrice,
            "buy_ingredients",
            I18n.Get("grown_child.ledger.kind.buy_ingredients"),
            notifyParentIfSale: false);
        ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] '{profile.DisplayName}' bought 1 Coal from Clint for {coalPrice}g (Fish Smoker).", LogLevel.Trace);
        return true;
    }

    /// <summary>
    /// v9.4.1 The most valuable real fish of the basket (never algae, seaweed or shells): the one worth smoking. The smoker
    /// used to take whatever lay on top, so a child could pay for coal and then smoke a sardine.
    /// </summary>
    private static bool TryFindBestFishInBasket(GrownChildProfile profile, out int index, out int gold)
    {
        index = -1;
        gold = 0;
        if (profile.FishBasketIds == null)
            return false;
        for (int i = 0; i < profile.FishBasketIds.Count; i++)
        {
            if (!GrownChildHarvestMath.TryParseEntry(profile.FishBasketIds[i], out string qid, out int quality)
                || ItemRegistry.GetData(qid)?.Category != StardewValley.Object.FishCategory)
                continue;
            int price = GrownChildHarvestMath.GetNeutralUnitPrice(qid, quality, out _);
            if (index >= 0 && price <= gold)
                continue;
            index = i;
            gold = price;
        }
        return index >= 0;
    }

    /// <summary>v9.3.11 Creates the real item stored under a backpack key (<c>qid</c> or <c>qid|quality</c>).</summary>
    private static Item? CreateBackpackItem(string backpackKey, int count)
    {
        if (!GrownChildHarvestMath.TryParseEntry(backpackKey, out string qid, out int quality))
            return null;
        return ItemRegistry.Create(qid, Math.Max(1, count), quality, allowNull: true);
    }

    private static bool PantryHasKind(GrownChildProfile profile, int kind, out int index)
    {
        index = -1;
        if (kind < 0 || !Instance._workshopPantry.TryGetValue(profile.ChildNpcId, out var list))
            return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (ResolvePantryKindForRawProduce(list[i].QualifiedItemId) == kind)
            {
                index = i;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// v9.3.6 100% real, traceable input planner: NEVER buys or invents Strawberries, seasonal produce, fish,
    /// eggs, milk, wool, or corn out of thin air. Every machine reload must consume real items actually owned
    /// in <c>profile.BackpackItems</c>, <c>profile.FishBasketIds</c>, or today's real ranch <c>_workshopPantry</c>.
    /// If no compatible real item exists, returns false and the machine remains empty/idle.
    /// </summary>
    private static bool TryPlanRealArtisanInput(
        GameLocation loc,
        StardewValley.Object machine,
        GrownChildProfile profile,
        bool isSmoker, bool isKeg, bool isJar, bool isDehydrator, bool isMayo, bool isCheese, bool isLoom, bool isOilMaker,
        out string backpackKey,
        out int requiredCount,
        out int pantryIndex,
        out bool fromFishBasket)
    {
        backpackKey = string.Empty;
        requiredCount = 1;
        pantryIndex = -1;
        fromFishBasket = false;

        if (isSmoker)
        {
            // Fish Smoker requires 1 real Coal in BackpackItems + 1 real caught fish in FishBasketIds or BackpackItems
            if (profile.GetMaterialCountInBackpack(CoalQid) < 1 && !TryBuyCoalFromClintForSmoker(profile))
                return false;

            if (TryFindBestFishInBasket(profile, out _, out _))
            {
                fromFishBasket = true;
                return true;
            }

            if (profile.BackpackItems != null && profile.BackpackItems.Count > 0)
            {
                foreach (var kv in profile.BackpackItems)
                {
                    if (kv.Value < 1 || string.Equals(kv.Key, CoalQid, StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        var sample = CreateBackpackItem(kv.Key, 1);
                        if (sample is StardewValley.Object obj && obj.Category == StardewValley.Object.FishCategory)
                        {
                            backpackKey = kv.Key;
                            requiredCount = 1;
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Fish probe skipped for '{kv.Key}': {ex.Message}", LogLevel.Trace);
                    }
                }
            }
            return false;
        }

        // Ranch animal-input machines check real own animal produce diverted today into _workshopPantry first
        int pantryKind = ResolvePantryKindForMachine(isMayo, isCheese, isLoom, isOilMaker);
        if (pantryKind >= 0 && GrownChildRanchService.CountOwnedAnimals(profile) > 0 && PantryHasKind(profile, pantryKind, out pantryIndex))
            return true;

        // Otherwise, ONLY accept real items physically present in profile.BackpackItems (never invent or buy magically!)
        if (profile.BackpackItems == null || profile.BackpackItems.Count == 0)
            return false;

        var machineData = machine.GetMachineData();
        if (machineData == null)
            return false;
        if (machineData.AdditionalConsumedItems != null && machineData.AdditionalConsumedItems.Count > 0)
            return false;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        if (owner == null)
            return false;

        int needQty = isDehydrator ? 5 : 1;
        bool hasOwnedAnimals = (isMayo || isCheese || isLoom) && GrownChildRanchService.CountOwnedAnimals(profile) > 0;
        if ((isMayo || isCheese || isLoom) && !hasOwnedAnimals)
            return false;

        foreach (var kv in profile.BackpackItems)
        {
            if (kv.Value < needQty)
                continue;
            string key = kv.Key;
            if (string.IsNullOrWhiteSpace(key)
                || string.Equals(key, GrownChildProfile.MaterialWood, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, GrownChildProfile.MaterialStone, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, GrownChildProfile.MaterialFiber, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, CoalQid, StringComparison.OrdinalIgnoreCase)
                || GrownChildMiniFarmService.IsSpeedGroBackpackKey(key))
            {
                continue;
            }

            // Restrict animal-input machines to real animal produce
            if (isMayo || isCheese || isLoom)
            {
                if (!GrownChildHarvestMath.TryParseEntry(key, out string animalQid, out _)
                    || ResolvePantryKindForRawProduce(animalQid) != pantryKind)
                    continue;
            }

            try
            {
                var probeItem = CreateBackpackItem(key, needQty);
                if (probeItem is not StardewValley.Object)
                    continue;
                if (machine.PlaceInMachine(machineData, probeItem, probe: true, who: owner, showMessages: false, playSounds: false))
                {
                    backpackKey = key;
                    requiredCount = needQty;
                    return true;
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Backpack probe skipped for '{key}' in '{machine.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
            }
        }

        _ = loc;
        _ = isKeg;
        _ = isJar;
        return false;
    }

    /// <summary>Sells (at real store price) any pantry produce that no machine used today. Host-only.</summary>
    private void FlushWorkshopPantryAsSales()
    {
        if (_workshopPantry.Count == 0)
            return;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            _workshopPantry.Clear();
            return;
        }

        foreach (var kv in _workshopPantry)
        {
            if (kv.Value == null || kv.Value.Count == 0)
                continue;
            if (!GrownChildRegistryService.Instance.TryGetProfile(kv.Key, out var profile) || profile == null)
                continue;

            // v13.1.0 the shop of the child goes first
            int all = kv.Value.Count;
            kv.Value.RemoveAll(each => ShopStore.Put(profile, each) > 0);
            profile.TotalAnimalProductsSold += all - kv.Value.Count;
            int gold = 0;
            for (int i = 0; i < kv.Value.Count; i++)
            {
                gold += GrownChildHarvestMath.GetNeutralSellPrice(kv.Value[i]);
            }
            int count = kv.Value.Count;
            string things = LedgerWords.Things(kv.Value.GroupBy(static each => each.QualifiedItemId).ToDictionary(static each => each.Key, static each => each.Count()));
            kv.Value.Clear();
            if (gold <= 0)
                continue;

            profile.SavingsGold += gold;
            profile.TotalGoldEarned += gold;
            profile.TotalAnimalProductsSold += count;
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, gold, "sale_ranch", things, notifyParentIfSale: false);
        }
        _workshopPantry.Clear();
    }

    private static bool TryClassifySupportedArtisanMachine(
        StardewValley.Object machine,
        out bool isSmoker,
        out bool isKeg,
        out bool isJar,
        out bool isDehydrator,
        out bool isMayo,
        out bool isCheese,
        out bool isLoom,
        out bool isOilMaker)
    {
        string qid = machine.QualifiedItemId ?? string.Empty;
        string itemId = machine.ItemId ?? string.Empty;
        isSmoker = qid.Equals("(BC)FishSmoker", StringComparison.OrdinalIgnoreCase)
            || itemId.Equals("FishSmoker", StringComparison.OrdinalIgnoreCase);
        isKeg = qid.Equals("(BC)12", StringComparison.OrdinalIgnoreCase) || itemId == "12";
        isJar = qid.Equals("(BC)15", StringComparison.OrdinalIgnoreCase) || itemId == "15";
        isDehydrator = qid.Equals("(BC)Dehydrator", StringComparison.OrdinalIgnoreCase)
            || itemId.Equals("Dehydrator", StringComparison.OrdinalIgnoreCase);
        isMayo = qid.Equals("(BC)24", StringComparison.OrdinalIgnoreCase) || itemId == "24";
        isCheese = qid.Equals("(BC)16", StringComparison.OrdinalIgnoreCase) || itemId == "16";
        isLoom = qid.Equals("(BC)17", StringComparison.OrdinalIgnoreCase) || itemId == "17";
        isOilMaker = qid.Equals("(BC)19", StringComparison.OrdinalIgnoreCase) || itemId == "19";
        return isSmoker || isKeg || isJar || isDehydrator || isMayo || isCheese || isLoom || isOilMaker;
    }

    /// <summary>
    /// v9.3.6 Reloads an idle child-owned artisan BigCraftable machine (at most once per machine per day)
    /// EXCLUSIVELY from real items owned in <c>profile.BackpackItems</c>, <c>profile.FishBasketIds</c>, or
    /// today's real ranch <c>_workshopPantry</c> (ZERO invented or magically bought ingredients!).
    /// </summary>
    public static bool TryReloadIdleOwnedArtisanMachine(
        GameLocation? loc,
        StardewValley.Object? machine,
        GrownChildProfile? profile)
    {
        if (!CanReloadOwnedArtisanMachine(loc, machine, profile) || loc == null || machine == null || profile == null)
            return false;

        string machineKey = $"{profile.ChildNpcId}|{loc.NameOrUniqueName}|{(int)machine.TileLocation.X},{(int)machine.TileLocation.Y}";
        if (!TryClassifySupportedArtisanMachine(machine, out bool isSmoker, out bool isKeg, out bool isJar, out bool isDehydrator, out bool isMayo, out bool isCheese, out bool isLoom, out bool isOilMaker))
            return false;

        if (!TryPlanRealArtisanInput(loc, machine, profile, isSmoker, isKeg, isJar, isDehydrator, isMayo, isCheese, isLoom, isOilMaker,
                out string backpackKey, out int requiredCount, out int pantryIndex, out bool fromFishBasket))
        {
            return false;
        }

        if (isSmoker)
        {
            if (profile.GetMaterialCountInBackpack(CoalQid) < 1)
                return false;

            Item? fishItem = null;
            int basketIndex = -1;
            if (fromFishBasket && TryFindBestFishInBasket(profile, out basketIndex, out _))
            {
                fishItem = CreateBackpackItem(profile.FishBasketIds![basketIndex], 1);
            }
            else if (!string.IsNullOrEmpty(backpackKey))
            {
                fishItem = CreateBackpackItem(backpackKey, 1);
            }

            // NEVER invent a fish if the real basket/backpack item could not be resolved
            if (fishItem is not StardewValley.Object fishObj)
                return false;

            try
            {
                var smoked = ItemRegistry.Create<StardewValley.Object>("(O)SmokedFish", 1, fishObj.Quality, allowNull: true);
                if (smoked == null)
                    return false;

                smoked.preservedParentSheetIndex.Value = fishObj.ItemId;
                smoked.Price = Math.Max(1, fishObj.Price * 2);
                smoked.Name = $"Smoked {fishObj.Name}";
                machine.heldObject.Value = smoked;
                machine.MinutesUntilReady = 50;
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Fish Smoker reload failed for '{profile.DisplayName}': {ex.Message}", LogLevel.Trace);
                return false;
            }

            // Consume 1 real Coal + 1 real fish from child's own inventory
            profile.ConsumeMaterialFromBackpack(CoalQid, 1);
            if (basketIndex >= 0)
                profile.FishBasketIds!.RemoveAt(basketIndex);
            else if (!string.IsNullOrEmpty(backpackKey))
                profile.ConsumeMaterialFromBackpack(backpackKey, 1);

            StampMachineUsedToday(machine);
            Instance._reloadedMachinesToday.Add(machineKey);
            return true;
        }

        var machineData = machine.GetMachineData();
        if (machineData == null)
            return false;

        // Guarantee ZERO consumption from owner.Items even if a third-party mod adds AdditionalConsumedItems to Data/Machines
        if (machineData.AdditionalConsumedItems != null && machineData.AdditionalConsumedItems.Count > 0)
            return false;

        Item? inputItem = null;
        List<StardewValley.Object>? pantryList = null;
        bool usingBackpack = false;
        if (pantryIndex >= 0
            && Instance._workshopPantry.TryGetValue(profile.ChildNpcId, out pantryList)
            && pantryIndex < pantryList.Count)
        {
            inputItem = pantryList[pantryIndex];
        }
        else if (!string.IsNullOrEmpty(backpackKey)
            && profile.GetMaterialCountInBackpack(backpackKey) >= requiredCount)
        {
            inputItem = CreateBackpackItem(backpackKey, requiredCount);
            usingBackpack = true;
        }

        if (inputItem == null)
            return false;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        if (owner == null)
            return false;

        bool loaded = false;
        try
        {
            if (machine.PlaceInMachine(machineData, inputItem, probe: true, who: owner, showMessages: false, playSounds: false))
            {
                loaded = machine.PlaceInMachine(machineData, inputItem, probe: false, who: owner, showMessages: false, playSounds: false);
            }
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        if (!loaded)
            return false;

        if (usingBackpack)
            profile.ConsumeMaterialFromBackpack(backpackKey, requiredCount);
        else if (pantryList != null && pantryIndex >= 0 && pantryIndex < pantryList.Count)
            pantryList.RemoveAt(pantryIndex);

        // v9.3.3 Exact vanilla SDV 1.6 processing durations (no artificial speedups):
        // Keg Wine = 10,000 min, Keg Juice = 6,000 min, Preserves Jar = 4,000 min,
        // Cheese Press / Mayo Machine = 180 min, Loom = 240 min, Oil Maker = 360 min, Fish Smoker = 50 min.
        // Worm Bin ((BC)154) is never manually reloaded here and follows SDV's native morning cycle.
        ApplyExactVanillaArtisanMinutes(machine, inputItem, isKeg, isJar, isMayo, isCheese, isLoom, isOilMaker);

        StampMachineUsedToday(machine);
        Instance._reloadedMachinesToday.Add(machineKey);
        return true;
    }

    private static void ApplyExactVanillaArtisanMinutes(
        StardewValley.Object machine,
        Item inputItem,
        bool isKeg,
        bool isJar,
        bool isMayo,
        bool isCheese,
        bool isLoom,
        bool isOilMaker)
    {
        if (isKeg)
        {
            string heldId = machine.heldObject.Value?.ItemId ?? string.Empty;
            if (heldId == "348" || inputItem.Category == StardewValley.Object.FruitsCategory)
                machine.MinutesUntilReady = 10000;
            else if (heldId == "350" || inputItem.Category == StardewValley.Object.VegetableCategory)
                machine.MinutesUntilReady = 6000;
            else if (machine.MinutesUntilReady <= 0)
                machine.MinutesUntilReady = 10000;
        }
        else if (isJar)
        {
            machine.MinutesUntilReady = 4000;
        }
        else if (isMayo || isCheese)
        {
            machine.MinutesUntilReady = 180;
        }
        else if (isLoom)
        {
            machine.MinutesUntilReady = 240;
        }
        else if (isOilMaker)
        {
            machine.MinutesUntilReady = 360;
        }
    }

    /// <summary>
    /// QA helper for <c>vb_gc_estate pond_collect</c>: ensures a ready Fish Pond output exists and collects it.
    /// </summary>
    public bool CollectOrGeneratePondOutputForQa(GrownChildProfile? profile, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null)
        {
            report = "Requires Host and a valid grown child.";
            return false;
        }

        var owned = GetAllOwnedBuildingsForChild(profile, out var hostLoc);
        var pond = owned.OfType<FishPond>().FirstOrDefault();
        if (pond == null || hostLoc == null)
        {
            report = $"'{profile.DisplayName}' does not own a Fish Pond yet (run 'vb_gc_estate build_next instant').";
            return false;
        }

        EnsureFishPondStocked(pond, hostLoc, Game1.currentSeason);
        if (pond.output.Value == null)
        {
            // Generate authentic Roe (or fish produce) for immediate QA verification
            var fishObj = ItemRegistry.Create<StardewValley.Object>($"(O){pond.fishType.Value}", 1, 0, allowNull: true);
            Item? produced = null;
            if (fishObj != null)
            {
                try { produced = ItemRegistry.GetObjectTypeDefinition().CreateFlavoredRoe(fishObj); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }
            produced ??= ItemRegistry.Create("(O)812", 1, 0, allowNull: true);
            pond.output.Value = produced;
        }

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string itemLabel = pond.output.Value?.DisplayName ?? "Roe";

        if (TryHarvestOwnedFishPond(pond, hostLoc, profile, npc, owner, ModEntry.CurrentTick, playVisualAndAudio: true, out int gold))
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            report = $"Collected Fish Pond output '{itemLabel}' for '{profile.DisplayName}' (+{gold:N0}g, Savings={profile.SavingsGold:N0}g).";
            return true;
        }

        report = "Failed to collect Fish Pond output.";
        return false;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 6. Modular In-Person Building Placement Review & Aerial Relocation
    //    (Reusable across ALL professions: Coop, Barn, Shed, Fish Pond, etc.)
    // ─────────────────────────────────────────────────────────────────────────

    public bool TryTriggerBuildingPlacementReviewWithApproach(
        GrownChildProfile? profile,
        Farmer? owner,
        Building? building,
        string? reviewKind,
        Action? onMarkReviewed = null)
    {
        if (!Context.IsWorldReady || profile == null || owner == null || building == null || string.IsNullOrWhiteSpace(reviewKind))
            return false;
        if (building.daysOfConstructionLeft.Value > 0)
            return false;
        if (profile.OwnerFarmerId != owner.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;

        if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
            || Game1.fadeToBlack || Game1.globalFade || Game1.paused || Game1.currentMinigame != null
            || Game1.chatBox?.isActive() == true
            || GrownChildApproachService.Instance.HasActiveApproach
            || !owner.CanMove || owner.isEating || owner.itemToEat != null || owner.UsingTool)
        {
            return false;
        }

        var hostLoc = FindLocationContainingBuilding(building, profile) ?? GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (hostLoc == null || !hostLoc.IsOutdoors || !ReferenceEquals(owner.currentLocation, hostLoc) || hostLoc.afterQuestion != null)
            return false;

        string reviewKey = $"{profile.ChildNpcId}:{reviewKind.Trim()}";
        if (_reviewedPlacementKeysThisSession.Contains(reviewKey) || _approachingPlacementReviewKeys.Contains(reviewKey))
            return false;

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc == null || npc.IsInvisible || npc.isSleeping.Value)
            return false;

        string hostLocName = hostLoc.NameOrUniqueName ?? string.Empty;
        string npcLocName = npc.currentLocation?.NameOrUniqueName ?? string.Empty;
        bool childInSameOutdoorMap = !string.IsNullOrWhiteSpace(npcLocName)
            && string.Equals(npcLocName, hostLocName, StringComparison.OrdinalIgnoreCase);

        // NEVER fire at 06:00 AM while the child is still asleep/indoors in their cottage!
        if (!childInSameOutdoorMap && Game1.timeOfDay < 630)
            return false;

        // Only approach from the same outdoor map OR (on Host) emerging naturally from their own cottage/house door (never yank from Town/Beach!).
        // On Co-op Farmhands, wait until the child is already physically outside on the same map.
        bool childAtOwnHomeDoor = Context.IsMainPlayer
            && ((!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(npcLocName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(profile.HomeLocationName)
                    && string.Equals(npcLocName, profile.HomeLocationName, StringComparison.OrdinalIgnoreCase))
                || npc.currentLocation is StardewValley.Locations.FarmHouse);
        if (!childInSameOutdoorMap && !childAtOwnHomeDoor)
            return false;

        _approachingPlacementReviewKeys.Add(reviewKey);

        bool started = GrownChildApproachService.Instance.BeginApproach(
            profile,
            owner,
            onArrived: () =>
            {
                _approachingPlacementReviewKeys.Remove(reviewKey);
                if (!Context.IsWorldReady || Game1.currentLocation == null || !ReferenceEquals(owner.currentLocation, hostLoc))
                    return;
                if (hostLoc.buildings == null || !hostLoc.buildings.Contains(building) || building.daysOfConstructionLeft.Value > 0)
                    return;
                if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu != null
                    || Game1.fadeToBlack || Game1.globalFade || hostLoc.afterQuestion != null)
                {
                    return;
                }

                _reviewedPlacementKeysThisSession.Add(reviewKey);
                try { onMarkReviewed?.Invoke(); }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] onMarkReviewed error for '{reviewKey}': {ex}", LogLevel.Error); }

                ShowBuildingPlacementReviewConversation(profile, owner, building, reviewKind);
            },
            onCancelled: () =>
            {
                _approachingPlacementReviewKeys.Remove(reviewKey);
            },
            preferCottageDoor: true);

        if (!started)
            _approachingPlacementReviewKeys.Remove(reviewKey);

        return started;
    }

    private static void ShowBuildingPlacementReviewConversation(
        GrownChildProfile profile,
        Farmer owner,
        Building targetBuilding,
        string reviewKind)
    {
        if (!Context.IsWorldReady || Game1.currentLocation == null)
            return;

        string buildingLabel = GetLocalizedBuildingName(targetBuilding);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            building = buildingLabel
        };

        Action openQuestion = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.ranch.review_place.question", tokens);
            var responses = new[]
            {
                new Response("keep_building_spot", I18n.Get("grown_child.ranch.review_place.opt_keep", tokens)),
                new Response("move_building_spot", I18n.Get("grown_child.ranch.review_place.opt_move", tokens))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.Equals(answer, "move_building_spot", StringComparison.OrdinalIgnoreCase))
                {
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"MoveBuildingReview:{profile.ChildNpcId}:{reviewKind}",
                        owner: owner,
                        openAction: () =>
                        {
                            Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(owner, profile, targetBuilding);
                        },
                        fromQuestionDialogue: true);
                    return;
                }

                if (string.Equals(answer, "keep_building_spot", StringComparison.OrdinalIgnoreCase))
                {
                    Game1.playSound("dwop");
                    if (Context.IsMainPlayer)
                        targetBuilding.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
                    var liveNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                    string reply = I18n.Get("grown_child.ranch.review_place.reply_keep", tokens);
                    if (liveNpc != null)
                    {
                        liveNpc.faceGeneralDirection(owner.Position);
                        liveNpc.doEmote(20);
                        try
                        {
                            Game1.DrawDialogue(new Dialogue(liveNpc, null, $"{reply}$h"));
                            return;
                        }
                        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                    }
                    Game1.addHUDMessage(new HudNotice(reply, HUDMessage.newQuest_type));
                }
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                string introSpeech = I18n.Get("grown_child.estate.review_place.approach_speech", tokens);
                NpcActionExecutor.MarkVbDialogueOpened();
                Game1.afterDialogues = () => openQuestion();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{introSpeech}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openQuestion();
    }

    /// <summary>
    /// Resolves the destination map when moving <paramref name="building"/> from <paramref name="hostLoc"/>:
    /// if the child now lives on a DIFFERENT buildable territory and the building is finished (not under
    /// construction or upgrade), moving it brings the building directly onto the child's current territory
    /// (preserving all interiors, machines, and live animals intact).
    /// </summary>
    public static GameLocation? ResolveMoveDestinationLocation(
        GrownChildProfile? profile,
        Building? building,
        GameLocation? hostLoc)
    {
        if (profile == null || building == null || hostLoc == null)
            return hostLoc;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc != null
            && terrLoc.IsBuildableLocation()
            && !ReferenceEquals(hostLoc, terrLoc)
            && !string.Equals(hostLoc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
            && building.daysOfConstructionLeft.Value <= 0
            && building.daysUntilUpgrade.Value <= 0)
        {
            return terrLoc;
        }

        return hostLoc;
    }

    public bool OpenMoveBuildingPicker(GrownChildProfile? profile, Farmer? owner)
    {
        if (!Context.IsWorldReady || profile == null || owner == null)
            return false;

        var allOwned = GetAllOwnedBuildingsForChild(profile, out _);
        var owned = allOwned
            .Where(b =>
            {
                var loc = FindLocationContainingBuilding(b, profile);
                return loc != null && loc.IsBuildableLocation();
            })
            .ToList();
        if (owned.Count == 0)
        {
            Game1.playSound("cancel");
            return false;
        }

        if (owned.Count == 1)
        {
            return GrownChildMenuLauncher.TryRunImmediate($"MoveBuilding:{profile.ChildNpcId}", () =>
            {
                Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(owner, profile, owned[0]);
            });
        }

        if (Game1.currentLocation == null)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string question = I18n.Get("grown_child.estate.move_select_question", new { childName = profile.DisplayName });
        var responses = new List<Response>(owned.Count + 1);
        for (int i = 0; i < owned.Count; i++)
        {
            var b = owned[i];
            var bLoc = FindLocationContainingBuilding(b, profile);
            var destLoc = ResolveMoveDestinationLocation(profile, b, bLoc);
            bool isCrossMap = bLoc != null && destLoc != null
                && !ReferenceEquals(bLoc, destLoc)
                && !string.Equals(bLoc.NameOrUniqueName, destLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
            bool isRemoteSameMap = !isCrossMap && bLoc != null && terrLoc != null
                && !ReferenceEquals(bLoc, terrLoc)
                && !string.Equals(bLoc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);

            string label;
            if (isCrossMap && bLoc != null && destLoc != null)
            {
                string fromLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(bLoc, bLoc.NameOrUniqueName);
                string toLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(destLoc, destLoc.NameOrUniqueName);
                label = $"{GetLocalizedBuildingName(b)} ({fromLabel} -> {toLabel})";
            }
            else if (isRemoteSameMap && bLoc != null)
            {
                string fromLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(bLoc, bLoc.NameOrUniqueName);
                label = $"{GetLocalizedBuildingName(b)} ({fromLabel} {b.tileX.Value}, {b.tileY.Value})";
            }
            else
            {
                label = $"{GetLocalizedBuildingName(b)} ({b.tileX.Value}, {b.tileY.Value})";
            }
            responses.Add(new Response($"move_{i}", label));
        }
        responses.Add(new Response("cancel", Game1.content.LoadString("Strings\\UI:Cancel")));

        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, responses.ToArray(), (_, answer) =>
        {
            if (string.IsNullOrWhiteSpace(answer) || !answer.StartsWith("move_", StringComparison.Ordinal))
                return;
            if (!int.TryParse(answer.Substring(5), out int idx) || idx < 0 || idx >= owned.Count)
                return;

            var chosenBldg = owned[idx];
            GrownChildMenuLauncher.Enqueue(
                tag: $"MoveBuilding:{profile.ChildNpcId}",
                owner: owner,
                openAction: () =>
                {
                    Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(owner, profile, chosenBldg);
                },
                fromQuestionDialogue: true);
        });
        return true;
    }

    public bool ApplyMoveOwnedBuilding(
        GrownChildProfile? profile,
        Building? building,
        Point newTile,
        Farmer? actingFarmer,
        bool showLocalFeedback)
    {
        if (!Context.IsWorldReady || profile == null || building == null)
            return false;

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            var localHostLoc = FindLocationContainingBuilding(building, profile);
            var localDestLoc = ResolveMoveDestinationLocation(profile, building, localHostLoc) ?? localHostLoc;
            bool localCrossMap = localHostLoc != null && localDestLoc != null
                && !ReferenceEquals(localHostLoc, localDestLoc)
                && !string.Equals(localHostLoc.NameOrUniqueName, localDestLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
            if (localCrossMap && building.GetIndoors() is GameLocation localIndoors && localIndoors.farmers.Any())
            {
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(
                        I18n.Get("grown_child.estate.move_blocked_occupied", new { buildingName = GetLocalizedBuildingName(building) }),
                        HUDMessage.error_type));
                }
                return false;
            }

            ModEntry.MultiplayerSync?.SendChildMoveBuildingRequest(
                profile.ChildNpcId,
                building.tileX.Value,
                building.tileY.Value,
                building.GetIndoorsName() ?? string.Empty,
                newTile.X,
                newTile.Y);

            if (showLocalFeedback)
            {
                Game1.playSound("dwop");
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.estate.moved_hud", new
                    {
                        buildingName = GetLocalizedBuildingName(building),
                        childName = profile.DisplayName
                    }),
                    HUDMessage.newQuest_type));
            }
            return true;
        }

        var owned = GetAllOwnedBuildingsForChild(profile, out _);
        var hostLoc = FindLocationContainingBuilding(building, profile);
        if (hostLoc == null || !hostLoc.IsBuildableLocation() || !owned.Any(b => ReferenceEquals(b, building)))
            return false;

        var destLoc = ResolveMoveDestinationLocation(profile, building, hostLoc) ?? hostLoc;
        bool isCrossMapMove = !ReferenceEquals(destLoc, hostLoc)
            && !string.Equals(destLoc.NameOrUniqueName, hostLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);

        if (isCrossMapMove)
        {
            if (!destLoc.IsBuildableLocation()
                || building.daysOfConstructionLeft.Value > 0
                || building.daysUntilUpgrade.Value > 0)
            {
                return false;
            }

            var indoorsCheck = building.GetIndoors();
            if (indoorsCheck != null && indoorsCheck.farmers.Any())
            {
                string occMsg = I18n.Get("grown_child.estate.move_blocked_occupied", new
                {
                    buildingName = GetLocalizedBuildingName(building)
                });
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(occMsg, HUDMessage.error_type));
                }
                else if (actingFarmer != null)
                {
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, occMsg, isError: true);
                }
                return false;
            }
        }

        int footW = Math.Max(1, building.tilesWide.Value);
        int footH = Math.Max(1, building.tilesHigh.Value);
        if (!IsPatchValidForChildEstate(destLoc, profile, newTile.X, newTile.Y, footW, footH, building, out _, ignoreCharactersAndAnimals: true))
            return false;

        int oldX = building.tileX.Value;
        int oldY = building.tileY.Value;
        // The parent chose this spot: the site planner never second-guesses it
        building.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";

        if (isCrossMapMove)
        {
            GrownChildRanchService.TuckBuildingAnimalsIndoorsForRelocation(hostLoc, building);
            hostLoc.buildings.Remove(building);
            GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(destLoc, newTile.X, newTile.Y, footW, footH, creditBackpackProfile: profile);
            building.tileX.Value = newTile.X;
            building.tileY.Value = newTile.Y;
            building.parentLocationName.Value = destLoc.NameOrUniqueName;
            var crossIndoors = building.GetIndoors();
            if (crossIndoors != null && !string.IsNullOrWhiteSpace(destLoc.NameOrUniqueName))
                crossIndoors.parentLocationName.Value = destLoc.NameOrUniqueName;
            destLoc.buildings.Add(building);
            try
            {
                GrownChildRanchService.PointExitsHere(building, hostLoc);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            GrownChildRanchService.EvacuateEntitiesFromRanchFootprint(destLoc, newTile.X, newTile.Y, footW, footH);
            InvalidateFootprintWalkability(hostLoc, oldX, oldY, footW, footH);
            InvalidateFootprintWalkability(destLoc, newTile.X, newTile.Y, footW, footH);
            GrownChildTerritoryHelper.InvalidateReachabilityCache(hostLoc.NameOrUniqueName);
            GrownChildTerritoryHelper.InvalidateReachabilityCache(destLoc.NameOrUniqueName);
            if (GrownChildBuildingCatalogService.IsChildCottage(building))
                GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Estate] Relocated '{profile.DisplayName}''s {building.buildingType.Value} {hostLoc.NameOrUniqueName}({oldX},{oldY}) -> {destLoc.NameOrUniqueName}({newTile.X},{newTile.Y}).",
                LogLevel.Info);
        }
        else
        {
            GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(hostLoc, newTile.X, newTile.Y, footW, footH, ownerChildNpcId: profile.ChildNpcId);
            building.tileX.Value = newTile.X;
            building.tileY.Value = newTile.Y;
            try
            {
                var indoors = building.GetIndoors();
                if (indoors != null)
                    building.updateInteriorWarps(indoors);
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            GrownChildRanchService.EvacuateEntitiesFromRanchFootprint(hostLoc, newTile.X, newTile.Y, footW, footH);
            InvalidateFootprintWalkability(hostLoc, oldX, oldY, footW, footH);
            InvalidateFootprintWalkability(hostLoc, newTile.X, newTile.Y, footW, footH);
            GrownChildTerritoryHelper.InvalidateReachabilityCache(hostLoc.NameOrUniqueName);
        }

        // Keep profile cached coordinates in sync for Cottage / Coop / Barn
        string bIndoors = building.GetIndoorsName() ?? string.Empty;
        string bType = building.buildingType.Value ?? string.Empty;
        bool movedRanchBuilding = bType.Contains("Coop", StringComparison.OrdinalIgnoreCase)
            || bType.Contains("Barn", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(bIndoors))
        {
            if (string.Equals(profile.AssignedCottageIndoorsName, bIndoors, StringComparison.OrdinalIgnoreCase))
            {
                profile.AssignedCottageTileX = newTile.X;
                profile.AssignedCottageTileY = newTile.Y;
            }
            else if (string.Equals(profile.AssignedCoopIndoorsName, bIndoors, StringComparison.OrdinalIgnoreCase))
            {
                profile.AssignedCoopTileX = newTile.X;
                profile.AssignedCoopTileY = newTile.Y;
                movedRanchBuilding = true;
            }
            else if (string.Equals(profile.AssignedBarnIndoorsName, bIndoors, StringComparison.OrdinalIgnoreCase))
            {
                profile.AssignedBarnTileX = newTile.X;
                profile.AssignedBarnTileY = newTile.Y;
                movedRanchBuilding = true;
            }
        }

        if (movedRanchBuilding)
        {
            GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
        }
        GrownChildYard.Tidy(profile);

        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
        GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        if (showLocalFeedback)
        {
            try
            {
                Game1.playSound("dwop");
                Game1.playSound("coin");
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            string movedBuildingLabel = GetLocalizedBuildingName(building);
            Game1.addHUDMessage(new HudNotice(
                I18n.Get("grown_child.estate.moved_hud", new
                {
                    buildingName = movedBuildingLabel,
                    childName = profile.DisplayName
                }),
                HUDMessage.newQuest_type));

            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (childNpc != null
                && !childNpc.IsInvisible
                && childNpc.currentLocation != null
                && ReferenceEquals(childNpc.currentLocation, destLoc)
                && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(destLoc, childNpc, ModEntry.CurrentTick))
            {
                var ownerForThanks = actingFarmer ?? Game1.player ?? Game1.MasterPlayer;
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, ownerForThanks);
                bool isFemale = string.Equals(profile.Appearance?.Pronouns, "Female", StringComparison.OrdinalIgnoreCase)
                    || (string.IsNullOrWhiteSpace(profile.Appearance?.Pronouns) && profile.Appearance?.IsMale == false);
                string g = isFemale ? "f" : "m";
                int v = Game1.random.Next(1, 4);
                string thanksLine = I18n.Get($"grown_child.estate.moved_thanks.{g}.v{v}", new
                {
                    parentTitle,
                    buildingName = movedBuildingLabel
                });
                try { childNpc.doEmote(20); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, thanksLine, 4200);
                BubbleBreathingDirector.Instance.RecordSpeech(destLoc, childNpc, ModEntry.CurrentTick, 4200, isPrioritySpeech: true);
            }
        }

        return true;
    }

    /// <summary>
    /// Host receiver for Co-op Farmhand move requests validated with <c>OwnerFarmerId == e.FromPlayerID</c>.
    /// </summary>
    public bool ApplyMoveOwnedBuildingFromCoop(
        GrownChildProfile? profile,
        int oldTileX,
        int oldTileY,
        string? indoorsName,
        Point newTile,
        long fromFarmerId)
    {
        if (!Context.IsMainPlayer || profile == null)
            return false;

        var owned = GetAllOwnedBuildingsForChild(profile, out _);
        Building? target = null;
        if (!string.IsNullOrWhiteSpace(indoorsName))
        {
            target = owned.FirstOrDefault(b =>
                string.Equals(b.GetIndoorsName(), indoorsName, StringComparison.OrdinalIgnoreCase));
        }
        target ??= owned.FirstOrDefault(b => b.tileX.Value == oldTileX && b.tileY.Value == oldTileY);
        if (target == null)
            return false;

        var acting = Game1.GetPlayer(fromFarmerId, onlyOnline: false);
        return ApplyMoveOwnedBuilding(profile, target, newTile, acting, showLocalFeedback: false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Private Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static bool HasFundsAndMaterials(GrownChildProfile profile, int gold, int wood, int stone, bool bypassResources)
    {
        if (bypassResources)
            return true;
        // v9.0 Never build with an open parent loan, and always keep the career operating reserve after paying.
        if (profile.LoanOwedToParentGold > 0)
            return false;
        // v9.3.11 (D5): same spendable figure as every other optional purchase (reserve + approved constructions)
        return GrownChildEconomyService.GetSpendableGold(profile) >= gold
            && profile.Territory.WoodCount >= wood
            && profile.Territory.StoneCount >= stone;
    }

    /// <summary>
    /// v9.1.1 Exact savings the patio builder needs for its next machine: <see cref="PatioMachineCostGold"/> plus the
    /// same operating reserve <see cref="HasFundsAndMaterials"/> keeps (plus any open loan, which blocks building).
    /// </summary>
    internal static int GetRequiredGoldForPatioMachine(GrownChildProfile profile)
        => PatioMachineCostGold + GetBuildFinancialBufferGold(profile);

    /// <summary>Gold the child must hold on top of a build cost (operating reserve + open loan) for UI forecasts.</summary>
    private static int GetBuildFinancialBufferGold(GrownChildProfile profile)
    {
        return Math.Max(0, GrownChildHomeDecorService.GetOperatingReserveGold(profile, includeLoanDebt: false))
            + Math.Max(0, profile.LoanOwedToParentGold)
            + GrownChildEconomyService.GetCommittedConstructionGold(profile);
    }

    private static void DeductFundsAndMaterials(
        GrownChildProfile profile,
        int gold,
        int wood,
        int stone,
        string estateKind,
        bool instantComplete,
        string? patioMachineId = null)
    {
        if (instantComplete)
            return;

        int spentGold = Math.Min(profile.SavingsGold, gold);
        profile.SavingsGold = Math.Max(0, profile.SavingsGold - spentGold);
        profile.Territory.WoodCount = Math.Max(0, profile.Territory.WoodCount - wood);
        profile.Territory.StoneCount = Math.Max(0, profile.Territory.StoneCount - stone);

        if (spentGold > 0)
        {
            string label = estateKind == "ArtisanPatio" ? (patioMachineId == null ? LedgerWords.Of("grown_child.qol.forecast.patio_machine") : LedgerWords.Thing(patioMachineId))
                : LedgerWords.Pair("grown_child.ledger.kind.estate_build", LedgerWords.Of(KeyOfKind(estateKind)));
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, -spentGold, "estate_build", label, notifyParentIfSale: false);
        }
    }

    private static void StampMachineUsedToday(StardewValley.Object machine)
        => machine.modData[MachineLastUsedModDataKey] = Game1.Date.TotalDays.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// v9.4.1 True while a patio machine of this child stands empty and nobody has used it for a week (or ever). The next
    /// machine waits until then: a fisher with nothing to put in a keg used to keep buying one every five days.
    /// </summary>
    private static bool HasUnusedPatioMachine(GameLocation? loc, string childNpcId)
    {
        if (loc?.objects == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;
        foreach (var kv in loc.objects.Pairs)
        {
            var machine = kv.Value;
            if (machine?.modData == null || machine.heldObject.Value != null
                || !machine.modData.ContainsKey(PatioMachineModDataKey)
                || !GrownChildTerritoryHelper.IsChildOwnedMachine(machine, childNpcId))
                continue;
            if (!machine.modData.TryGetValue(MachineLastUsedModDataKey, out string? raw)
                || !int.TryParse(raw, out int usedDay)
                || Game1.Date.TotalDays - usedDay > PatioMachineIdleDays)
                return true;
        }
        return false;
    }

    private static int CountPatioMachines(GameLocation? loc, string childNpcId)
    {
        if (loc?.objects == null || string.IsNullOrWhiteSpace(childNpcId))
            return 0;
        int count = 0;
        foreach (var kv in loc.objects.Pairs)
        {
            if (kv.Value?.modData?.ContainsKey(PatioMachineModDataKey) == true
                && GrownChildTerritoryHelper.IsChildOwnedMachine(kv.Value, childNpcId))
                count++;
        }
        return count;
    }

    private static int CountChildOwnedMachinesInLocation(GameLocation? loc, string childNpcId)
    {
        if (loc?.objects == null || string.IsNullOrWhiteSpace(childNpcId))
            return 0;

        int count = 0;
        foreach (var kv in loc.objects.Pairs)
        {
            if (GrownChildTerritoryHelper.IsChildOwnedMachine(kv.Value, childNpcId))
                count++;
        }
        return count;
    }

    private static StardewValley.Object? CreateVerifiedBigCraftable(string qualifiedId)
    {
        try
        {
            var created = ItemRegistry.Create<StardewValley.Object>(qualifiedId, 1, 0, allowNull: true);
            if (created != null && created.bigCraftable.Value)
            {
                // v9.3.3 Guarantee no newly spawned machine ever starts pre-loaded
                created.heldObject.Value = null;
                created.readyForHarvest.Value = false;
                created.MinutesUntilReady = 0;
                return created;
            }
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        return null;
    }

    internal static bool TryFindClearOutdoorPatioTile(GameLocation loc, GrownChildProfile profile, out Vector2 tile)
    {
        tile = Vector2.Zero;
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        Point anchor = ResolveTerritoryAnchor(loc, profile);
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);
        GrownChildSitePlanner? planner = null;
        bool tidy = false; // painted zones: the parent chose the place, so only the ways through are protected

        bool IsValidArtisanSpot(int tx, int ty, out Vector2 v)
        {
            v = new Vector2(tx, ty);
            if (tx < 2 || ty < 4 || tx >= mapW - 2 || ty >= mapH - 2)
                return false;
            if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, tx, ty))
                return false;
            if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(loc.NameOrUniqueName, new Rectangle(tx, ty, 1, 1), profile.ChildNpcId, out _))
                return false;
            if (loc.isWaterTile(tx, ty) || loc.objects.ContainsKey(v) || loc.getBuildingAt(v) != null)
                return false;
            if (loc.terrainFeatures.ContainsKey(v))
                return false;
            if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty))
                return false;
            if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty + 1))
                return false;
            if (reachable.Count > 0 && !reachable.Contains(new Point(tx, ty + 1)))
                return false;
            // v9.4.1 A row of machines must never wall off an exit, a door or a piece of land (read once, only when needed)
            planner ??= new GrownChildSitePlanner(loc, profile);
            return planner.IsGoodMachineSpot(tx, ty, tidy);
        }

        bool onTerrMap =string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);

        // v9.2.0 Priority 1: Tidy placement inside purple "artisan" Workshop zones
        if (onTerrMap && GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindArtisan))
        {
            var artisanZones = GrownChildTerritoryHelper.GetColoredZones(profile, TerritoryColoredZone.KindArtisan);
            for (int zi = 0; zi < artisanZones.Count; zi++)
            {
                Rectangle zr = artisanZones[zi].ToRectangle();
                // Leave alternating walkway rows (step 2 vertically) first for clean access; then fill remaining rows
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int ty = zr.Top; ty < zr.Bottom; ty++)
                    {
                        if (pass == 0 && ((ty - zr.Top) % 2 != 0))
                            continue;
                        for (int tx = zr.Left; tx < zr.Right; tx++)
                        {
                            if (IsValidArtisanSpot(tx, ty, out tile))
                                return true;
                        }
                    }
                }
            }
        }

        // v9.2.1 Priority 2: When colored zones exist on this map, stay strictly inside painted zones (never leak into
        // the empty Bounds gap). 2 passes: Pass 0 avoids Crops; Pass 1 allows unoccupied tiles inside Crops as last resort.
        if (onTerrMap && GrownChildTerritoryHelper.HasColoredZones(profile))
        {
            var allZones = GrownChildTerritoryHelper.GetColoredZones(profile);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int zi = 0; zi < allZones.Count; zi++)
                {
                    var z = allZones[zi];
                    bool isCrops = string.Equals(z.Kind, TerritoryColoredZone.KindCrops, StringComparison.OrdinalIgnoreCase);
                    if (pass == 0 && isCrops)
                        continue;
                    if (pass == 1 && !isCrops)
                        continue;

                    Rectangle zr = z.ToRectangle();
                    for (int rowPass = 0; rowPass < 2; rowPass++)
                    {
                        for (int ty = zr.Top; ty < zr.Bottom; ty++)
                        {
                            if (rowPass == 0 && ((ty - zr.Top) % 2 != 0))
                                continue;
                            for (int tx = zr.Left; tx < zr.Right; tx++)
                            {
                                if (pass == 0 && GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, tx, ty))
                                    continue;
                                if (IsValidArtisanSpot(tx, ty, out tile))
                                    return true;
                            }
                        }
                    }
                }
            }
            return false;
        }

        for (int pass = 0; pass < 2; pass++)
        {
            tidy = pass == 0;
            for (int radius = 3; radius <= 12; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                            continue;

                        int tx = anchor.X + dx;
                        int ty = anchor.Y + dy;
                        if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, new Point(tx, ty)))
                            continue;

                        if (IsValidArtisanSpot(tx, ty, out tile))
                            return true;
                    }
                }
            }
        }

        return false;
    }

    internal static Point ResolveTerritoryAnchor(GameLocation loc, GrownChildProfile profile)
    {
        // v9.2.1 Only use the cottage/house exterior door when that home actually stands on THIS location.
        // In Commuter mode (external territory without own home here), never project Farm coordinates onto loc.
        if (GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, loc))
        {
            Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
            if (porch != Point.Zero)
                return porch;
        }

        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 80;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 65;

        if (string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            var zones = GrownChildTerritoryHelper.GetColoredZones(profile);
            if (zones.Count > 0)
            {
                Rectangle zr = zones[0].ToRectangle();
                Point center = new(zr.X + zr.Width / 2, zr.Y + zr.Height / 2);
                if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, center.X, center.Y))
                    return center;
                for (int y = zr.Top; y < zr.Bottom; y++)
                {
                    for (int x = zr.Left; x < zr.Right; x++)
                    {
                        if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, x, y))
                            return new Point(x, y);
                    }
                }
                return center;
            }

            if (profile.Territory != null && profile.Territory.HasBounds)
            {
                Rectangle tb = profile.Territory.GetBoundsRect();
                Point center = new(tb.X + tb.Width / 2, tb.Y + tb.Height / 2);
                if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, center.X, center.Y))
                    return center;
            }
        }

        Point entryWarp = GrownChildTerritoryHelper.TryFindWalkableEntryWarpTile(loc, mapW, mapH);
        if (entryWarp != Point.Zero)
            return entryWarp;

        if (string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
            && profile.Territory != null && profile.Territory.HasBounds)
        {
            Rectangle tb = profile.Territory.GetBoundsRect();
            int cx = Math.Clamp(tb.X + tb.Width / 2, 1, Math.Max(1, mapW - 2));
            int cy = Math.Clamp(tb.Y + tb.Height / 2, 1, Math.Max(1, mapH - 2));
            return new Point(cx, cy);
        }

        return new Point(mapW / 2, mapH / 2);
    }

    private static GameLocation? FindLocationContainingBuilding(List<GameLocation> locs, Building target)
    {
        for (int i = 0; i < locs.Count; i++)
        {
            var loc = locs[i];
            if (loc?.buildings == null) continue;
            for (int j = 0; j < loc.buildings.Count; j++)
            {
                if (ReferenceEquals(loc.buildings[j], target))
                    return loc;
            }
        }
        return null;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 7. QoL Forecast, Real Material Donations & Multitask Toggles (v8.4.0)
    // ─────────────────────────────────────────────────────────────────────────

    public static string GetLocalizedTaskName(string? taskId)
    {
        return (taskId ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "farming" => I18n.Get("grown_child.qol.task.farming"),
            "fishing" => I18n.Get("grown_child.qol.task.fishing"),
            "forestry" => I18n.Get("grown_child.qol.task.forestry"),
            "artisan" => I18n.Get("grown_child.qol.task.artisan"),
            "ranching" => I18n.Get("grown_child.qol.task.ranching"),
            "fish_pond" => I18n.Get("grown_child.qol.task.fish_pond"),
            _ => (taskId ?? string.Empty).Trim()
        };
    }

    // v9.4.1 The forecast only needs "is there room"; a full farm would otherwise repeat the whole search every 10 minutes.
    // Asked again when the day, the territory, the buildings or the amount of things on the ground change.
    private static readonly Dictionary<string, ((int Day, string Map, int W, int H, int Buildings, int Objects, int Features) Key, bool Room)> _roomToday =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool HasRoomToday(GameLocation loc, GrownChildProfile profile, int footW, int footH, string? preferredZoneKind)
    {
        var key = (Game1.Date.TotalDays, loc.NameOrUniqueName, footW, footH, loc.buildings?.Count ?? 0,
            loc.objects?.Length ?? 0, loc.terrainFeatures?.Length ?? 0);
        if (_roomToday.TryGetValue(profile.ChildNpcId, out var known) && known.Key == key)
            return known.Room;
        bool room = TryFindClearEstateSpot(loc, profile, footW, footH, out _, preferredZoneKind: preferredZoneKind);
        _roomToday[profile.ChildNpcId] = (key, room);
        return room;
    }

    public static EstateNextBuildForecast EvaluateNextBuildForecast(GrownChildProfile? profile)
    {
        var fc = new EstateNextBuildForecast();
        if (!Context.IsWorldReady || profile == null || !profile.IsIndependent)
        {
            fc.StatusKind = "locked";
            return fc;
        }

        profile.Territory ??= new ChildTerritoryData();
        fc.CurrentGold = Math.Max(0, profile.SavingsGold);
        fc.CurrentWood = Math.Max(0, profile.Territory.WoodCount);
        fc.CurrentStone = Math.Max(0, profile.Territory.StoneCount);

        bool isArtisanWorkshop = GrownChildRanchService.IsArtisanWorkshopMode(profile);
        if (!profile.IsExpansionActive && !isArtisanWorkshop)
        {
            int daysIndep = profile.IndependentOnTotalDay > 0
                ? Math.Max(0, Game1.Date.TotalDays - profile.IndependentOnTotalDay)
                : 0;
            fc.StatusKind = "locked";
            fc.DaysRemaining = Math.Max(0, GrownChildExpansionService.RequiredDaysIndependentForExpansion - daysIndep);
            return fc;
        }

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
        {
            fc.StatusKind = "all_done";
            return fc;
        }

        int cooldownRem = profile.Territory.LastAutonomousBuildTotalDay > 0
            ? Math.Max(0, AutonomousBuildCooldownDays - (Game1.Date.TotalDays - profile.Territory.LastAutonomousBuildTotalDay))
            : 0;

        // Non-buildable territory (e.g. IslandWest vanilla or non-buildable mod farms): outdoor artisan patio progression
        if (!terrLoc.IsBuildableLocation())
        {
            if (!isArtisanWorkshop && !profile.Territory.HasTask("artisan"))
            {
                // v9.1.1 (Q01): honest status, never "all works completed" when nothing can be built here
                fc.StatusKind = "non_buildable";
                fc.LocationLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
                return fc;
            }

            fc.TargetName = I18n.Get("grown_child.qol.forecast.patio_machine");
            if (profile.Territory.IsEstateKindRemovedByPlayer(ArtisanPatioEstateKind))
            {
                // v9.1.1 (Q10): same veto as the real builder after the player picked up a patio machine
                fc.StatusKind = "paused_by_player";
                return fc;
            }

            int existingMachines = CountChildOwnedMachinesInLocation(terrLoc, profile.ChildNpcId);
            if (existingMachines >= MaxPatioArtisanMachines)
            {
                fc.StatusKind = "all_done";
                return fc;
            }

            if (HasUnusedPatioMachine(terrLoc, profile.ChildNpcId))
            {
                // v9.4.1 Same wait as the real builder: first put the machines it already has to use
                fc.StatusKind = "waits_machine_use";
                return fc;
            }

            // v9.1.1 (transversal): single source of truth with the real patio builder (TryExpandArtisanPatioInNonBuildableTerritory
            // uses HasFundsAndMaterials = cost + operating reserve, and no build while a parent loan is open).
            fc.RequiredGold = GetRequiredGoldForPatioMachine(profile);
            fc.RequiredWood = PatioMachineCostWood;
            fc.RequiredStone = 0;

            if (cooldownRem > 0)
            {
                fc.StatusKind = "cooldown";
                fc.DaysRemaining = cooldownRem;
                return fc;
            }
            if (!HasFundsAndMaterials(profile, PatioMachineCostGold, PatioMachineCostWood, 0, bypassResources: false))
            {
                fc.StatusKind = "needs_resources";
                return fc;
            }
            if (!TryFindClearOutdoorPatioTile(terrLoc, profile, out _))
            {
                fc.StatusKind = "no_space";
                return fc;
            }

            fc.StatusKind = "ready_next_day";
            return fc;
        }

        // v9.4.1 Same priority as the real builder: the first Coop of a Rancher comes before any estate building
        if (GrownChildRanchService.IsPreparingFirstCoop(profile))
        {
            GrownChildRanchService.GetRanchBuildCostsAndShortfall(profile, "Coop",
                out int coopGold, out int coopWood, out int coopStone, out _, out _, out _);
            fc.TargetName = I18n.Get("grown_child.ranch_place.building.coop");
            fc.RequiredGold = coopGold;
            fc.RequiredWood = coopWood;
            fc.RequiredStone = coopStone;
            fc.StatusKind = "needs_resources";
            return fc;
        }

        var ownedBuildings = GetAllOwnedBuildingsForChild(profile, out _);

        // Active construction or upgrade already underway
        var activeConstruction = ownedBuildings.FirstOrDefault(b =>
            b != null && (b.daysOfConstructionLeft.Value > 0 || b.daysUntilUpgrade.Value > 0));
        if (activeConstruction != null)
        {
            fc.StatusKind = "under_construction";
            fc.TargetName = !string.IsNullOrWhiteSpace(activeConstruction.upgradeName.Value)
                ? GetLocalizedKindName(activeConstruction.upgradeName.Value)
                : GetLocalizedBuildingName(activeConstruction);
            fc.DaysRemaining = Math.Max(activeConstruction.daysOfConstructionLeft.Value, activeConstruction.daysUntilUpgrade.Value);
            return fc;
        }

        Point anchor = ResolveTerritoryAnchor(terrLoc, profile);

        EstateNextBuildForecast EvaluateCandidateStep(string targetName, int reqGold, int reqWood, int reqStone, int footW, int footH, bool requiresNewFootprint, string? preferredZoneKind = null)
        {
            fc.TargetName = targetName;
            // Same rule as HasFundsAndMaterials: the Hub shows the cost plus the reserve / open loan it must keep
            fc.RequiredGold = reqGold + GetBuildFinancialBufferGold(profile);
            fc.RequiredWood = reqWood;
            fc.RequiredStone = reqStone;

            if (cooldownRem > 0)
            {
                fc.StatusKind = "cooldown";
                fc.DaysRemaining = cooldownRem;
                return fc;
            }
            if (!HasFundsAndMaterials(profile, reqGold, reqWood, reqStone, bypassResources: false))
            {
                fc.StatusKind = "needs_resources";
                return fc;
            }
            if (requiresNewFootprint && !HasRoomToday(terrLoc, profile, footW, footH, preferredZoneKind))
            {
                fc.StatusKind = GrownChildTerritoryWorkDirector.IsZonePreparationEligible(profile)
                    && GrownChildTerritoryWorkDirector.CountRemainingZoneObstacles(terrLoc, profile, stopAt: 1) > 0
                    ? "preparing_zone"
                    : "no_space";
                return fc;
            }

            fc.StatusKind = "ready_next_day";
            return fc;
        }

        // Step 1: Shipping Bin (v9.0: steps vetoed by a player demolition are skipped, same as the real builder)
        var fcTerr = profile.Territory;
        // v9.1.1 (Q03) Same territory scoping as the real builder
        var fcTerrOwned = ownedBuildings.Where(b => terrLoc.buildings.Contains(b)).ToList();
        bool hasOwnedBin = fcTerrOwned.Any(b => b is ShippingBin || string.Equals(b.buildingType.Value, "Shipping Bin", StringComparison.OrdinalIgnoreCase));
        if (!hasOwnedBin && !fcTerr.IsEstateKindRemovedByPlayer("ShippingBin"))
        {
            Vector2 nearestBin = GrownChildMiniFarmService.FindNearestShippingBinTile(terrLoc, anchor.ToVector2());
            bool needsBin = nearestBin == Vector2.Zero || Vector2.Distance(nearestBin, anchor.ToVector2()) > 35f;
            if (needsBin)
            {
                return EvaluateCandidateStep(
                    GetLocalizedKindName("ShippingBin"),
                    ShippingBinCostGold, ShippingBinCostWood, 0,
                    footW: 2, footH: 1, requiresNewFootprint: true,
                    preferredZoneKind: TerritoryColoredZone.KindBuildings);
            }
        }

        // Step 2: Fish Pond
        bool hasOwnedPond = fcTerrOwned.Any(b => b is FishPond || string.Equals(b.buildingType.Value, "Fish Pond", StringComparison.OrdinalIgnoreCase));
        if (profile.Territory.HasTask("fish_pond") && !hasOwnedPond && !fcTerr.IsEstateKindRemovedByPlayer("FishPond")
            && !ShouldFishPondWaitForStone(profile, fcTerrOwned))
        {
            return EvaluateCandidateStep(
                GetLocalizedKindName("FishPond"),
                FishPondCostGold, 0, FishPondCostStone,
                footW: 5, footH: 5, requiresNewFootprint: true,
                preferredZoneKind: TerritoryColoredZone.KindBuildings);
        }

        // Step 3: Shed
        var ownedShed = fcTerrOwned.FirstOrDefault(b =>
            string.Equals(b.buildingType.Value, "Shed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(b.buildingType.Value, "Big Shed", StringComparison.OrdinalIgnoreCase));
        bool fcShedVetoed = fcTerr.IsEstateKindRemovedByPlayer("Shed") || fcTerr.IsEstateKindRemovedByPlayer("BigShed");
        if (profile.Territory.HasTask("artisan") && ownedShed == null && !fcShedVetoed)
        {
            return EvaluateCandidateStep(
                GetLocalizedKindName("Shed"),
                ShedCostGold, ShedCostWood, 0,
                footW: 7, footH: 3, requiresNewFootprint: true,
                preferredZoneKind: TerritoryColoredZone.KindBuildings);
        }

        // Step 4: Big Shed upgrade in-place
        if (profile.Territory.HasTask("artisan")
            && ownedShed != null
            && string.Equals(ownedShed.buildingType.Value, "Shed", StringComparison.OrdinalIgnoreCase))
        {
            var shedIndoors = ownedShed.GetIndoors();
            int machineCount = CountChildOwnedMachinesInLocation(shedIndoors, profile.ChildNpcId);
            if (machineCount >= 4)
            {
                return EvaluateCandidateStep(
                    GetLocalizedKindName("BigShed"),
                    BigShedCostGold, BigShedCostWood, BigShedCostStone,
                    footW: 7, footH: 3, requiresNewFootprint: false);
            }
        }

        // Step 5: Expansion Coop
        bool hasAnyCoop = ownedBuildings.Any(b => (b.buildingType.Value ?? string.Empty).Contains("Coop", StringComparison.OrdinalIgnoreCase))
            || GrownChildRanchService.FindOwnedCoop(profile) != null;
        if (IsEligibleForAutonomousExpansionCoop(profile) && ownedShed != null && !hasAnyCoop
            && !fcTerr.IsEstateKindRemovedByPlayer("Coop"))
        {
            return EvaluateCandidateStep(
                GetLocalizedKindName("Coop"),
                ExpansionCoopCostGold, ExpansionCoopCostWood, ExpansionCoopCostStone,
                footW: 6, footH: 3, requiresNewFootprint: true,
                preferredZoneKind: TerritoryColoredZone.KindRanch);
        }

        fc.StatusKind = "all_done";
        return fc;
    }

    public static string FormatForecastSummaryLine(EstateNextBuildForecast? fc)
    {
        if (fc == null)
            return string.Empty;

        switch (fc.StatusKind)
        {
            case "under_construction":
                return I18n.Get("grown_child.qol.forecast.under_construction", new
                {
                    target = fc.TargetName,
                    days = Math.Max(1, fc.DaysRemaining).ToString()
                });

            case "cooldown":
                return I18n.Get("grown_child.qol.forecast.cooldown", new
                {
                    target = fc.TargetName,
                    days = Math.Max(1, fc.DaysRemaining).ToString()
                });

            case "needs_resources":
            {
                var parts = new List<string>(3);
                if (fc.RequiredGold > 0)
                {
                    parts.Add(I18n.Get("grown_child.qol.forecast.gold_part", new
                    {
                        have = fc.CurrentGold.ToString("N0"),
                        need = fc.RequiredGold.ToString("N0")
                    }));
                }
                if (fc.RequiredWood > 0)
                {
                    parts.Add(I18n.Get("grown_child.qol.forecast.wood_part", new
                    {
                        have = fc.CurrentWood.ToString("N0"),
                        need = fc.RequiredWood.ToString("N0")
                    }));
                }
                if (fc.RequiredStone > 0)
                {
                    parts.Add(I18n.Get("grown_child.qol.forecast.stone_part", new
                    {
                        have = fc.CurrentStone.ToString("N0"),
                        need = fc.RequiredStone.ToString("N0")
                    }));
                }
                return I18n.Get("grown_child.qol.forecast.needs_resources", new
                {
                    target = fc.TargetName,
                    missing = string.Join(" | ", parts)
                });
            }

            case "ready_next_day":
                return I18n.Get("grown_child.qol.forecast.ready_next_day", new { target = fc.TargetName });

            case "no_space":
                return I18n.Get("grown_child.qol.forecast.no_space", new { target = fc.TargetName });

            case "preparing_zone":
                return I18n.Get("grown_child.qol.forecast.preparing_zone", new { target = fc.TargetName });

            case "locked":
                return I18n.Get("grown_child.qol.forecast.locked", new { days = Math.Max(0, fc.DaysRemaining).ToString() });

            case "non_buildable":
                return I18n.Get("grown_child.qol.forecast.non_buildable", new { location = fc.LocationLabel });

            case "waits_machine_use":
                return I18n.Get("grown_child.qol.forecast.waits_machine_use", new { target = fc.TargetName });

            case "paused_by_player":
                return I18n.Get("grown_child.qol.forecast.paused_by_player", new { target = fc.TargetName });

            default:
                return I18n.Get("grown_child.qol.forecast.all_done");
        }
    }

    public bool TryDonateMaterialsFromFarmer(
        GrownChildProfile? profile,
        Farmer? donor,
        int woodAmount,
        int stoneAmount,
        bool showLocalFeedback,
        out string feedbackMsg)
    {
        feedbackMsg = string.Empty;
        if (!Context.IsWorldReady || profile == null || donor == null || !profile.IsIndependent)
            return false;

        int wood = Math.Clamp(woodAmount, 0, 999);
        int stone = Math.Clamp(stoneAmount, 0, 999);
        if (wood <= 0 && stone <= 0)
            return false;

        bool isOwnerOrHost = profile.OwnerFarmerId == donor.UniqueMultiplayerID
            || (!Game1.IsMultiplayer && Context.IsMainPlayer);
        if (!isOwnerOrHost)
            return false;

        int hasWood = donor.Items.CountId("(O)388");
        int hasStone = donor.Items.CountId("(O)390");
        if (hasWood < wood || hasStone < stone)
        {
            feedbackMsg = I18n.Get("grown_child.qol.donate.not_enough");
            if (showLocalFeedback)
            {
                Game1.playSound("cancel");
                Game1.addHUDMessage(new HudNotice(feedbackMsg, HUDMessage.error_type));
            }
            return false;
        }

        if (wood > 0)
            donor.Items.ReduceId("(O)388", wood);
        if (stone > 0)
            donor.Items.ReduceId("(O)390", stone);

        string materialLabel = wood > 0
            ? I18n.Get("grown_child.qol.material.wood")
            : I18n.Get("grown_child.qol.material.stone");
        int totalAmount = wood > 0 ? wood : stone;
        feedbackMsg = I18n.Get("grown_child.qol.donate.hud_done", new
        {
            amount = totalAmount.ToString("N0"),
            material = materialLabel,
            childName = profile.DisplayName
        });

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            // GC-01: sin espejo optimista; el host acredita y sincroniza el perfil (o devuelve los objetos si rechaza).
            ModEntry.MultiplayerSync?.SendChildTerritoryDonateRequest(profile.ChildNpcId, wood, stone);
        }
        else
        {
            // v9.3.11 (Co-op): whatever does not fit in the child's Backpack goes back to the donor
            ApplyMaterialDonationOnHost(profile, wood, stone, out int backWood, out int backStone);
            if (backWood > 0)
                donor.addItemByMenuIfNecessary(ItemRegistry.Create("(O)388", backWood));
            if (backStone > 0)
                donor.addItemByMenuIfNecessary(ItemRegistry.Create("(O)390", backStone));
        }

        if (showLocalFeedback)
        {
            try
            {
                Game1.playSound("dwop");
                Game1.playSound("coin");
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            Game1.addHUDMessage(new HudNotice(feedbackMsg, HUDMessage.newQuest_type));
        }

        return true;
    }

    public bool ApplyMaterialDonationOnHost(GrownChildProfile? profile, int woodAmount, int stoneAmount)
        => ApplyMaterialDonationOnHost(profile, woodAmount, stoneAmount, out _, out _);

    /// <summary>
    /// v9.3.11 (Co-op): credits only what fits in the child's Backpack (max stack); <paramref name="excessWood"/> /
    /// <paramref name="excessStone"/> report the part the caller must give back to the donor (never silently lost).
    /// </summary>
    public bool ApplyMaterialDonationOnHost(GrownChildProfile? profile, int woodAmount, int stoneAmount, out int excessWood, out int excessStone)
    {
        excessWood = Math.Max(0, woodAmount);
        excessStone = Math.Max(0, stoneAmount);
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;

        int wood = Math.Clamp(woodAmount, 0, 999);
        int stone = Math.Clamp(stoneAmount, 0, 999);
        if (wood <= 0 && stone <= 0)
            return false;

        profile.Territory ??= new ChildTerritoryData();
        int addedWood = wood > 0 ? profile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood) : 0;
        int addedStone = stone > 0 ? profile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone) : 0;
        excessWood = Math.Max(0, woodAmount) - addedWood;
        excessStone = Math.Max(0, stoneAmount) - addedStone;
        if (addedWood <= 0 && addedStone <= 0)
            return false;
        profile.Territory.NormalizeAndSanitize();
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        return true;
    }

    public static bool TryGetShedInteriorNeedingArtisanWork(GrownChildProfile? profile, out string shedIndoorsName)
    {
        shedIndoorsName = string.Empty;
        if (profile == null || !profile.IsIndependent || !GrownChildTerritoryHelper.CanPerformArtisan(profile))
            return false;

        var ownedIds = profile.Territory?.OwnedEstateBuildingIds;
        if (ownedIds == null || ownedIds.Count == 0)
            return false;

        for (int i = 0; i < ownedIds.Count; i++)
        {
            string id = ownedIds[i];
            if (string.IsNullOrWhiteSpace(id))
                continue;
            var loc = Game1.getLocationFromName(id);
            if (loc?.objects == null || loc.objects.Length == 0)
                continue;

            foreach (var kv in loc.objects.Pairs)
            {
                var obj = kv.Value;
                if (!GrownChildTerritoryHelper.IsChildOwnedMachine(obj, profile.ChildNpcId))
                    continue;
                if ((obj.readyForHarvest.Value && obj.heldObject.Value != null)
                    || CanReloadOwnedArtisanMachine(loc, obj, profile))
                {
                    shedIndoorsName = id;
                    return true;
                }
            }
        }

        return false;
    }

    public bool ApplySetTaskEnabled(GrownChildProfile? profile, string? taskId, bool enabled, bool showLocalFeedback, long? actingFarmerId = null)
    {
        if (!Context.IsWorldReady || profile == null || string.IsNullOrWhiteSpace(taskId) || !profile.IsExpansionActive)
            return false;

        long effectiveFarmerId = actingFarmerId ?? Game1.player?.UniqueMultiplayerID ?? 0L;
        if (Game1.IsMultiplayer && profile.OwnerFarmerId != effectiveFarmerId)
            return false;

        profile.Territory ??= new ChildTerritoryData();
        if (!profile.Territory.IsTaskUnlockedRaw(taskId))
            return false;

        // v9.0 Anti-softlock: the core / last productive task stays ON. Pressing it instead re-authorizes the
        // rebuild of any estate building of that task the player demolished (clears its tombstones).
        bool reauthorizeRebuild = false;
        if (!enabled && IsTaskDisableLocked(profile, taskId))
        {
            if (!HasTombstonesForTask(profile, taskId))
            {
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(
                        I18n.Get("grown_child.qol.tasks.core_locked", new { childName = profile.DisplayName, task = GetLocalizedTaskName(taskId) }),
                        HUDMessage.error_type));
                }
                return false;
            }
            enabled = true;
            reauthorizeRebuild = true;
        }
        else if (enabled && HasTombstonesForTask(profile, taskId))
        {
            reauthorizeRebuild = true;
        }

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            // GC-01: sin mutacion local; el estado autoritativo llega con el sync del perfil del host.
            ModEntry.MultiplayerSync?.SendChildTerritoryTaskToggleRequest(profile.ChildNpcId, taskId.Trim(), enabled);
        }
        else
        {
            ApplySetTaskEnabledOnHost(profile, taskId, enabled, effectiveFarmerId);
        }

        if (showLocalFeedback && reauthorizeRebuild)
        {
            Game1.playSound("smallSelect");
            Game1.addHUDMessage(new HudNotice(
                I18n.Get("grown_child.qol.tasks.rebuild_allowed", new { childName = profile.DisplayName, task = GetLocalizedTaskName(taskId) }),
                HUDMessage.newQuest_type));
        }
        else if (showLocalFeedback)
        {
            Game1.playSound("smallSelect");
            string stateLabel = enabled
                ? I18n.Get("grown_child.qol.tasks.state_on")
                : I18n.Get("grown_child.qol.tasks.state_off");
            string hud = I18n.Get("grown_child.qol.tasks.hud_toggled", new
            {
                childName = profile.DisplayName,
                task = GetLocalizedTaskName(taskId),
                state = stateLabel
            });
            Game1.addHUDMessage(new HudNotice(hud, HUDMessage.newQuest_type));
        }

        return true;
    }

    public void ApplySetTaskEnabledOnHost(GrownChildProfile? profile, string? taskId, bool enabled, long? actingFarmerId = null)
    {
        if (!Context.IsMainPlayer || profile == null || string.IsNullOrWhiteSpace(taskId) || !profile.IsExpansionActive)
            return;

        if (Game1.IsMultiplayer && actingFarmerId.HasValue && profile.OwnerFarmerId != actingFarmerId.Value)
            return;

        profile.Territory ??= new ChildTerritoryData();

        // v9.0 Host-authoritative anti-softlock guard (also covers Farmhand requests and stale clients)
        if (!enabled && IsTaskDisableLocked(profile, taskId))
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Refused disabling '{taskId}' for '{profile.DisplayName}': core or last productive task.", LogLevel.Info);
            long requester = actingFarmerId ?? 0L;
            if (Game1.IsMultiplayer && requester != 0L && requester != (Game1.player?.UniqueMultiplayerID ?? 0L))
            {
                ModEntry.MultiplayerSync?.SendPrivateNotice(
                    requester,
                    I18n.Get("grown_child.qol.tasks.core_locked", new { childName = profile.DisplayName, task = GetLocalizedTaskName(taskId) }),
                    isError: true);
            }
            return;
        }

        // v9.0 Re-enabling a task lifts the player's demolition tombstones of its estate buildings
        bool tombstonesCleared = enabled
            && profile.Territory.IsTaskUnlockedRaw(taskId)
            && profile.Territory.ClearPlayerRemovedEstateKinds(GetEstateKindsAuthorizedByTask(taskId)) > 0;
        bool taskChanged = profile.Territory.SetTaskEnabled(taskId, enabled);
        if (!taskChanged && !tombstonesCleared)
            return;

        profile.Territory.NormalizeAndSanitize();
        if (!enabled)
        {
            GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
            GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
        }
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
    }

    /// <summary>
    /// v9.3.4 Per-child toggle between clearing only painted territory zones (false) and clearing natural
    /// weeds/grass/twigs/stones/debris across the entire BFS-reachable territory map (true). Host-authoritative in Co-op.
    /// </summary>
    public bool ApplySetClearEntireMap(GrownChildProfile? profile, bool clearEntireMap, bool showLocalFeedback, long? actingFarmerId = null)
    {
        if (!Context.IsWorldReady || profile == null || !profile.IsIndependent)
            return false;

        long effectiveFarmerId = actingFarmerId ?? Game1.player?.UniqueMultiplayerID ?? 0L;
        if (Game1.IsMultiplayer && profile.OwnerFarmerId != effectiveFarmerId)
            return false;

        profile.Territory ??= new ChildTerritoryData();
        if (profile.Territory.ClearEntireReachableMap == clearEntireMap)
            return false;

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            // Immediate local UI reflection while the Host validates OwnerFarmerId and broadcasts the authoritative profile.
            profile.Territory.ClearEntireReachableMap = clearEntireMap;
            ModEntry.MultiplayerSync?.SendChildTerritoryClearMapToggleRequest(profile.ChildNpcId, clearEntireMap);
        }
        else
        {
            ApplySetClearEntireMapOnHost(profile, clearEntireMap, effectiveFarmerId);
        }

        if (showLocalFeedback)
        {
            Game1.playSound("smallSelect");
            string hudKey = clearEntireMap
                ? "grown_child.territory.hud_clear_full_map"
                : "grown_child.territory.hud_clear_zones";
            Game1.addHUDMessage(new HudNotice(
                I18n.Get(hudKey, new { childName = profile.DisplayName }),
                HUDMessage.newQuest_type));
        }

        return true;
    }

    public void ApplySetClearEntireMapOnHost(GrownChildProfile? profile, bool clearEntireMap, long? actingFarmerId = null)
    {
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return;

        if (Game1.IsMultiplayer && actingFarmerId.HasValue && profile.OwnerFarmerId != actingFarmerId.Value)
            return;

        profile.Territory ??= new ChildTerritoryData();
        if (profile.Territory.ClearEntireReachableMap == clearEntireMap)
            return;

        profile.Territory.ClearEntireReachableMap = clearEntireMap;
        profile.Territory.NormalizeAndSanitize();
        GrownChildTerritoryWorkDirector.Instance.InvalidatePendingZoneWork(profile.ChildNpcId);
        if (!clearEntireMap)
            GrownChildTerritoryWorkDirector.Instance.ClearZoneClearingOrdersForChild(profile.ChildNpcId);
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
    }

    private static void InvalidateFootprintWalkability(GameLocation loc, int originX, int originY, int footW, int footH)
    {
        for (int x = originX - 1; x <= originX + footW; x++)
        {
            for (int y = originY - 1; y <= originY + footH + 1; y++)
            {
                NpcActionExecutor.InvalidateWalkabilityTile(loc, new Point(x, y));
            }
        }
    }
}
