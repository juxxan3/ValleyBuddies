using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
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

    private GrownChildEstateBuilderService() { }

    private void ResetDailyArtisanEconomyState()
    {
        _workshopPantry.Clear();
        _workshopPantryDemand.Clear();
        _ingredientBuysInTopEntry.Clear();
        _marketPriceCache.Clear();
    }

    public void OnReturnedToTitle()
    {
        _reloadedMachinesToday.Clear();
        _didPondBubbleToday.Clear();
        _reviewedPlacementKeysThisSession.Clear();
        _approachingPlacementReviewKeys.Clear();
        ResetDailyArtisanEconomyState();
        _workshopPantryClosed = false;
    }

    public void OnSaveLoaded()
    {
        _reloadedMachinesToday.Clear();
        _didPondBubbleToday.Clear();
        _reviewedPlacementKeysThisSession.Clear();
        _approachingPlacementReviewKeys.Clear();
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
        ResetDailyArtisanEconomyState();
        _workshopPantryClosed = false;

        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;

        ReconcileAllCompletedEstateBuildings();
        TryRunDailyAutonomousExpansion();
    }

    public void OnDayEnding()
    {
        // v9.1.1 (Q07): unused own ranch produce is sold honestly before sleep (never lost, never sold twice)
        FlushWorkshopPantryAsSales();
        _workshopPantryClosed = true;
        _workshopPantryDemand.Clear();
        _ingredientBuysInTopEntry.Clear();
        _reloadedMachinesToday.Clear();
        _approachingPlacementReviewKeys.Clear();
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
            if (!TryFindClearEstateSpot(destLoc, profile, footW, footH, out Point spot, ignoreBuilding: b))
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
        else
            gold = ShedCostGold / 2;

        if (b is FishPond pond)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(pond.fishType.Value) && pond.currentOccupants.Value > 0
                    && ItemRegistry.Create(pond.fishType.Value, 1, 0, allowNull: true) is StardewValley.Object fish)
                {
                    gold += Math.Max(0, fish.sellToStorePrice()) * pond.currentOccupants.Value;
                }
                if (pond.output.Value is StardewValley.Object pondOut)
                    gold += Math.Max(0, pondOut.sellToStorePrice()) * Math.Max(1, pondOut.Stack);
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
                gold += Math.Max(0, obj.sellToStorePrice());
                if (obj.heldObject.Value is StardewValley.Object held && held is not StardewValley.Objects.Chest)
                    gold += Math.Max(0, held.sellToStorePrice()) * Math.Max(1, held.Stack);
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

    public static string GetLocalizedKindName(string estateKind)
    {
        return (estateKind ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "shippingbin" or "shipping bin" => I18n.Get("grown_child.estate.building.shipping_bin"),
            "fishpond" or "fish pond" => I18n.Get("grown_child.estate.building.fish_pond"),
            "shed" => I18n.Get("grown_child.estate.building.shed"),
            "bigshed" or "big shed" => I18n.Get("grown_child.estate.building.big_shed"),
            "bigchildcottage" or "juxxan.valleybuddies_bigchildcottage" => I18n.Get("grown_child.big_cottage.name"),
            "childcottage" or "juxxan.valleybuddies_childcottage" => I18n.Get("grown_child.estate.building.cottage"),
            "coop" => I18n.Get("grown_child.ranch_place.building.coop"),
            "bigcoop" or "big coop" => I18n.Get("grown_child.ledger.detail.big_coop"),
            "deluxecoop" or "deluxe coop" => I18n.Get("grown_child.ledger.detail.deluxe_coop"),
            "barn" => I18n.Get("grown_child.ranch_place.building.barn"),
            "bigbarn" or "big barn" => I18n.Get("grown_child.ledger.detail.big_barn"),
            "deluxebarn" or "deluxe barn" => I18n.Get("grown_child.ledger.detail.deluxe_barn"),
            _ => I18n.Get("grown_child.estate.building.shed")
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

        if (!GrownChildRanchService.IsPatchClearForRanchBuilding(loc, originX, originY, footW, footH, ignoreBuilding, ignoreCharactersAndAnimals))
            return false;

        Rectangle fullRect = new(originX, originY, footW, footH + 1);
        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
            loc.NameOrUniqueName, fullRect, profile.ChildNpcId, out conflictingSiblingName))
        {
            return false;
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
        Building? ignoreBuilding = null)
    {
        originTile = Point.Zero;
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0 || profile == null)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        Point anchor = ResolveTerritoryAnchor(loc, profile);

        // Case A: Strict search inside assigned TerritoryBounds (sorted by distance to anchor)
        if (profile.Territory != null && profile.Territory.HasBounds)
        {
            Rectangle tb = profile.Territory.GetBoundsRect();
            int minX = Math.Max(2, tb.Left);
            int minY = Math.Max(4, tb.Top);
            int maxX = Math.Min(mapW - footW - 2, tb.Right - footW);
            int maxY = Math.Min(mapH - footH - 3, tb.Bottom - (footH + 1));

            float bestDistSq = float.MaxValue;
            bool found = false;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (!IsPatchValidForChildEstate(loc, profile, x, y, footW, footH, ignoreBuilding, out _))
                        continue;

                    float cx = x + footW * 0.5f;
                    float cy = y + footH * 0.5f;
                    float dSq = Vector2.DistanceSquared(new Vector2(anchor.X, anchor.Y), new Vector2(cx, cy));
                    // Prefer keeping at least 3 tiles breathing room from porch center
                    if (dSq < 12f)
                        dSq += 200f;

                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        originTile = new Point(x, y);
                        found = true;
                    }
                }
            }

            return found;
        }

        // Case B: Clean outward spiral from cottage porch (radius 6..24)
        for (int radius = 6; radius <= 24; radius++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                        continue;

                    int tx = anchor.X + dx;
                    int ty = anchor.Y + dy;
                    if (tx < 2 || ty < 4 || tx + footW >= mapW - 2 || ty + footH + 1 >= mapH - 2)
                        continue;

                    if (IsPatchValidForChildEstate(loc, profile, tx, ty, footW, footH, ignoreBuilding, out _))
                    {
                        originTile = new Point(tx, ty);
                        return true;
                    }
                }
            }
        }

        return false;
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
        if (profile.Territory.HasTask("fish_pond") && !hasOwnedPond && !terrData.IsEstateKindRemovedByPlayer("FishPond"))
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
        if (!TryFindClearEstateSpot(terrLoc, profile, footW, footH, out Point buildTile))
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
            : new[] { "(BC)FishSmoker", "(BC)15", "(BC)12", "(BC)15", "(BC)12", "(BC)FishSmoker" };
        string chosenQid = patioCatalog[existingCount % patioCatalog.Length];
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

        DeductFundsAndMaterials(profile, PatioMachineCostGold, PatioMachineCostWood, 0, "ArtisanPatio", instantComplete);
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
    private static void RecordPlayerRemovedEstateBuildings(IEnumerable<Building> removed)
    {
        if (!Context.IsMainPlayer || removed == null)
            return;

        var reg = GrownChildRegistryService.Instance;
        foreach (var b in removed)
        {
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
        for (int i = 0; i < candidateTiles.Length && placed < targetCount; i++)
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
        }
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
        int unitPrice = 0;
        try { unitPrice = output.sellToStorePrice(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        if (unitPrice <= 0 && !string.IsNullOrWhiteSpace(output.QualifiedItemId))
        {
            unitPrice = GrownChildEconomyService.ResolveExactItemSalePrice(
                output.QualifiedItemId, profile.GrowthStage, out _, out _, explicitQuality: output.Quality);
        }

        goldEarned = Math.Max(0, unitPrice * stack);
        string itemName = !string.IsNullOrWhiteSpace(output.DisplayName)
            ? output.DisplayName
            : I18n.Get("grown_child.ledger.kind.sale_artisan");
        string detailText = stack > 1 ? $"{stack}x {itemName}" : itemName;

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

        string machineKey = $"{profile.ChildNpcId}|{loc.NameOrUniqueName}|{(int)machine.TileLocation.X},{(int)machine.TileLocation.Y}";
        if (Instance._reloadedMachinesToday.Contains(machineKey))
            return false;

        if (!TryClassifySupportedArtisanMachine(machine, out bool isSmoker, out bool isKeg, out bool isJar, out bool isMayo, out bool isCheese, out bool isLoom, out bool isOilMaker))
            return false;

        // v9.1.1 (Q07): same honest input plan as the real reload (own produce 0g, else real market price)
        if (!TryPlanArtisanInput(loc, profile, isSmoker, isKeg, isJar, isMayo, isCheese, isLoom, isOilMaker,
                out string _, out int _, out int totalCost, out bool _))
        {
            return false;
        }
        return totalCost <= 0 || profile.SavingsGold >= totalCost;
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
    private readonly Dictionary<string, int> _ingredientBuysInTopEntry = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _marketPriceCache = new(StringComparer.OrdinalIgnoreCase);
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
            if (!TryClassifySupportedArtisanMachine(obj, out _, out _, out _, out bool isMayo, out bool isCheese, out bool isLoom, out bool isOilMaker))
                continue;
            int k = ResolvePantryKindForMachine(isMayo, isCheese, isLoom, isOilMaker);
            if (k >= 0)
                demand[k]++;
        }
        return demand;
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

    /// <summary>Real vanilla <c>sellToStorePrice()</c> of one normal-quality unit (cached per day, 0 if unknown).</summary>
    private static int GetMarketUnitPrice(string qid)
    {
        var self = Instance;
        if (self._marketPriceCache.TryGetValue(qid, out int cached))
            return cached;

        int price = 0;
        try
        {
            var sample = ItemRegistry.Create(qid, 1, 0, allowNull: true);
            if (sample != null)
                price = Math.Max(0, sample.sellToStorePrice());
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Could not resolve market price for '{qid}': {ex.Message}", LogLevel.Trace);
        }
        self._marketPriceCache[qid] = price;
        return price;
    }

    /// <summary>
    /// Allocation-free plan of the input of one artisan reload. <paramref name="inputQid"/> is empty when the input
    /// comes from the child's own pantry or fish basket. Never buys Truffles (Oil Maker uses own truffles or Corn).
    /// Animal-input machines (Mayo / Cheese / Loom / Oil) only run while the child keeps live animals.
    /// </summary>
    private static bool TryPlanArtisanInput(
        GameLocation loc,
        GrownChildProfile profile,
        bool isSmoker, bool isKeg, bool isJar, bool isMayo, bool isCheese, bool isLoom, bool isOilMaker,
        out string inputQid,
        out int pantryIndex,
        out int totalCost,
        out bool fromFishBasket)
    {
        inputQid = string.Empty;
        pantryIndex = -1;
        totalCost = 0;
        fromFishBasket = false;

        if (isSmoker)
        {
            int coal = GetMarketUnitPrice(CoalQid);
            if (coal <= 0)
                coal = 15;
            if (profile.FishBasketIds != null && profile.FishBasketIds.Count > 0)
            {
                fromFishBasket = true;
                totalCost = coal;
                return true;
            }
            inputQid = GrownChildTerritoryHelper.IsAllSeasonTerritory(loc) ? "(O)836" : "(O)130";
            int fishPrice = GetMarketUnitPrice(inputQid);
            if (fishPrice <= 0)
                return false;
            totalCost = fishPrice + coal;
            return true;
        }

        if (isKeg || isJar)
        {
            inputQid = ResolveSeasonalArtisanProduceQid(loc, forKeg: isKeg);
            totalCost = GetMarketUnitPrice(inputQid);
            return totalCost > 0;
        }

        int kind = ResolvePantryKindForMachine(isMayo, isCheese, isLoom, isOilMaker);
        if (kind < 0)
            return false;

        // A "ranch workshop" never runs on invented produce: no live animals, no animal-input reloads.
        if (GrownChildRanchService.CountOwnedAnimals(profile) <= 0)
            return false;

        if (PantryHasKind(profile, kind, out pantryIndex))
            return true; // own produce: 0g

        inputQid = kind switch
        {
            PantryKindMayo => "(O)176",   // Egg
            PantryKindCheese => "(O)184", // Milk
            PantryKindLoom => "(O)440",   // Wool
            _ => "(O)270"                 // Corn (legal Oil Maker input; Truffles are never bought)
        };
        totalCost = GetMarketUnitPrice(inputQid);
        return totalCost > 0;
    }

    /// <summary>Deducts an ingredient purchase and records it in the Savings Ledger (coalesced per day).</summary>
    private static void ChargeIngredientCost(GrownChildProfile profile, int cost, string itemLabel)
    {
        if (cost <= 0)
            return;

        var self = Instance;
        profile.SavingsGold = Math.Max(0, profile.SavingsGold - cost);

        var top = profile.RecentLedger != null && profile.RecentLedger.Count > 0 ? profile.RecentLedger[0] : null;
        bool sameDayTop = top != null
            && string.Equals(top.Kind, "buy_ingredients", StringComparison.OrdinalIgnoreCase)
            && top.Year == Game1.year
            && string.Equals(top.Season, Game1.currentSeason ?? "spring", StringComparison.OrdinalIgnoreCase)
            && top.Day == Game1.dayOfMonth
            && self._ingredientBuysInTopEntry.ContainsKey(profile.ChildNpcId);

        if (sameDayTop && top != null)
        {
            int n = self._ingredientBuysInTopEntry[profile.ChildNpcId] + 1;
            self._ingredientBuysInTopEntry[profile.ChildNpcId] = n;
            top.DeltaGold -= cost;
            top.BalanceAfter = profile.SavingsGold;
            top.DetailText = I18n.Get("grown_child.estate.ingredients_bought_detail", new { count = n.ToString() });
            profile.TotalGoldSpent += cost;
            GrownChildRegistryService.Instance.MarkProfileDirtyForCoalescedSave(profile);
            return;
        }

        self._ingredientBuysInTopEntry[profile.ChildNpcId] = 1;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(profile, -cost, "buy_ingredients", itemLabel, notifyParentIfSale: false);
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

            int gold = 0;
            for (int i = 0; i < kv.Value.Count; i++)
            {
                try { gold += Math.Max(0, kv.Value[i].sellToStorePrice()); }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Pantry sale price failed for '{kv.Value[i].QualifiedItemId}': {ex.Message}", LogLevel.Trace);
                }
            }
            int count = kv.Value.Count;
            kv.Value.Clear();
            if (gold <= 0)
                continue;

            profile.SavingsGold += gold;
            profile.TotalGoldEarned += gold;
            profile.TotalAnimalProductsSold += count;
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, gold, "sale_ranch", I18n.Get("grown_child.ledger.kind.sale_ranch"), notifyParentIfSale: false);
        }
        _workshopPantry.Clear();
    }

    private static bool TryClassifySupportedArtisanMachine(
        StardewValley.Object machine,
        out bool isSmoker,
        out bool isKeg,
        out bool isJar,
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
        isMayo = qid.Equals("(BC)24", StringComparison.OrdinalIgnoreCase) || itemId == "24";
        isCheese = qid.Equals("(BC)16", StringComparison.OrdinalIgnoreCase) || itemId == "16";
        isLoom = qid.Equals("(BC)17", StringComparison.OrdinalIgnoreCase) || itemId == "17";
        isOilMaker = qid.Equals("(BC)19", StringComparison.OrdinalIgnoreCase) || itemId == "19";
        return isSmoker || isKeg || isJar || isMayo || isCheese || isLoom || isOilMaker;
    }

    /// <summary>
    /// Reloads an idle child-owned artisan BigCraftable machine (at most once per machine per day)
    /// using Stardew Valley 1.6's native <see cref="StardewValley.Object.PlaceInMachine"/> API
    /// (and direct SmokedFish creation for Fish Smoker so the parent's backpack Coal is NEVER touched!).
    /// </summary>
    public static bool TryReloadIdleOwnedArtisanMachine(
        GameLocation? loc,
        StardewValley.Object? machine,
        GrownChildProfile? profile)
    {
        if (!CanReloadOwnedArtisanMachine(loc, machine, profile) || loc == null || machine == null || profile == null)
            return false;

        string machineKey = $"{profile.ChildNpcId}|{loc.NameOrUniqueName}|{(int)machine.TileLocation.X},{(int)machine.TileLocation.Y}";
        if (!TryClassifySupportedArtisanMachine(machine, out bool isSmoker, out bool isKeg, out bool isJar, out bool isMayo, out bool isCheese, out bool isLoom, out bool isOilMaker))
            return false;

        // v9.1.1 (Q07): honest input plan (own pantry / fish basket first, else real market price)
        if (!TryPlanArtisanInput(loc, profile, isSmoker, isKeg, isJar, isMayo, isCheese, isLoom, isOilMaker,
                out string marketQid, out int pantryIndex, out int totalCost, out bool fromFishBasket))
        {
            return false;
        }
        if (totalCost > 0 && profile.SavingsGold < totalCost)
            return false;

        if (isSmoker)
        {
            Item? fishItem = null;
            if (fromFishBasket && profile.FishBasketIds != null && profile.FishBasketIds.Count > 0)
            {
                string fishQid = profile.FishBasketIds[0].Split('|')[0];
                fishItem = ItemRegistry.Create(fishQid, 1, 0, allowNull: true);
            }
            if (fishItem == null)
            {
                fromFishBasket = false;
                string fallbackQid = string.IsNullOrEmpty(marketQid)
                    ? (GrownChildTerritoryHelper.IsAllSeasonTerritory(loc) ? "(O)836" : "(O)130")
                    : marketQid;
                fishItem = ItemRegistry.Create(fallbackQid, 1, 0, allowNull: true);
                int coal = GetMarketUnitPrice(CoalQid);
                totalCost = GetMarketUnitPrice(fallbackQid) + (coal > 0 ? coal : 15);
                if (profile.SavingsGold < totalCost)
                    return false;
            }

            // NEVER call PlaceInMachine on FishSmoker (SDV 1.6 would consume Coal from owner.Items!).
            // Construct authentic (O)SmokedFish directly; the coal (and fish, if bought) is paid from savings.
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

            if (fromFishBasket && profile.FishBasketIds != null && profile.FishBasketIds.Count > 0)
                profile.FishBasketIds.RemoveAt(0);

            string smokerLabel = fromFishBasket
                ? (ItemRegistry.Create(CoalQid, 1, 0, allowNull: true)?.DisplayName ?? "Coal")
                : (fishObj.DisplayName ?? fishObj.Name);
            ChargeIngredientCost(profile, totalCost, smokerLabel);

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
        if (pantryIndex >= 0
            && Instance._workshopPantry.TryGetValue(profile.ChildNpcId, out pantryList)
            && pantryIndex < pantryList.Count)
        {
            inputItem = pantryList[pantryIndex];
            totalCost = 0;
        }
        else if (!string.IsNullOrEmpty(marketQid))
        {
            inputItem = ItemRegistry.Create(marketQid, 1, 0, allowNull: true);
        }

        if (inputItem == null)
            return false;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        if (owner == null)
            return false;

        string inputLabel = inputItem.DisplayName ?? inputItem.Name ?? marketQid;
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

        if (pantryList != null && pantryIndex >= 0 && pantryIndex < pantryList.Count)
            pantryList.RemoveAt(pantryIndex);

        // Keep Keg & Preserves Jar responsive for visible family workshop pacing (capped naturally to 360/240 min)
        if (isKeg && machine.MinutesUntilReady > 360)
            machine.MinutesUntilReady = 360;
        else if (isJar && machine.MinutesUntilReady > 240)
            machine.MinutesUntilReady = 240;

        ChargeIngredientCost(profile, totalCost, inputLabel);

        Instance._reloadedMachinesToday.Add(machineKey);
        return true;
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
                    Game1.addHUDMessage(new HUDMessage(reply, HUDMessage.newQuest_type));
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
                    Game1.addHUDMessage(new HUDMessage(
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
                Game1.addHUDMessage(new HUDMessage(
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
                    Game1.addHUDMessage(new HUDMessage(occMsg, HUDMessage.error_type));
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
                if (crossIndoors != null)
                    building.updateInteriorWarps(crossIndoors);
                else
                    building.updateInteriorWarps();
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            GrownChildRanchService.EvacuateEntitiesFromRanchFootprint(destLoc, newTile.X, newTile.Y, footW, footH);
            InvalidateFootprintWalkability(hostLoc, oldX, oldY, footW, footH);
            InvalidateFootprintWalkability(destLoc, newTile.X, newTile.Y, footW, footH);
            if (GrownChildBuildingCatalogService.IsChildCottage(building))
                GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();

            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Estate] Relocated '{profile.DisplayName}''s {building.buildingType.Value} {hostLoc.NameOrUniqueName}({oldX},{oldY}) -> {destLoc.NameOrUniqueName}({newTile.X},{newTile.Y}).",
                LogLevel.Info);
        }
        else
        {
            GrownChildRanchService.ClearNaturalDebrisUnderRanchFootprint(hostLoc, newTile.X, newTile.Y, footW, footH);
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
            Game1.addHUDMessage(new HUDMessage(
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
        return profile.SavingsGold - gold >= GrownChildHomeDecorService.GetOperatingReserveGold(profile)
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
            + Math.Max(0, profile.LoanOwedToParentGold);
    }

    private static void DeductFundsAndMaterials(
        GrownChildProfile profile,
        int gold,
        int wood,
        int stone,
        string estateKind,
        bool instantComplete)
    {
        if (instantComplete)
            return;

        int spentGold = Math.Min(profile.SavingsGold, gold);
        profile.SavingsGold = Math.Max(0, profile.SavingsGold - spentGold);
        profile.Territory.WoodCount = Math.Max(0, profile.Territory.WoodCount - wood);
        profile.Territory.StoneCount = Math.Max(0, profile.Territory.StoneCount - stone);

        if (spentGold > 0)
        {
            string label = estateKind == "ArtisanPatio"
                ? I18n.Get("grown_child.ledger.kind.estate_build")
                : $"{I18n.Get("grown_child.ledger.kind.estate_build")}: {GetLocalizedKindName(estateKind)}";
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile, -spentGold, "estate_build", label, notifyParentIfSale: false);
        }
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
                return created;
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        return null;
    }

    private static bool TryFindClearOutdoorPatioTile(GameLocation loc, GrownChildProfile profile, out Vector2 tile)
    {
        tile = Vector2.Zero;
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        Point anchor = ResolveTerritoryAnchor(loc, profile);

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
                    if (tx < 2 || ty < 4 || tx >= mapW - 2 || ty >= mapH - 2)
                        continue;

                    Point pt = new(tx, ty);
                    if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, pt))
                        continue;
                    if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(loc.NameOrUniqueName, new Rectangle(tx, ty, 1, 1), profile.ChildNpcId, out _))
                        continue;

                    Vector2 v = new(tx, ty);
                    if (loc.isWaterTile(tx, ty) || loc.objects.ContainsKey(v) || loc.getBuildingAt(v) != null)
                        continue;
                    if (loc.terrainFeatures.ContainsKey(v))
                        continue;
                    if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty))
                        continue;

                    // Keep adjacent south tile passable so the child & player can always reach it cleanly
                    if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty + 1))
                        continue;

                    tile = v;
                    return true;
                }
            }
        }

        return false;
    }

    private static string ResolveSeasonalArtisanProduceQid(GameLocation loc, bool forKeg)
    {
        if (GrownChildTerritoryHelper.IsAllSeasonTerritory(loc))
            return forKeg ? "(O)832" : "(O)834"; // Pineapple / Mango

        string s = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        if (forKeg)
        {
            return s switch
            {
                "summer" => "(O)258", // Blueberry
                "fall" => "(O)282",   // Cranberries
                "winter" => "(O)414", // Crystal Fruit
                _ => "(O)400"         // Strawberry
            };
        }

        return s switch
        {
            "summer" => "(O)254", // Melon
            "fall" => "(O)276",   // Pumpkin
            "winter" => "(O)412", // Winter Root
            _ => "(O)190"         // Cauliflower
        };
    }

    internal static Point ResolveTerritoryAnchor(GameLocation loc, GrownChildProfile profile)
    {
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        if (porch != Point.Zero)
            return porch;

        if (profile.Territory != null && profile.Territory.HasBounds)
        {
            Rectangle tb = profile.Territory.GetBoundsRect();
            return new Point(tb.X + tb.Width / 2, tb.Y + tb.Height / 2);
        }

        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 80;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 65;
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

        EstateNextBuildForecast EvaluateCandidateStep(string targetName, int reqGold, int reqWood, int reqStone, int footW, int footH, bool requiresNewFootprint)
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
            if (requiresNewFootprint && !TryFindClearEstateSpot(terrLoc, profile, footW, footH, out _))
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
                    footW: 2, footH: 1, requiresNewFootprint: true);
            }
        }

        // Step 2: Fish Pond
        bool hasOwnedPond = fcTerrOwned.Any(b => b is FishPond || string.Equals(b.buildingType.Value, "Fish Pond", StringComparison.OrdinalIgnoreCase));
        if (profile.Territory.HasTask("fish_pond") && !hasOwnedPond && !fcTerr.IsEstateKindRemovedByPlayer("FishPond"))
        {
            return EvaluateCandidateStep(
                GetLocalizedKindName("FishPond"),
                FishPondCostGold, 0, FishPondCostStone,
                footW: 5, footH: 5, requiresNewFootprint: true);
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
                footW: 7, footH: 3, requiresNewFootprint: true);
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
                footW: 6, footH: 3, requiresNewFootprint: true);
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
                Game1.addHUDMessage(new HUDMessage(feedbackMsg, HUDMessage.error_type));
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
            ApplyMaterialDonationOnHost(profile, wood, stone);
        }

        if (showLocalFeedback)
        {
            try
            {
                Game1.playSound("dwop");
                Game1.playSound("coin");
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Estate] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            Game1.addHUDMessage(new HUDMessage(feedbackMsg, HUDMessage.newQuest_type));
        }

        return true;
    }

    public bool ApplyMaterialDonationOnHost(GrownChildProfile? profile, int woodAmount, int stoneAmount)
    {
        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;

        int wood = Math.Clamp(woodAmount, 0, 999);
        int stone = Math.Clamp(stoneAmount, 0, 999);
        if (wood <= 0 && stone <= 0)
            return false;

        profile.Territory ??= new ChildTerritoryData();
        profile.Territory.WoodCount += wood;
        profile.Territory.StoneCount += stone;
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
                    Game1.addHUDMessage(new HUDMessage(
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
            Game1.addHUDMessage(new HUDMessage(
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
            Game1.addHUDMessage(new HUDMessage(hud, HUDMessage.newQuest_type));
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
