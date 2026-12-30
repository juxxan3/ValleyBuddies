using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Systems.GrownChildren.Storefront;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildRanchService
{
    public static bool IsBuildingInCurrentTerritory(GrownChildProfile? profile, GameLocation? buildingLoc)
    {
        if (profile == null || buildingLoc == null)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
            return false;

        return ReferenceEquals(buildingLoc, terrLoc)
            || (!string.IsNullOrWhiteSpace(buildingLoc.NameOrUniqueName)
                && string.Equals(buildingLoc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool DoesBuildingMatchRanchKind(Building b, string kind)
    {
        bool wantBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
        if (b.modData != null && b.modData.TryGetValue(RanchKindModDataKey, out string? bKind) && !string.IsNullOrWhiteSpace(bKind))
        {
            if (wantBarn)
                return bKind.Contains("Barn", StringComparison.OrdinalIgnoreCase);
            return bKind.Contains("Coop", StringComparison.OrdinalIgnoreCase);
        }

        string bt = b.buildingType.Value ?? string.Empty;
        return wantBarn
            ? bt.Contains("Barn", StringComparison.OrdinalIgnoreCase)
            : bt.Contains("Coop", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Authoritative physical resolver for a child's owned Coop or Barn:
    /// searches the child's current territory map FIRST, and only falls back to other buildable maps
    /// (such as <c>Farm</c> after a territory move) when <paramref name="currentTerritoryOnly"/> is <c>false</c>.
    /// Always verifies the building is physically present in <c>buildingLoc.buildings</c> and tagged with
    /// <see cref="RanchOwnerModDataKey"/>; never trusts stale cached profile fields alone.
    /// </summary>
    public static bool TryResolveOwnedRanchBuilding(
        GrownChildProfile? profile,
        string buildingKind,
        out GameLocation? buildingLoc,
        out Building? building,
        bool currentTerritoryOnly = false)
    {
        buildingLoc = null;
        building = null;
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;

        bool isBarn = string.Equals(buildingKind, "Barn", StringComparison.OrdinalIgnoreCase);
        string cleanKind = isBarn ? "Barn" : "Coop";
        string? indoorsHint = isBarn ? profile.AssignedBarnIndoorsName : profile.AssignedCoopIndoorsName;

        bool TryScanLocation(GameLocation? loc, out Building? exactMatch, out Building? kindFallback)
        {
            exactMatch = null;
            kindFallback = null;
            if (loc?.buildings == null)
                return false;

            for (int i = 0; i < loc.buildings.Count; i++)
            {
                var b = loc.buildings[i];
                if (b == null || !IsOwnedRanchBuilding(b, profile.ChildNpcId) || !DoesBuildingMatchRanchKind(b, cleanKind))
                    continue;

                string? bIndoors = b.GetIndoorsName();
                if (!string.IsNullOrWhiteSpace(indoorsHint)
                    && !string.IsNullOrWhiteSpace(bIndoors)
                    && string.Equals(bIndoors, indoorsHint, StringComparison.OrdinalIgnoreCase))
                {
                    exactMatch = b;
                    return true;
                }

                kindFallback ??= b;
            }

            return false;
        }

        // 1. Always prioritize the child's active territory location
        var preferredLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (preferredLoc != null)
        {
            if (TryScanLocation(preferredLoc, out var prefExact, out var prefFallback) && prefExact != null)
            {
                buildingLoc = preferredLoc;
                building = prefExact;
                return true;
            }
            if (prefFallback != null)
            {
                buildingLoc = preferredLoc;
                building = prefFallback;
                return true;
            }
        }

        if (currentTerritoryOnly)
            return false;

        // 2. Fallback scan across remaining buildable outdoor locations (e.g. legacy buildings left on Farm)
        Building? remoteFallback = null;
        GameLocation? remoteFallbackLoc = null;

        string homeExtName = GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile);
        var homeExtLoc = !string.IsNullOrWhiteSpace(homeExtName) ? Game1.getLocationFromName(homeExtName) : null;
        if (homeExtLoc != null && !ReferenceEquals(homeExtLoc, preferredLoc)
            && !string.Equals(homeExtLoc.NameOrUniqueName, preferredLoc?.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
        {
            if (TryScanLocation(homeExtLoc, out var homeExact, out var homeFb) && homeExact != null)
            {
                buildingLoc = homeExtLoc;
                building = homeExact;
                return true;
            }
            if (homeFb != null)
            {
                remoteFallback = homeFb;
                remoteFallbackLoc = homeExtLoc;
            }
        }

        var buildableLocs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        for (int i = 0; i < buildableLocs.Count; i++)
        {
            var loc = buildableLocs[i];
            if (loc == null
                || ReferenceEquals(loc, preferredLoc)
                || ReferenceEquals(loc, homeExtLoc)
                || loc.buildings == null)
            {
                continue;
            }

            if (TryScanLocation(loc, out var exact, out var fb) && exact != null)
            {
                buildingLoc = loc;
                building = exact;
                return true;
            }
            if (remoteFallback == null && fb != null)
            {
                remoteFallback = fb;
                remoteFallbackLoc = loc;
            }
        }

        if (remoteFallback != null && remoteFallbackLoc != null)
        {
            buildingLoc = remoteFallbackLoc;
            building = remoteFallback;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Strict physical resolver for Marnie animal purchases:
    /// - On buildable territories (<c>IsBuildableLocation() == true</c>): ONLY accepts a finished owned Coop/Barn
    ///   physically present on the child's CURRENT territory with real free capacity (<c>!ah.isFull()</c>).
    /// - On non-buildable territories (e.g. IslandWest): only accepts a finished physical Coop/Barn on another
    ///   buildable map (e.g. <c>Farm</c>) if it actually exists and has real free capacity.
    /// </summary>
    public static bool TryResolveOwnedRanchBuildingForMarnie(
        GrownChildProfile? profile,
        string buildingKind,
        out GameLocation? buildingLoc,
        out Building? building)
    {
        buildingLoc = null;
        building = null;
        if (profile == null || !profile.IsIndependent)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
            return false;

        bool requireCurrentTerritory = terrLoc.IsBuildableLocation();
        if (!TryResolveOwnedRanchBuilding(profile, buildingKind, out var loc, out var bldg, currentTerritoryOnly: requireCurrentTerritory))
            return false;

        if (loc?.buildings == null || bldg == null || !loc.buildings.Contains(bldg))
            return false;
        if (bldg.daysOfConstructionLeft.Value > 0)
            return false;
        if (bldg.GetIndoors() is not AnimalHouse ah || ah.isFull())
            return false;

        buildingLoc = loc;
        building = bldg;
        return true;
    }

    /// <summary>
    /// Strict physical resolver for Robin Coop/Barn upgrades:
    /// on buildable territories, only upgrades buildings physically located in the child's current territory so
    /// savings are never spent upgrading a remote building left behind on an old map.
    /// </summary>
    public static bool TryResolveOwnedRanchBuildingForUpgrade(
        GrownChildProfile? profile,
        string buildingKind,
        out GameLocation? buildingLoc,
        out Building? building)
    {
        buildingLoc = null;
        building = null;
        if (profile == null || !profile.IsIndependent)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null)
            return false;

        bool requireCurrentTerritory = terrLoc.IsBuildableLocation();
        if (!TryResolveOwnedRanchBuilding(profile, buildingKind, out var loc, out var bldg, currentTerritoryOnly: requireCurrentTerritory))
            return false;

        if (loc?.buildings == null || bldg == null || !loc.buildings.Contains(bldg))
            return false;

        buildingLoc = loc;
        building = bldg;
        return true;
    }

    public static Building? FindOwnedCoop(GrownChildProfile? profile)
    {
        return TryResolveOwnedRanchBuilding(profile, "Coop", out _, out var bldg, currentTerritoryOnly: false) ? bldg : null;
    }

    public static Building? FindOwnedBarn(GrownChildProfile? profile)
    {
        return TryResolveOwnedRanchBuilding(profile, "Barn", out _, out var bldg, currentTerritoryOnly: false) ? bldg : null;
    }

    public static bool HasCompletedCoop(GrownChildProfile? profile)
    {
        return TryResolveOwnedRanchBuilding(profile, "Coop", out var loc, out var coop, currentTerritoryOnly: false)
            && loc != null && coop != null && coop.daysOfConstructionLeft.Value <= 0;
    }

    /// <summary>
    /// Safely moves any outdoor <see cref="FarmAnimal"/>s belonging to <paramref name="building"/> back inside its
    /// <see cref="AnimalHouse"/> and closes the animal door before relocating the building across maps.
    /// Zero animals are ever lost or orphaned on the origin map.
    /// </summary>
    internal static int TuckBuildingAnimalsIndoorsForRelocation(GameLocation? originLoc, Building? building)
    {
        if (originLoc == null || building?.GetIndoors() is not AnimalHouse ah)
            return 0;

        int tucked = 0;
        if (ah.animalsThatLiveHere != null && ah.animalsThatLiveHere.Count > 0)
        {
            var ids = ah.animalsThatLiveHere.ToList();
            for (int i = 0; i < ids.Count; i++)
            {
                long aid = ids[i];
                if (originLoc.animals.TryGetValue(aid, out var outdoorAnimal) && outdoorAnimal != null)
                {
                    originLoc.animals.Remove(aid);
                    if (!ah.animals.ContainsKey(aid))
                        ah.animals.Add(aid, outdoorAnimal);
                    outdoorAnimal.currentLocation = ah;
                    try
                    {
                        outdoorAnimal.setRandomPosition(ah);
                    }
                    catch (Exception ex)
                    {
                        ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical indoor animal positioning fallback: {ex.Message}", LogLevel.Trace);
                        outdoorAnimal.Position = new Vector2(4 * 64f, 6 * 64f);
                    }
                    tucked++;
                }
            }
        }

        building.animalDoorOpen.Value = false;
        return tucked;
    }

    /// <summary>
    /// Relocates a child's existing owned Coop / Barn across maps into clear spots inside <paramref name="destLoc"/>
    /// with all live animals preserved intact. Buildings that are under construction, upgrading, occupied by a farmer,
    /// or cannot fit yet are kept safely intact on their origin map (never demolished or emptied). Host-only.
    /// </summary>
    public bool TryRelocateOwnedRanchBuildingsToTerritory(GrownChildProfile? profile, GameLocation? destLoc, out int movedCount)
    {
        movedCount = 0;
        if (!Context.IsMainPlayer || profile == null || destLoc == null || !destLoc.IsBuildableLocation())
            return false;

        // v9.1.1 (Q03): every owned Coop / Barn (e.g. starter coop + estate expansion coop), not only the assigned one.
        var allOwned = CollectAllOwnedRanchBuildings(profile);
        for (int k = 0; k < allOwned.Count; k++)
        {
            var (kind, originLoc, bldg) = allOwned[k];
            bool isAssigned = IsAssignedRanchBuilding(profile, kind, bldg);

            if (ReferenceEquals(originLoc, destLoc)
                || string.Equals(originLoc.NameOrUniqueName, destLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (bldg.daysOfConstructionLeft.Value > 0 || bldg.daysUntilUpgrade.Value > 0)
                continue;

            var indoors = bldg.GetIndoors();
            if (indoors != null && indoors.farmers.Any())
                continue;

            int footW = Math.Max(1, bldg.tilesWide.Value);
            int footH = Math.Max(1, bldg.tilesHigh.Value);
            Point spot = Point.Zero;
            bool foundSpot = false;
            // v9.2.1 Prioritize explicit Amber "ranch" colored zones BEFORE BesideCoop when relocating Barn/Coop
            if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindRanch))
            {
                foundSpot = GrownChildEstateBuilderService.TryFindClearEstateSpot(
                    destLoc, profile, footW, footH, out spot, ignoreBuilding: bldg,
                    preferredZoneKind: TerritoryColoredZone.KindRanch);
            }
            if (!foundSpot && string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase))
            {
                foundSpot = TryFindOrderedBarnSpotBesideCoop(destLoc, profile, footW, footH, out spot, ignoreCharactersAndAnimals: true);
            }
            if (!foundSpot)
            {
                foundSpot = GrownChildEstateBuilderService.TryFindClearEstateSpot(
                    destLoc, profile, footW, footH, out spot, ignoreBuilding: bldg,
                    preferredZoneKind: TerritoryColoredZone.KindRanch);
            }
            if (!foundSpot)
            {
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][Ranch] Kept '{profile.DisplayName}''s {kind} intact on '{originLoc.NameOrUniqueName}': no clear {footW}x{footH + 1} spot in '{destLoc.NameOrUniqueName}' yet.",
                    LogLevel.Info);
                continue;
            }

            // A secondary building must never steal the assigned Coop / Barn slot of the profile
            string keepCoopName = profile.AssignedCoopIndoorsName, keepBarnName = profile.AssignedBarnIndoorsName;
            int keepCoopX = profile.AssignedCoopTileX, keepCoopY = profile.AssignedCoopTileY, keepCoopTier = profile.CoopTier;
            int keepBarnX = profile.AssignedBarnTileX, keepBarnY = profile.AssignedBarnTileY, keepBarnTier = profile.BarnTier;
            if (TryRelocateRanchBuildingAcrossMaps(profile, bldg, originLoc, destLoc, spot))
            {
                movedCount++;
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
        }

        if (movedCount > 0)
            ReconcileRanchBuildingsOnFarm();

        return movedCount > 0;
    }

    /// <summary>v9.1.1 (Q03) Every Coop / Barn owned by the child on any buildable outdoor map.</summary>
    internal static List<(string Kind, GameLocation Loc, Building Building)> CollectAllOwnedRanchBuildings(GrownChildProfile profile)
    {
        var result = new List<(string, GameLocation, Building)>(2);
        if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return result;
        var locs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        for (int i = 0; i < locs.Count; i++)
        {
            var loc = locs[i];
            if (loc?.buildings == null)
                continue;
            for (int j = 0; j < loc.buildings.Count; j++)
            {
                var b = loc.buildings[j];
                if (b == null || !IsOwnedRanchBuilding(b, profile.ChildNpcId))
                    continue;
                if (DoesBuildingMatchRanchKind(b, "Barn"))
                    result.Add(("Barn", loc, b));
                else if (DoesBuildingMatchRanchKind(b, "Coop"))
                    result.Add(("Coop", loc, b));
            }
        }
        return result;
    }

    /// <summary>True when <paramref name="b"/> is the Coop / Barn the profile points to (or no assignment exists yet).</summary>
    private static bool IsAssignedRanchBuilding(GrownChildProfile profile, string kind, Building b)
    {
        string assigned = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase)
            ? profile.AssignedBarnIndoorsName
            : profile.AssignedCoopIndoorsName;
        return string.IsNullOrWhiteSpace(assigned)
            || string.Equals(assigned, b.GetIndoorsName(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The doors of a building that has just come from <paramref name="from"/> lead to where it stands now. The game itself
    /// only does this for the doors that led to the Farm, and the others would still open on the old map.
    /// </summary>
    internal static void PointExitsHere(Building building, GameLocation from)
    {
        GameLocation? inside = building.GetIndoors();
        building.updateInteriorWarps(inside);
        if (inside == null || building.GetParentLocation() is not { } here)
            return;
        foreach (Warp way in inside.warps)
        {
            if (way.TargetName != from.NameOrUniqueName || from.NameOrUniqueName == here.NameOrUniqueName)
                continue;
            way.TargetName = here.NameOrUniqueName;
            way.TargetX = building.humanDoor.X + building.tileX.Value;
            way.TargetY = building.humanDoor.Y + building.tileY.Value + 1;
        }
    }

    internal static bool TryRelocateRanchBuildingAcrossMaps(
        GrownChildProfile profile,
        Building building,
        GameLocation originLoc,
        GameLocation destLoc,
        Point destTile)
    {
        if (!Context.IsMainPlayer || profile == null || building == null || originLoc == null || destLoc == null)
            return false;
        if (!destLoc.IsBuildableLocation() || originLoc.buildings == null || !originLoc.buildings.Contains(building))
            return false;
        if (building.daysOfConstructionLeft.Value > 0 || building.daysUntilUpgrade.Value > 0)
            return false;

        var indoors = building.GetIndoors();
        if (indoors != null && (indoors.farmers.Any() || indoors.characters.Any() && !ShopHouse.IsOne(building)))
        {
            // v9.3.10 (A3e): say why the building stayed on its old map (retried on the next reconcile)
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][Ranch] '{building.buildingType.Value}' ({indoors.NameOrUniqueName}) not relocated across maps: {indoors.farmers.Count()} farmer(s) and {indoors.characters.Count} character(s) inside; retrying later.",
                LogLevel.Info);
            return false;
        }

        int footW = Math.Max(1, building.tilesWide.Value);
        int footH = Math.Max(1, building.tilesHigh.Value);
        int oldX = building.tileX.Value;
        int oldY = building.tileY.Value;

        int tucked = TuckBuildingAnimalsIndoorsForRelocation(originLoc, building);

        originLoc.buildings.Remove(building);
        ClearNaturalDebrisUnderRanchFootprint(destLoc, destTile.X, destTile.Y, footW, footH, creditBackpackProfile: profile);
        building.tileX.Value = destTile.X;
        building.tileY.Value = destTile.Y;
        building.parentLocationName.Value = destLoc.NameOrUniqueName;
        building.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
        if (indoors != null && !string.IsNullOrWhiteSpace(destLoc.NameOrUniqueName))
            indoors.parentLocationName.Value = destLoc.NameOrUniqueName;

        destLoc.buildings.Add(building);
        try
        {
            PointExitsHere(building, originLoc);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] updateInteriorWarps failed after relocating '{building.buildingType.Value}' to '{destLoc.NameOrUniqueName}': {ex.Message}", LogLevel.Warn);
        }

        EvacuateEntitiesFromRanchFootprint(destLoc, destTile.X, destTile.Y, footW, footH);
        for (int x = oldX - 1; x <= oldX + footW; x++)
            for (int y = oldY - 1; y <= oldY + footH + 1; y++)
                NpcActionExecutor.InvalidateWalkabilityTile(originLoc, new Point(x, y));
        for (int x = destTile.X - 1; x <= destTile.X + footW; x++)
            for (int y = destTile.Y - 1; y <= destTile.Y + footH + 1; y++)
                NpcActionExecutor.InvalidateWalkabilityTile(destLoc, new Point(x, y));
        GrownChildTerritoryHelper.InvalidateReachabilityCache(originLoc.NameOrUniqueName);
        if (!ReferenceEquals(originLoc, destLoc))
            GrownChildTerritoryHelper.InvalidateReachabilityCache(destLoc.NameOrUniqueName);

        string bIndoors = building.GetIndoorsName() ?? string.Empty;
        if (DoesBuildingMatchRanchKind(building, "Barn"))
        {
            profile.AssignedBarnIndoorsName = bIndoors;
            profile.AssignedBarnTileX = destTile.X;
            profile.AssignedBarnTileY = destTile.Y;
            profile.BarnTier = GetBuildingTier(building, isBarn: true);
        }
        else if (DoesBuildingMatchRanchKind(building, "Coop"))
        {
            profile.AssignedCoopIndoorsName = bIndoors;
            profile.AssignedCoopTileX = destTile.X;
            profile.AssignedCoopTileY = destTile.Y;
            profile.CoopTier = GetBuildingTier(building, isBarn: false);
        }

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Ranch] Relocated '{profile.DisplayName}''s {building.buildingType.Value} '{bIndoors}' {originLoc.NameOrUniqueName}({oldX},{oldY}) -> {destLoc.NameOrUniqueName}({destTile.X},{destTile.Y}) (tuckedOutdoorAnimals={tucked}).",
            LogLevel.Info);
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.1.0 Dual Strategy for Rancher Children on Non-Buildable Territories
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsArtisanWorkshopMode(GrownChildProfile? profile)
    {
        if (profile == null
            || !profile.IsIndependent
            || !profile.IsRancher
            || !string.Equals(profile.NonBuildableRanchStrategy, "artisan_workshop", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        return terrLoc != null && !terrLoc.IsBuildableLocation();
    }

    public static bool CanManageNonBuildableRanch(
        GrownChildProfile? profile,
        out GameLocation? remoteLoc,
        out int estimatedTotalGold,
        out int animalCount)
    {
        remoteLoc = null;
        estimatedTotalGold = 0;
        animalCount = 0;

        if (profile == null || !profile.IsIndependent || !profile.IsRancher)
            return false;
        if (string.Equals(profile.NonBuildableRanchStrategy, "liquidated", StringComparison.OrdinalIgnoreCase))
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || terrLoc.IsBuildableLocation())
            return false;

        int bldgGold = EstimateRanchLiquidationValue(profile, out int animalsGold, out animalCount, out remoteLoc);
        estimatedTotalGold = bldgGold + animalsGold;
        return remoteLoc != null && bldgGold > 0;
    }

    public static int EstimateRanchLiquidationValue(
        GrownChildProfile? profile,
        out int animalsGold,
        out int animalCount,
        out GameLocation? remoteLoc)
    {
        animalsGold = 0;
        animalCount = 0;
        remoteLoc = null;
        if (profile == null)
            return 0;

        int buildingGold = 0;
        var seenAnimals = new HashSet<long>();
        string[] kinds = { "Coop", "Barn" };

        for (int k = 0; k < kinds.Length; k++)
        {
            string kind = kinds[k];
            if (!TryResolveOwnedRanchBuilding(profile, kind, out var bLoc, out var bldg, currentTerritoryOnly: false)
                || bLoc == null || bldg == null || IsBuildingInCurrentTerritory(profile, bLoc))
            {
                continue;
            }

            remoteLoc ??= bLoc;
            bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
            int tier = GetBuildingTier(bldg, isBarn);
            buildingGold += GetFairBuildingLiquidationGold(isBarn, tier);

            if (bldg.GetIndoors() is AnimalHouse ah)
            {
                CollectBuildingAnimalsForValuation(bLoc, ah, seenAnimals, ref animalsGold, ref animalCount);
            }
        }

        return buildingGold;
    }

    /// <summary>
    /// v9.3.11 (D8): a liquidated Coop / Barn refunds 50 % of everything paid for it (base + upgrades), the same rule as
    /// the estate Shed / Fish Pond / Shipping Bin. The prompt estimate and the real credit both call this method.
    /// </summary>
    private static int GetFairBuildingLiquidationGold(bool isBarn, int tier)
    {
        int paid;
        if (isBarn)
        {
            paid = tier switch
            {
                >= 3 => BarnCostGold + BigBarnCostGold + DeluxeBarnCostGold,
                2 => BarnCostGold + BigBarnCostGold,
                _ => BarnCostGold
            };
        }
        else
        {
            paid = tier switch
            {
                >= 3 => CoopCostGold + BigCoopCostGold + DeluxeCoopCostGold,
                2 => CoopCostGold + BigCoopCostGold,
                _ => CoopCostGold
            };
        }
        return paid / 2;
    }

    /// <summary>v9.3.11 (D8): the animal's real vanilla <c>getSellPrice()</c> (no artificial 400g floor). Shared by estimate and credit.</summary>
    private static int GetAnimalLiquidationGold(FarmAnimal? animal)
    {
        if (animal == null)
            return 0;
        try
        {
            return Math.Max(0, animal.getSellPrice());
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Animal sell price unavailable for '{animal.displayName}': {ex.Message}", LogLevel.Warn);
            return 0;
        }
    }

    private static void CollectBuildingAnimalsForValuation(
        GameLocation originLoc,
        AnimalHouse ah,
        HashSet<long> seenAnimals,
        ref int animalsGold,
        ref int animalCount)
    {
        int localGold = animalsGold;
        int localCount = animalCount;

        void AddAnimal(long aid, FarmAnimal? a)
        {
            if (a == null || !seenAnimals.Add(aid))
                return;
            localGold += GetAnimalLiquidationGold(a);
            localCount++;
        }

        if (ah.animals != null)
        {
            foreach (var kv in ah.animals.Pairs)
                AddAnimal(kv.Key, kv.Value);
        }

        if (ah.animalsThatLiveHere != null && originLoc.animals != null)
        {
            for (int i = 0; i < ah.animalsThatLiveHere.Count; i++)
            {
                long aid = ah.animalsThatLiveHere[i];
                if (originLoc.animals.TryGetValue(aid, out var outdoorAnimal))
                    AddAnimal(aid, outdoorAnimal);
            }
        }

        animalsGold = localGold;
        animalCount = localCount;
    }

    public bool TryPromptNonBuildableRanchStrategy(GrownChildProfile? profile, Farmer? owner)
    {
        if (!Context.IsWorldReady || profile == null || owner == null || Game1.currentLocation == null)
            return false;

        if (!CanManageNonBuildableRanch(profile, out var remoteLoc, out int totalGold, out int animalCount) || remoteLoc == null)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string oldLocLabel = GrownChildFamilyStatusService.LocalizeLocationName(remoteLoc.NameOrUniqueName, profile);
        string newLocLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            oldLocation = oldLocLabel,
            location = newLocLabel,
            animals = animalCount.ToString("N0"),
            gold = totalGold.ToString("N0")
        };

        string question = I18n.Get("grown_child.ranch.non_buildable.question", tokens);
        // v9.1.1 (Q09): when the sale cannot run right now (Coop / Barn under construction or a player inside), the
        // option is shown with its reason and does nothing, instead of failing after the player picks it.
        bool canLiquidateNow = CanSafelyLiquidateRemoteRanchBuildings(profile, out _, out var estateToSell, out string liquidateBlockKey, out _);
        string liquidateLabel = I18n.Get("grown_child.ranch.non_buildable.opt_liquidate", tokens);
        // v9.1.1 (Q03): the sale also includes the remote Shed / Fish Pond / Shipping Bin; say so up front
        if (canLiquidateNow && estateToSell.Count > 0)
        {
            int estateValue = 0;
            for (int i = 0; i < estateToSell.Count; i++)
                estateValue += GrownChildEstateBuilderService.GetFairEstateLiquidationGold(estateToSell[i].Building, profile.ChildNpcId);
            liquidateLabel = I18n.Get("grown_child.ranch.non_buildable.opt_liquidate_with_estate", new
            {
                option = liquidateLabel,
                count = estateToSell.Count.ToString("N0"),
                gold = estateValue.ToString("N0")
            });
        }
        if (!canLiquidateNow && !string.IsNullOrWhiteSpace(liquidateBlockKey))
        {
            liquidateLabel = I18n.Get("grown_child.ranch.non_buildable.opt_liquidate_blocked", new
            {
                option = liquidateLabel,
                reason = I18n.Get(liquidateBlockKey, new { childName = profile.DisplayName })
            });
        }
        var responses = new[]
        {
            new Response(canLiquidateNow ? "liquidate" : "liquidate_blocked", liquidateLabel),
            new Response("artisan_workshop", I18n.Get("grown_child.ranch.non_buildable.opt_artisan", tokens)),
            new Response("later", I18n.Get("grown_child.ranch.non_buildable.opt_later"))
        };

        string childId = profile.ChildNpcId;
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
        {
            if (string.IsNullOrWhiteSpace(answer) || string.Equals(answer, "later", StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(answer, "liquidate_blocked", StringComparison.OrdinalIgnoreCase))
            {
                Game1.playSound("cancel");
                if (!string.IsNullOrWhiteSpace(liquidateBlockKey))
                    Game1.addHUDMessage(new HudNotice(I18n.Get(liquidateBlockKey, new { childName = profile.DisplayName }), HUDMessage.error_type));
                return;
            }

            if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var liveProf) || liveProf == null)
                return;

            if (string.Equals(answer, "liquidate", StringComparison.OrdinalIgnoreCase))
            {
                bool ok = ApplyNonBuildableRanchStrategy(liveProf, "liquidated", owner, showLocalFeedback: true);
                // QA Fix B (Q14): on a Farmhand "ok" only means "request sent"; the Host asks for the career prompt
                // (FollowUpSwitchFarmerPrompt) after the liquidation really succeeded, so it is never shown in vain here.
                if (ok && Context.IsMainPlayer)
                {
                    GrownChildMenuLauncher.Enqueue(
                        tag: $"RanchPostLiquidateCareer:{childId}",
                        owner: owner,
                        openAction: () =>
                        {
                            if (GrownChildRegistryService.Instance.TryGetProfile(childId, out var refreshed) && refreshed != null)
                                TryPromptSwitchToFarmerAfterLiquidation(refreshed, owner);
                        },
                        fromQuestionDialogue: true);
                }
            }
            else if (string.Equals(answer, "artisan_workshop", StringComparison.OrdinalIgnoreCase))
            {
                ApplyNonBuildableRanchStrategy(liveProf, "artisan_workshop", owner, showLocalFeedback: true);
            }
        });

        return true;
    }

    /// <summary>QA Fix B (Q14) Follow-up id the Host sends to a Farmhand after a confirmed ranch liquidation.</summary>
    public const string FollowUpSwitchFarmerPrompt = "ranch_switch_farmer_prompt";

    /// <summary>QA Fix B (Q14) Farmhand side: shows the "switch to Farmer?" prompt only after the Host confirmed the sale.</summary>
    public void EnqueueSwitchToFarmerPromptAfterHostLiquidation(string childNpcId)
    {
        if (!Context.IsWorldReady || Context.IsMainPlayer || Game1.player == null || string.IsNullOrWhiteSpace(childNpcId))
            return;
        var owner = Game1.player;
        GrownChildMenuLauncher.Enqueue(
            tag: $"RanchPostLiquidateCareer:{childNpcId}",
            owner: owner,
            openAction: () =>
            {
                if (GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var refreshed) && refreshed != null
                    && refreshed.OwnerFarmerId == owner.UniqueMultiplayerID)
                    TryPromptSwitchToFarmerAfterLiquidation(refreshed, owner, hostConfirmed: true);
            },
            fromQuestionDialogue: false);
    }

    private void TryPromptSwitchToFarmerAfterLiquidation(GrownChildProfile profile, Farmer owner, bool hostConfirmed = false)
    {
        if (!Context.IsWorldReady || profile == null || owner == null || Game1.currentLocation == null)
            return;
        if (!profile.IsRancher)
            return;
        // QA Fix B (Q14): never ask before the liquidation really happened (Host state, or Host-confirmed on a Farmhand)
        if (!profile.IsLiquidatedRancher && !hostConfirmed)
            return;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string newLocLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);
        var tokens = new
        {
            childName = profile.DisplayName,
            location = newLocLabel
        };

        string question = I18n.Get("grown_child.ranch.non_buildable.switch_farmer_question", tokens);
        var responses = new[]
        {
            new Response("switch_farmer", I18n.Get("grown_child.ranch.non_buildable.opt_switch_farmer")),
            new Response("keep_career", I18n.Get("grown_child.ranch.non_buildable.opt_keep_career"))
        };

        string childId = profile.ChildNpcId;
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
        {
            if (!string.Equals(answer, "switch_farmer", StringComparison.OrdinalIgnoreCase))
                return;
            if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var liveProf) || liveProf == null)
                return;
            ApplyNonBuildableRanchStrategy(liveProf, "switch_to_farmer", owner, showLocalFeedback: true);
        });
    }

    public bool ApplyNonBuildableRanchStrategy(
        GrownChildProfile? profile,
        string strategy,
        Farmer? actingFarmer,
        bool showLocalFeedback)
    {
        if (!Context.IsWorldReady || profile == null || string.IsNullOrWhiteSpace(strategy))
            return false;

        string clean = strategy.Trim().ToLowerInvariant();
        if (clean is not ("liquidated" or "artisan_workshop" or "switch_to_farmer"))
            return false;

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            if (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                return false;

            if (clean == "liquidated")
            {
                if (!CanSafelyLiquidateRemoteRanchBuildings(profile, out _, out string blockReasonKey))
                {
                    if (showLocalFeedback && !string.IsNullOrWhiteSpace(blockReasonKey))
                    {
                        Game1.playSound("cancel");
                        Game1.addHUDMessage(new HudNotice(I18n.Get(blockReasonKey, new { childName = profile.DisplayName }), HUDMessage.error_type));
                    }
                    return false;
                }
            }

            ModEntry.MultiplayerSync?.SendChildRanchStrategyRequest(profile.ChildNpcId, clean);
            if (showLocalFeedback)
            {
                Game1.playSound("smallSelect");
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.ranch.non_buildable.hud_sent", new { childName = profile.DisplayName }),
                    HUDMessage.newQuest_type));
            }
            return true;
        }

        return ApplyNonBuildableRanchStrategyOnHost(profile, clean, actingFarmer, showLocalFeedback);
    }

    internal bool ApplyNonBuildableRanchStrategyOnHost(
        GrownChildProfile profile,
        string strategy,
        Farmer? actingFarmer,
        bool showLocalFeedback,
        long notifyFarmerId = 0)
    {
        // QA Fix B (Q14): a remote Farmhand owner gets the real Host outcome (success or error), never silence
        bool notifyRemote = !showLocalFeedback && notifyFarmerId != 0
            && Game1.player != null && notifyFarmerId != Game1.player.UniqueMultiplayerID;
        void NotifyRemote(string text, bool isError, int hudType, string followUp = "")
        {
            if (notifyRemote)
                ModEntry.MultiplayerSync?.SendPrivateNotice(notifyFarmerId, text, isError, hudType, followUp, profile?.ChildNpcId ?? string.Empty);
        }

        if (!Context.IsMainPlayer || profile == null || !profile.IsIndependent)
        {
            if (profile != null)
                NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.request_failed", new { childName = profile.DisplayName }), true, HUDMessage.error_type);
            return false;
        }

        string clean = (strategy ?? string.Empty).Trim().ToLowerInvariant();
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string newLocLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);

        if (clean == "artisan_workshop")
        {
            if (!CanManageNonBuildableRanch(profile, out var remoteLoc, out _, out _) || remoteLoc == null)
            {
                NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.request_failed", new { childName = profile.DisplayName }), true, HUDMessage.error_type);
                return false;
            }

            profile.NonBuildableRanchStrategy = "artisan_workshop";
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile);

            if (showLocalFeedback)
            {
                string oldLocLabel = GrownChildFamilyStatusService.LocalizeLocationName(remoteLoc.NameOrUniqueName, profile);
                Game1.playSound("dwop");
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.ranch.non_buildable.hud_artisan", new
                    {
                        childName = profile.DisplayName,
                        oldLocation = oldLocLabel,
                        location = newLocLabel
                    }),
                    HUDMessage.achievement_type));
            }
            NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.hud_artisan", new
            {
                childName = profile.DisplayName,
                oldLocation = GrownChildFamilyStatusService.LocalizeLocationName(remoteLoc.NameOrUniqueName, profile),
                location = newLocLabel
            }), false, HUDMessage.achievement_type);
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] '{profile.DisplayName}' set non-buildable strategy to 'artisan_workshop' (ranch kept on '{remoteLoc.NameOrUniqueName}').", LogLevel.Info);
            return true;
        }

        if (clean == "liquidated")
        {
            if (!TryLiquidateRemoteRanchBuildings(profile, actingFarmer, out int creditedGold, out int soldAnimals, out int evacuatedItems, out string? errorKey,
                    out int soldEstateBuildings, out int estateGold, out int skippedEstateBuildings))
            {
                if (showLocalFeedback && !string.IsNullOrWhiteSpace(errorKey))
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(I18n.Get(errorKey, new { childName = profile.DisplayName }), HUDMessage.error_type));
                }
                NotifyRemote(I18n.Get(string.IsNullOrWhiteSpace(errorKey) ? "grown_child.ranch.non_buildable.request_failed" : errorKey,
                    new { childName = profile.DisplayName }), true, HUDMessage.error_type);
                return false;
            }

            if (showLocalFeedback)
            {
                Game1.playSound("purchase");
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.ranch.non_buildable.hud_liquidated", new
                    {
                        childName = profile.DisplayName,
                        gold = creditedGold.ToString("N0"),
                        animals = soldAnimals.ToString("N0"),
                        location = newLocLabel
                    }),
                    HUDMessage.achievement_type));
                if (evacuatedItems > 0)
                {
                    Game1.addHUDMessage(new HudNotice(
                        I18n.Get("grown_child.ranch.non_buildable.hud_items_saved", new { count = evacuatedItems.ToString("N0") }),
                        HUDMessage.newQuest_type));
                }
            }
            // v9.1.1 (Q03) Honest report of the remote Shed / Fish Pond / Shipping Bin sold in the same liquidation
            if (soldEstateBuildings > 0)
            {
                string estateMsg = I18n.Get("grown_child.ranch.non_buildable.hud_estate_sold", new
                {
                    childName = profile.DisplayName,
                    count = soldEstateBuildings.ToString("N0"),
                    gold = estateGold.ToString("N0")
                });
                if (showLocalFeedback)
                    Game1.addHUDMessage(new HudNotice(estateMsg, HUDMessage.newQuest_type));
                else if (actingFarmer != null && Game1.player != null && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, estateMsg, isError: false, hudType: HUDMessage.newQuest_type);
            }
            // QA Fix B: honest notice for the remote Shed / Pond / Bin left in place because they were busy or unfinished
            if (skippedEstateBuildings > 0)
            {
                string skippedMsg = I18n.Get("grown_child.ranch.non_buildable.hud_estate_skipped", new
                {
                    childName = profile.DisplayName,
                    count = skippedEstateBuildings.ToString("N0")
                });
                if (showLocalFeedback)
                    Game1.addHUDMessage(new HudNotice(skippedMsg, HUDMessage.newQuest_type));
                else if (actingFarmer != null && Game1.player != null && actingFarmer.UniqueMultiplayerID != Game1.player.UniqueMultiplayerID)
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, skippedMsg, isError: false, hudType: HUDMessage.newQuest_type);
            }
            // QA Fix B (Q14): the Farmhand owner learns the real result, and only now gets the "switch to Farmer?" prompt
            if (evacuatedItems > 0)
                NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.hud_items_saved", new { count = evacuatedItems.ToString("N0") }), false, HUDMessage.newQuest_type);
            NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.hud_liquidated", new
            {
                childName = profile.DisplayName,
                gold = creditedGold.ToString("N0"),
                animals = soldAnimals.ToString("N0"),
                location = newLocLabel
            }), false, HUDMessage.achievement_type, profile.IsRancher ? FollowUpSwitchFarmerPrompt : string.Empty);
            return true;
        }

        if (clean == "switch_to_farmer")
        {
            if (!profile.IsRancher || !string.Equals(profile.NonBuildableRanchStrategy, "liquidated", StringComparison.OrdinalIgnoreCase))
            {
                NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.request_failed", new { childName = profile.DisplayName }), true, HUDMessage.error_type);
                return false;
            }

            profile.CareerPath = "Farmer";
            profile.FarmZonePrompted = true;
            profile.PendingMarnieAnimalPurchaseKind = string.Empty;
            profile.PendingRanchPlacementReviewKind = string.Empty;
            GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
            GrownChildTerritoryWorkDirector.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
            GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile);

            if (showLocalFeedback)
            {
                Game1.playSound("reward");
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.ranch.non_buildable.hud_switched_farmer", new
                    {
                        childName = profile.DisplayName,
                        location = newLocLabel
                    }),
                    HUDMessage.achievement_type));
            }
            NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.hud_switched_farmer", new
            {
                childName = profile.DisplayName,
                location = newLocLabel
            }), false, HUDMessage.achievement_type);
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] '{profile.DisplayName}' switched career Rancher -> Farmer after ranch liquidation.", LogLevel.Info);
            return true;
        }

        NotifyRemote(I18n.Get("grown_child.ranch.non_buildable.request_failed", new { childName = profile.DisplayName }), true, HUDMessage.error_type);
        return false;
    }

    private static bool CanSafelyLiquidateRemoteRanchBuildings(
        GrownChildProfile profile,
        out List<(string Kind, GameLocation Loc, Building Building)> targets,
        out string blockReasonKey)
        => CanSafelyLiquidateRemoteRanchBuildings(profile, out targets, out _, out blockReasonKey, out _);

    /// <summary>
    /// v9.1.1 (Q03) Every remote owned Coop / Barn (not only the assigned pair) plus the child's remote non-animal
    /// estate buildings (Shed / Big Shed, Fish Pond, Shipping Bin), which are sold in the same liquidation.
    /// A Coop / Barn under construction / upgrade or with a farmer inside blocks the whole sale. A busy or unfinished
    /// estate building (QA Fix B) is only skipped and left in place, so it never blocks selling the ready ones.
    /// </summary>
    private static bool CanSafelyLiquidateRemoteRanchBuildings(
        GrownChildProfile profile,
        out List<(string Kind, GameLocation Loc, Building Building)> targets,
        out List<(GameLocation Loc, Building Building)> estateTargets,
        out string blockReasonKey,
        out int skippedEstate)
    {
        targets = new List<(string, GameLocation, Building)>(2);
        estateTargets = new List<(GameLocation, Building)>(0);
        blockReasonKey = string.Empty;
        skippedEstate = 0;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || terrLoc.IsBuildableLocation())
            return false;

        string childNpcId = profile.ChildNpcId;
        string? BlockReason(Building b, bool isEstate = false)
        {
            if (b.daysOfConstructionLeft.Value > 0 || b.daysUntilUpgrade.Value > 0)
                return isEstate
                    ? "grown_child.ranch.non_buildable.estate_under_construction_error"
                    : "grown_child.ranch.non_buildable.under_construction_error";
            var indoors = b.GetIndoors();
            if (indoors != null && indoors.farmers.Any())
                return isEstate
                    ? "grown_child.ranch.non_buildable.estate_occupied_error"
                    : "grown_child.ranch.non_buildable.occupied_error";
            // v9.3.10 (A3b): the liquidation never sells a player's animal. While any animal that is not the child's
            // lives in (or belongs to) this building, the whole sale is blocked (reuses the generic request_failed text).
            if (!isEstate && indoors is AnimalHouse ah && HasNonChildAnimals(ah, b.GetParentLocation(), childNpcId, out int foreignCount))
            {
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][Ranch] Liquidation of '{profile.DisplayName}' blocked: {foreignCount} animal(s) in '{ah.NameOrUniqueName}' do not belong to the child.",
                    LogLevel.Info);
                return "grown_child.ranch.non_buildable.request_failed";
            }
            return null;
        }

        var allRanch = CollectAllOwnedRanchBuildings(profile);
        for (int k = 0; k < allRanch.Count; k++)
        {
            var (kind, bLoc, bldg) = allRanch[k];
            if (IsBuildingInCurrentTerritory(profile, bLoc))
                continue;
            string? reason = BlockReason(bldg);
            if (reason != null)
            {
                blockReasonKey = reason;
                return false;
            }
            targets.Add((kind, bLoc, bldg));
        }

        if (targets.Count == 0)
            return false;

        var remoteEstate = GrownChildEstateBuilderService.CollectRemoteEstateBuildings(profile);
        for (int i = 0; i < remoteEstate.Count; i++)
        {
            if (BlockReason(remoteEstate[i].Building, isEstate: true) != null)
            {
                skippedEstate++;
                continue;
            }
            estateTargets.Add(remoteEstate[i]);
        }

        return true;
    }

    /// <summary>v9.3.10 (A3b): counts animals of <paramref name="ah"/> (inside, outside or registered as living there) that are not the child's.</summary>
    private static bool HasNonChildAnimals(AnimalHouse ah, GameLocation? parentLoc, string childNpcId, out int foreignCount)
    {
        foreignCount = 0;
        var seen = new HashSet<long>();
        if (ah.animals != null)
        {
            foreach (var kv in ah.animals.Pairs)
            {
                if (seen.Add(kv.Key) && kv.Value != null && !IsOwnedChildAnimal(kv.Value, childNpcId))
                    foreignCount++;
            }
        }
        if (ah.animalsThatLiveHere != null)
        {
            for (int i = 0; i < ah.animalsThatLiveHere.Count; i++)
            {
                long aid = ah.animalsThatLiveHere[i];
                if (!seen.Add(aid))
                    continue;
                FarmAnimal? outside = null;
                if (parentLoc?.animals != null)
                    parentLoc.animals.TryGetValue(aid, out outside);
                outside ??= Utility.getAnimal(aid);
                // An unresolvable id is not counted: there is no live animal to protect.
                if (outside != null && !IsOwnedChildAnimal(outside, childNpcId))
                    foreignCount++;
            }
        }
        return foreignCount > 0;
    }

    private bool TryLiquidateRemoteRanchBuildings(
        GrownChildProfile profile,
        Farmer? actingFarmer,
        out int creditedGold,
        out int soldAnimals,
        out int evacuatedItems,
        out string? errorKey,
        out int soldEstateBuildings,
        out int estateGold,
        out int skippedEstateBuildings)
    {
        creditedGold = 0;
        soldAnimals = 0;
        evacuatedItems = 0;
        errorKey = null;
        soldEstateBuildings = 0;
        estateGold = 0;
        skippedEstateBuildings = 0;

        if (!CanSafelyLiquidateRemoteRanchBuildings(profile, out var targets, out var estateTargets, out string blockKey, out int skippedEstate))
        {
            errorKey = string.IsNullOrWhiteSpace(blockKey) ? null : blockKey;
            return false;
        }
        skippedEstateBuildings = skippedEstate;
        if (skippedEstate > 0)
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Liquidation of '{profile.DisplayName}': {skippedEstate} remote estate building(s) skipped (under construction or occupied) and left in place.", LogLevel.Info);

        var owner = actingFarmer ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer;
        int totalGold = 0;
        int totalAnimals = 0;
        int totalEvacuated = 0;

        for (int i = 0; i < targets.Count; i++)
        {
            var (kind, originLoc, bldg) = targets[i];
            bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
            int tier = GetBuildingTier(bldg, isBarn);
            totalGold += GetFairBuildingLiquidationGold(isBarn, tier);

            int oldX = bldg.tileX.Value;
            int oldY = bldg.tileY.Value;
            int footW = Math.Max(1, bldg.tilesWide.Value);
            int footH = Math.Max(1, bldg.tilesHigh.Value);
            Point anchor = new(oldX + footW / 2, oldY + footH + 1);

            var indoors = bldg.GetIndoors();
            if (indoors != null)
            {
                // 1. Evacuate EVERY player-owned object / chest / machine / furniture so 0 player items are ever lost
                totalEvacuated += EvacuatePlayerItemsFromRanchInterior(indoors, originLoc, anchor, profile.ChildNpcId, owner);

                // 2. Remove all live animals belonging to this building (indoors + outdoors) and value each
                if (indoors is AnimalHouse ah)
                {
                    var animalIds = new HashSet<long>();
                    if (ah.animals != null)
                    {
                        foreach (long aid in ah.animals.Keys)
                            animalIds.Add(aid);
                    }
                    if (ah.animalsThatLiveHere != null)
                    {
                        for (int a = 0; a < ah.animalsThatLiveHere.Count; a++)
                            animalIds.Add(ah.animalsThatLiveHere[a]);
                    }

                    foreach (long aid in animalIds)
                    {
                        FarmAnimal? animal = null;
                        if (ah.animals != null && ah.animals.TryGetValue(aid, out var inA))
                        {
                            animal = inA;
                            ah.animals.Remove(aid);
                        }
                        if (originLoc.animals != null && originLoc.animals.TryGetValue(aid, out var outA))
                        {
                            animal ??= outA;
                            originLoc.animals.Remove(aid);
                        }
                        ah.animalsThatLiveHere?.Remove(aid);

                        if (animal != null)
                        {
                            totalGold += GetAnimalLiquidationGold(animal);
                            totalAnimals++;
                        }
                    }
                }
            }

            // 3. Remove building from origin map and invalidate walkability
            GrownChildEstateBuilderService.ExpectInternalBuildingRemoval(bldg); // v9.3.10 (A3c)
            originLoc.buildings.Remove(bldg);
            for (int x = oldX - 1; x <= oldX + footW; x++)
                for (int y = oldY - 1; y <= oldY + footH + 1; y++)
                    NpcActionExecutor.InvalidateWalkabilityTile(originLoc, new Point(x, y));

            if (isBarn)
            {
                profile.AssignedBarnIndoorsName = string.Empty;
                profile.AssignedBarnTileX = -1;
                profile.AssignedBarnTileY = -1;
                profile.BarnTier = 0;
                profile.BarnRequested = false;
            }
            else
            {
                profile.AssignedCoopIndoorsName = string.Empty;
                profile.AssignedCoopTileX = -1;
                profile.AssignedCoopTileY = -1;
                profile.CoopTier = 0;
                profile.CoopRequested = false;
            }
        }

        // v9.1.1 (Q03) Remote non-animal estate buildings (Shed / Big Shed, Fish Pond, Shipping Bin): player items are
        // evacuated first, then the building, the pond fish and the child's own machines are refunded at fair value.
        int estateCount = 0;
        int estateRefund = 0;
        for (int i = 0; i < estateTargets.Count; i++)
        {
            var (eLoc, eBldg) = estateTargets[i];
            if (eLoc?.buildings == null || !eLoc.buildings.Contains(eBldg))
                continue;
            int ex0 = eBldg.tileX.Value;
            int ey0 = eBldg.tileY.Value;
            int eW = Math.Max(1, eBldg.tilesWide.Value);
            int eH = Math.Max(1, eBldg.tilesHigh.Value);
            var eIndoors = eBldg.GetIndoors();
            if (eIndoors != null)
                totalEvacuated += EvacuatePlayerItemsFromRanchInterior(eIndoors, eLoc, new Point(ex0 + eW / 2, ey0 + eH + 1), profile.ChildNpcId, owner);

            int refund = GrownChildEstateBuilderService.GetFairEstateLiquidationGold(eBldg, profile.ChildNpcId);
            GrownChildEstateBuilderService.ExpectInternalBuildingRemoval(eBldg); // v9.3.10 (A3c)
            eLoc.buildings.Remove(eBldg);
            for (int x = ex0 - 1; x <= ex0 + eW; x++)
                for (int y = ey0 - 1; y <= ey0 + eH + 1; y++)
                    NpcActionExecutor.InvalidateWalkabilityTile(eLoc, new Point(x, y));
            estateRefund += refund;
            estateCount++;
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Liquidated '{profile.DisplayName}''s remote {eBldg.buildingType.Value} on '{eLoc.NameOrUniqueName}' ({ex0},{ey0}) for +{refund}g.", LogLevel.Info);
        }
        if (estateCount > 0)
        {
            totalGold += estateRefund;
            GrownChildBuildingCatalogService.Instance.InvalidateBuildingsCache();
        }
        soldEstateBuildings = estateCount;
        estateGold = estateRefund;

        profile.PendingMarnieAnimalPurchaseKind = string.Empty;
        profile.PendingRanchPlacementReviewKind = string.Empty;
        if (profile.PendingRobinErrandKind is "Coop" or "Barn" or "BigCoop" or "DeluxeCoop" or "BigBarn" or "DeluxeBarn")
            profile.PendingRobinErrandKind = string.Empty;

        profile.NonBuildableRanchStrategy = "liquidated";
        // v9.1.1 (Q10): animals sold by the mod's own liquidation are never mistaken for player sales
        profile.TrackedOwnedAnimalIds?.Clear();
        profile.SavingsGold += totalGold;
        // v9.3.11 (N2): a liquidation refund is not career income (TotalGoldEarned untouched)
        GrownChildEconomyService.Instance.RecordLedgerTransaction(
            profile,
            totalGold,
            "ranch_liquidated",
            I18n.Get("grown_child.ledger.kind.ranch_liquidated"),
            notifyParentIfSale: false);

        ClearActiveOrderForChild(profile.ChildNpcId);
        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        ReconcileRanchBuildingsOnFarm();
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
        GrownChildBranchSignService.Instance.EnsureOrRefreshSignForChild(profile);

        creditedGold = totalGold;
        soldAnimals = totalAnimals;
        evacuatedItems = totalEvacuated;

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Ranch] Liquidated remote ranch of '{profile.DisplayName}': buildings={targets.Count}, estateBuildings={estateCount} (+{estateRefund}g), animals={totalAnimals}, creditedGold=+{totalGold}g, evacuatedPlayerItems={totalEvacuated}.",
            LogLevel.Info);
        return true;
    }

    private static int EvacuatePlayerItemsFromRanchInterior(
        GameLocation indoors,
        GameLocation originLoc,
        Point anchor,
        string childNpcId,
        Farmer? owner)
    {
        int rescued = 0;
        // QA Fix B (Q15): the team is shared by every farmer, so items are never lost when the owner is offline / null
        FarmerTeam? team = owner?.team ?? Game1.player?.team ?? Game1.MasterPlayer?.team;

        if (indoors.objects != null && indoors.objects.Length > 0)
        {
            var objList = indoors.objects.Pairs.ToList();
            for (int i = 0; i < objList.Count; i++)
            {
                var tile = objList[i].Key;
                var obj = objList[i].Value;
                if (obj == null)
                    continue;

                // Skip decorative trough hay, native indestructible building IndoorItems (Hay Hopper (BC)99, Incubator (BC)101, Fragility == 2),
                // or child-owned machines; preserve every player-placed machine/chest/item
                if (string.Equals(obj.ItemId, "178", StringComparison.OrdinalIgnoreCase) && !obj.bigCraftable.Value)
                    continue;
                // Fragility == 2 marks indestructible built-in building fixtures (Hay Hopper, Incubator, etc.)
                if (obj.Fragility == 2)
                    continue;
                if (obj.bigCraftable.Value && (string.Equals(obj.ItemId, "99", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(obj.ItemId, "101", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(obj.QualifiedItemId, "(BC)99", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(obj.QualifiedItemId, "(BC)101", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (GrownChildTerritoryHelper.IsChildOwnedMachine(obj, childNpcId))
                    continue;

                indoors.objects.Remove(tile);
                if (TryFindEvacuationTile(originLoc, anchor, childNpcId, out Vector2 dropTile))
                {
                    // Placed whole (chest contents, Auto-Grabber storage and in-progress machine output stay inside)
                    obj.TileLocation = dropTile;
                    originLoc.objects[dropTile] = obj;
                    NpcActionExecutor.InvalidateWalkabilityTile(originLoc, dropTile.ToPoint());
                }
                else
                {
                    ReturnObjectToLostAndFound(obj, team);
                }
                rescued++;
            }
        }

        if (indoors.furniture != null && indoors.furniture.Count > 0)
        {
            var furnList = indoors.furniture.ToList();
            for (int i = 0; i < furnList.Count; i++)
            {
                var furn = furnList[i];
                if (furn == null)
                    continue;
                indoors.furniture.Remove(furn);
                // QA Fix B (Q15): an item on top of a table / shelf and the contents of storage furniture (dressers)
                // are returned as separate items so nothing rides along invisibly inside the furniture item.
                if (furn.heldObject.Value is StardewValley.Object onTop)
                {
                    furn.heldObject.Value = null;
                    AddToLostAndFound(team, onTop);
                }
                if (furn is StardewValley.Objects.StorageFurniture storage && storage.heldItems != null && storage.heldItems.Count > 0)
                {
                    var stored = storage.heldItems.Where(it => it != null).ToList();
                    storage.heldItems.Clear();
                    for (int s = 0; s < stored.Count; s++)
                        AddToLostAndFound(team, stored[s]);
                }
                AddToLostAndFound(team, furn);
                rescued++;
            }
        }

        // QA Fix B (Q15): player flooring / paths laid inside the building are refunded as their floor item
        if (indoors.terrainFeatures != null && indoors.terrainFeatures.Length > 0)
        {
            var floorTiles = indoors.terrainFeatures.Pairs
                .Where(kv => kv.Value is StardewValley.TerrainFeatures.Flooring)
                .Select(kv => kv.Key)
                .ToList();
            for (int i = 0; i < floorTiles.Count; i++)
            {
                if (indoors.terrainFeatures[floorTiles[i]] is not StardewValley.TerrainFeatures.Flooring floor)
                    continue;
                string? floorItemId = null;
                try { floorItemId = floor.GetData()?.ItemId; }
                catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Flooring data unavailable during evacuation: {ex.Message}", LogLevel.Trace); }
                indoors.terrainFeatures.Remove(floorTiles[i]);
                var floorItem = string.IsNullOrWhiteSpace(floorItemId) ? null : ItemRegistry.Create(floorItemId, 1, allowNull: true);
                if (floorItem != null)
                {
                    AddToLostAndFound(team, floorItem);
                    rescued++;
                }
            }
        }

        if (rescued > 0 && team != null)
            team.newLostAndFoundItems.Value = true;

        return rescued;
    }

    /// <summary>
    /// QA Fix B (Q15): moves an evacuated object that found no free outdoor tile into the shared Lost and Found.
    /// Chest / Big Chest / Auto-Grabber contents and a machine's in-progress output become separate items first;
    /// a chest bound to a global inventory (Junimo Chest) is returned as-is so the shared inventory is never emptied.
    /// </summary>
    private static void ReturnObjectToLostAndFound(StardewValley.Object obj, FarmerTeam? team)
    {
        if (obj is StardewValley.Objects.Chest chest)
        {
            if (string.IsNullOrWhiteSpace(chest.GlobalInventoryId) && chest.SpecialChestType != StardewValley.Objects.Chest.SpecialChestTypes.JunimoChest)
            {
                var items = chest.Items.Where(it => it != null).ToList();
                chest.Items.Clear();
                for (int i = 0; i < items.Count; i++)
                    AddToLostAndFound(team, items[i]);
            }
        }
        else if (obj.heldObject.Value is StardewValley.Objects.Chest innerChest)
        {
            var items = innerChest.Items.Where(it => it != null).ToList();
            innerChest.Items.Clear();
            for (int i = 0; i < items.Count; i++)
                AddToLostAndFound(team, items[i]);
        }
        else if (obj.heldObject.Value is StardewValley.Object output)
        {
            if (obj.readyForHarvest.Value || obj.MinutesUntilReady <= 0)
            {
                // Finished machine output (Cheese, Mayonnaise, Cloth...) is handed over instead of vanishing
                obj.heldObject.Value = null;
                obj.MinutesUntilReady = 0;
                obj.readyForHarvest.Value = false;
                AddToLostAndFound(team, output);
            }
            else
            {
                // v9.3.5 Never instant-finish an in-progress machine (MinutesUntilReady > 0): return its raw input item if tracked
                // and clear the unfinished held product cleanly so no free early artisan goods are created.
                Item? rawInput = obj.lastInputItem.Value;
                obj.lastInputItem.Value = null;
                obj.heldObject.Value = null;
                obj.readyForHarvest.Value = false;
                if (rawInput != null)
                    AddToLostAndFound(team, rawInput);
            }
        }
        AddToLostAndFound(team, obj);
    }

    /// <summary>
    /// v9.3.10 (C2c / A3d): host-only shared return path for a player item that would otherwise vanish with a removed
    /// piece of furniture or building (item on a table, storage furniture contents). Uses the shared Lost and Found.
    /// </summary>
    internal static void ReturnItemToSharedLostAndFound(Item? item)
    {
        if (item == null)
            return;
        FarmerTeam? team = Game1.player?.team ?? Game1.MasterPlayer?.team;
        AddToLostAndFound(team, item);
        if (team != null)
            team.newLostAndFoundItems.Value = true;
    }

    private static void AddToLostAndFound(FarmerTeam? team, Item? item)
    {
        if (item == null)
            return;
        if (team == null)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] No farmer team available to receive '{item.Name}' during evacuation.", LogLevel.Warn);
            return;
        }
        team.returnedDonations.Add(item);
    }

    private static bool TryFindEvacuationTile(GameLocation loc, Point anchor, string? childNpcId, out Vector2 tile)
    {
        tile = Vector2.Zero;
        if (loc == null)
            return false;

        GrownChildProfile? ownerProfile = !string.IsNullOrWhiteSpace(childNpcId)
            && GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var resolvedProfile)
            ? resolvedProfile
            : null;
        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 80;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 65;

        for (int r = 0; r <= 12; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;

                    int tx = anchor.X + dx;
                    int ty = anchor.Y + dy;
                    if (tx < 2 || ty < 2 || tx >= mapW - 2 || ty >= mapH - 2)
                        continue;

                    if (GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, tx, ty))
                        continue;
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, ownerProfile, tx, ty))
                        continue;
                    if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(loc.NameOrUniqueName, new Rectangle(tx, ty, 1, 1), childNpcId ?? string.Empty, out _))
                        continue;

                    Vector2 candidate = new(tx, ty);
                    if (loc.objects.ContainsKey(candidate) || loc.terrainFeatures.ContainsKey(candidate))
                        continue;
                    if (loc.getBuildingAt(candidate) != null || loc.isWaterTile(tx, ty))
                        continue;
                    if (!loc.CanItemBePlacedHere(candidate, itemIsPassable: false, CollisionMask.All, CollisionMask.None))
                        continue;

                    tile = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    public static int GetBuildingTier(Building? b, bool isBarn)
    {
        if (b == null)
            return 0;

        string bType = b.buildingType.Value ?? string.Empty;
        if (isBarn)
        {
            if (bType.Equals("Deluxe Barn", StringComparison.OrdinalIgnoreCase)) return 3;
            if (bType.Equals("Big Barn", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }
        else
        {
            if (bType.Equals("Deluxe Coop", StringComparison.OrdinalIgnoreCase)) return 3;
            if (bType.Equals("Big Coop", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }
    }

    public static void GetRanchFootprint(string kind, out int footW, out int footH, out Point humanDoor, out Point animalDoor)
    {
        bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
        string buildingId = isBarn ? "Barn" : "Coop";

        // Vanilla Stardew Valley 1.6 defaults: Coop = 6x3, Barn = 7x4
        footW = isBarn ? 7 : 6;
        footH = isBarn ? 4 : 3;
        humanDoor = isBarn ? new Point(2, 3) : new Point(1, 2);
        animalDoor = isBarn ? new Point(4, 3) : new Point(2, 2);

        try
        {
            if (Game1.buildingData != null && Game1.buildingData.TryGetValue(buildingId, out var data) && data != null)
            {
                if (data.Size.X > 0 && data.Size.Y > 0)
                {
                    footW = data.Size.X;
                    footH = data.Size.Y;
                }
                if (data.HumanDoor.X >= 0 && data.HumanDoor.Y >= 0)
                {
                    humanDoor = data.HumanDoor;
                }
                if (data.AnimalDoor.Width > 0 && data.AnimalDoor.Height > 0)
                {
                    animalDoor = new Point(data.AnimalDoor.X, data.AnimalDoor.Y);
                }
            }
        }
        catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
    }

    public static bool TryGetNextRanchUpgrade(
        GrownChildProfile? profile,
        out string upgradeKind,
        out string targetBuildingType,
        out int costGold,
        out string newAnimalsKey)
    {
        upgradeKind = string.Empty;
        targetBuildingType = string.Empty;
        costGold = 0;
        newAnimalsKey = string.Empty;

        if (profile == null || !profile.IsIndependent || !profile.IsRancher)
            return false;

        TryResolveOwnedRanchBuildingForUpgrade(profile, "Coop", out _, out var coop);
        TryResolveOwnedRanchBuildingForUpgrade(profile, "Barn", out _, out var barn);
        int coopTier = coop != null ? GetBuildingTier(coop, isBarn: false) : 0;
        int barnTier = barn != null ? GetBuildingTier(barn, isBarn: true) : 0;

        bool coopReady = coop != null && coop.daysOfConstructionLeft.Value <= 0 && coop.daysUntilUpgrade.Value <= 0 && string.IsNullOrWhiteSpace(coop.upgradeName.Value);
        bool barnReady = barn != null && barn.daysOfConstructionLeft.Value <= 0 && barn.daysUntilUpgrade.Value <= 0 && string.IsNullOrWhiteSpace(barn.upgradeName.Value);

        if (coopReady && coopTier == 1)
        {
            upgradeKind = "BigCoop";
            targetBuildingType = "Big Coop";
            costGold = BigCoopCostGold;
            newAnimalsKey = "grown_child.ranch.animals_big_coop";
            return true;
        }
        if (barnReady && barnTier == 1)
        {
            upgradeKind = "BigBarn";
            targetBuildingType = "Big Barn";
            costGold = BigBarnCostGold;
            newAnimalsKey = "grown_child.ranch.animals_big_barn";
            return true;
        }
        if (coopReady && coopTier == 2)
        {
            upgradeKind = "DeluxeCoop";
            targetBuildingType = "Deluxe Coop";
            costGold = DeluxeCoopCostGold;
            newAnimalsKey = "grown_child.ranch.animals_deluxe_coop";
            return true;
        }
        if (barnReady && barnTier == 2)
        {
            upgradeKind = "DeluxeBarn";
            targetBuildingType = "Deluxe Barn";
            costGold = DeluxeBarnCostGold;
            newAnimalsKey = "grown_child.ranch.animals_deluxe_barn";
            return true;
        }

        return false;
    }

    public static bool TryGetUpgradeSpec(
        string? upgradeKind,
        out bool isBarn,
        out string targetBuildingType,
        out int costGold,
        out string detailKey,
        out string newAnimalsKey,
        out int requiredCurrentTier)
    {
        isBarn = false;
        targetBuildingType = string.Empty;
        costGold = 0;
        detailKey = string.Empty;
        newAnimalsKey = string.Empty;
        requiredCurrentTier = 0;

        switch (upgradeKind)
        {
            case "BigCoop":
                isBarn = false;
                targetBuildingType = "Big Coop";
                costGold = BigCoopCostGold;
                detailKey = "grown_child.ledger.detail.big_coop";
                newAnimalsKey = "grown_child.ranch.animals_big_coop";
                requiredCurrentTier = 1;
                return true;
            case "DeluxeCoop":
                isBarn = false;
                targetBuildingType = "Deluxe Coop";
                costGold = DeluxeCoopCostGold;
                detailKey = "grown_child.ledger.detail.deluxe_coop";
                newAnimalsKey = "grown_child.ranch.animals_deluxe_coop";
                requiredCurrentTier = 2;
                return true;
            case "BigBarn":
                isBarn = true;
                targetBuildingType = "Big Barn";
                costGold = BigBarnCostGold;
                detailKey = "grown_child.ledger.detail.big_barn";
                newAnimalsKey = "grown_child.ranch.animals_big_barn";
                requiredCurrentTier = 1;
                return true;
            case "DeluxeBarn":
                isBarn = true;
                targetBuildingType = "Deluxe Barn";
                costGold = DeluxeBarnCostGold;
                detailKey = "grown_child.ledger.detail.deluxe_barn";
                newAnimalsKey = "grown_child.ranch.animals_deluxe_barn";
                requiredCurrentTier = 2;
                return true;
            default:
                return false;
        }
    }

    public void ReconcileRanchBuildingsOnFarm()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        if (GrownChildIndependenceService.GetAllBuildableOutdoorLocations().Count == 0)
            return;

        var reg = GrownChildRegistryService.Instance;
        foreach (var profile in reg.GetAllProfiles())
        {
            if (profile == null)
                continue;

            bool changed = false;

            // Reconcile Coop
            var coop = FindOwnedCoop(profile);
            if (coop != null)
            {
                string cIndoors = coop.GetIndoorsName() ?? string.Empty;
                int cTier = GetBuildingTier(coop, isBarn: false);
                if (!string.Equals(profile.AssignedCoopIndoorsName, cIndoors, StringComparison.OrdinalIgnoreCase)
                    || profile.AssignedCoopTileX != coop.tileX.Value
                    || profile.AssignedCoopTileY != coop.tileY.Value
                    || profile.CoopTier != cTier)
                {
                    profile.AssignedCoopIndoorsName = cIndoors;
                    profile.AssignedCoopTileX = coop.tileX.Value;
                    profile.AssignedCoopTileY = coop.tileY.Value;
                    profile.CoopTier = cTier;
                    changed = true;
                }
            }
            else if (!string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName) || profile.CoopTier != 0)
            {
                // v9.0 The child's Coop is gone from every buildable map (a demolition, never a move):
                // remember the player's decision so no Coop request is re-armed until "ranching" is re-authorized.
                // Only in Act 3, where the task toggles give the parent a clear way to re-authorize it (before Act 3
                // the Coop request keeps its own "not now" deferral answer).
                profile.Territory ??= new ChildTerritoryData();
                if (profile.IsExpansionActive && profile.Territory.AddPlayerRemovedEstateKind("Coop"))
                {
                    profile.Territory.NormalizeAndSanitize();
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] '{profile.DisplayName}': Coop removed by the player; automatic Coop requests paused until ranching is re-authorized.", LogLevel.Info);
                }
                profile.AssignedCoopIndoorsName = string.Empty;
                profile.AssignedCoopTileX = -1;
                profile.AssignedCoopTileY = -1;
                profile.CoopTier = 0;
                profile.CoopRequested = false;
                if (string.Equals(profile.PendingRobinErrandKind, "BigCoop", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(profile.PendingRobinErrandKind, "DeluxeCoop", StringComparison.OrdinalIgnoreCase))
                {
                    profile.PendingRobinErrandKind = string.Empty;
                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                }
                changed = true;
            }

            // Reconcile Barn
            var barn = FindOwnedBarn(profile);
            if (barn != null)
            {
                string bIndoors = barn.GetIndoorsName() ?? string.Empty;
                int bTier = GetBuildingTier(barn, isBarn: true);
                if (!string.Equals(profile.AssignedBarnIndoorsName, bIndoors, StringComparison.OrdinalIgnoreCase)
                    || profile.AssignedBarnTileX != barn.tileX.Value
                    || profile.AssignedBarnTileY != barn.tileY.Value
                    || profile.BarnTier != bTier)
                {
                    profile.AssignedBarnIndoorsName = bIndoors;
                    profile.AssignedBarnTileX = barn.tileX.Value;
                    profile.AssignedBarnTileY = barn.tileY.Value;
                    profile.BarnTier = bTier;
                    changed = true;
                }
            }
            else if (!string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName) || profile.BarnTier != 0)
            {
                // v9.3.10 (A3c): same player-intent tombstone as the Coop (Act 3 only, cleared by re-enabling "ranching").
                // The mod's own liquidation clears AssignedBarnIndoorsName first, so it never reaches this branch.
                profile.Territory ??= new ChildTerritoryData();
                if (profile.IsExpansionActive && profile.Territory.AddPlayerRemovedEstateKind("Barn"))
                {
                    profile.Territory.NormalizeAndSanitize();
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] '{profile.DisplayName}': Barn removed by the player; automatic Barn requests paused until ranching is re-authorized.", LogLevel.Info);
                }
                profile.AssignedBarnIndoorsName = string.Empty;
                profile.AssignedBarnTileX = -1;
                profile.AssignedBarnTileY = -1;
                profile.BarnTier = 0;
                profile.BarnRequested = false;
                if (string.Equals(profile.PendingRobinErrandKind, "BigBarn", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(profile.PendingRobinErrandKind, "DeluxeBarn", StringComparison.OrdinalIgnoreCase))
                {
                    profile.PendingRobinErrandKind = string.Empty;
                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                }
                changed = true;
            }

            // Reconcile pending Marnie animal purchase flag & stale ranch upgrade errands against physical buildings
            string desiredPendingMarnie = TryGetPendingMarnieAnimalPurchaseKind(profile, out string affordableMarnieKind)
                ? affordableMarnieKind
                : string.Empty;
            if (!string.Equals(profile.PendingMarnieAnimalPurchaseKind ?? string.Empty, desiredPendingMarnie, StringComparison.OrdinalIgnoreCase))
            {
                profile.PendingMarnieAnimalPurchaseKind = desiredPendingMarnie;
                changed = true;
            }

            if (TryGetUpgradeSpec(profile.PendingRobinErrandKind, out bool pendingIsBarn, out _, out _, out _, out _, out int pendingReqTier))
            {
                if (!TryResolveOwnedRanchBuildingForUpgrade(profile, pendingIsBarn ? "Barn" : "Coop", out _, out var upgTarget)
                    || upgTarget == null
                    || upgTarget.daysOfConstructionLeft.Value > 0
                    || upgTarget.daysUntilUpgrade.Value > 0
                    || GetBuildingTier(upgTarget, pendingIsBarn) != pendingReqTier)
                {
                    profile.PendingRobinErrandKind = string.Empty;
                    GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                    changed = true;
                }
            }

            if (changed)
            {
                GrownChildTerritoryHelper.InvalidateReachabilityCache(profile.EffectiveTerritoryLocationName);
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Step 1 (Coop) & Step 2 (Barn) Permission Requests
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Days before re-asking after the parent picks "save more" on a ranch build request. v9.4.1: the child answers
    /// "I will ask you again in two weeks" in the 11 languages, so it now really waits two weeks (it was 3 or 7 days).
    /// </summary>
    private const int RanchDeferDays = 14;
    /// <summary>v9.4.1 The parent agreed to help but lacks the materials today: the child asks again after these days.</summary>
    private const int HelpLaterDays = 3;
    internal const string HelpLaterDecision = "help_ranch_later";

    /// <summary>
    /// v9.4.1 True while a Rancher still has no Coop on land where one can be built. It is the child's whole trade, so wood,
    /// stone and gold go to it before any optional building of the estate. A Coop the player demolished on purpose does not count.
    /// </summary>
    internal static bool IsPreparingFirstCoop(GrownChildProfile? profile)
    {
        return profile != null && profile.IsIndependent && profile.IsRancher && !profile.IsLiquidatedRancher
            && profile.Territory?.IsEstateKindRemovedByPlayer("Coop") != true
            && GrownChildTerritoryHelper.ResolveTerritoryLocation(profile)?.IsBuildableLocation() == true
            && FindOwnedCoop(profile) == null;
    }

    public static bool IsEligibleForCoopRequest(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || !profile.IsRancher || !profile.ThankYouScenePlayed)
            return false;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || !terrLoc.IsBuildableLocation())
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) || profile.PendingRanchTileX >= 0)
            return false;
        var existingCoop = FindOwnedCoop(profile);
        if (!string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName) || profile.CoopRequested || existingCoop != null)
            return false;
        // v9.0 Player demolished the child's Coop on purpose: never re-arm until "ranching" is re-authorized
        if (profile.Territory?.IsEstateKindRemovedByPlayer("Coop") == true)
            return false;
        if (Game1.Date.TotalDays < profile.RanchDeferredUntilTotalDay)
            return false;

        return true;
    }

    public static bool IsEligibleForBarnRequest(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || !profile.IsRancher)
            return false;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || !terrLoc.IsBuildableLocation())
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind) || profile.PendingRanchTileX >= 0)
            return false;
        if (string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName))
            return false;
        var coop = FindOwnedCoop(profile);
        if (coop == null || coop.daysOfConstructionLeft.Value > 0)
            return false;
        var existingBarn = FindOwnedBarn(profile);
        if (!string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName) || profile.BarnRequested || existingBarn != null)
            return false;
        // v9.3.10 (A3c): player demolished the child's Barn on purpose: never re-arm until "ranching" is re-authorized
        if (profile.Territory?.IsEstateKindRemovedByPlayer("Barn") == true)
            return false;
        if (Game1.Date.TotalDays < profile.RanchDeferredUntilTotalDay)
            return false;

        return profile.SavingsGold >= BarnCostGold || profile.GrowthStage >= 3;
    }

    public static bool IsEligibleForRanchUpgrade(GrownChildProfile? profile, out string upgradeKind)
    {
        upgradeKind = string.Empty;
        if (profile == null || !profile.IsIndependent || !profile.IsRancher)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return false;
        if (Game1.Date.TotalDays < profile.RanchDeferredUntilTotalDay)
            return false;

        if (!TryGetNextRanchUpgrade(profile, out string kind, out _, out int costGold, out _))
            return false;
        if (profile.SavingsGold < costGold)
            return false;

        upgradeKind = kind;
        return true;
    }

    public static bool CanOfferRanchBuildInProgressMenu(GrownChildProfile? profile, Farmer? farmer, out string kind)
    {
        kind = string.Empty;
        if (profile == null || farmer == null || !profile.IsIndependent || !profile.IsRancher)
            return false;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || !terrLoc.IsBuildableLocation())
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (profile.OwnerFarmerId != farmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return false;

        if (string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName) && !profile.CoopRequested && FindOwnedCoop(profile) == null)
        {
            if (profile.ThankYouScenePlayed || profile.SavingsGold >= CoopCostGold)
            {
                kind = "Coop";
                return true;
            }
        }
        else if (string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName) && !profile.BarnRequested && FindOwnedBarn(profile) == null)
        {
            var coop = FindOwnedCoop(profile);
            if (coop != null && coop.daysOfConstructionLeft.Value <= 0
                && (profile.SavingsGold >= BarnCostGold || profile.GrowthStage >= 3 || profile.RanchDeferredUntilTotalDay > 0))
            {
                kind = "Barn";
                return true;
            }
        }

        return false;
    }

    public static bool CanOfferRanchUpgradeInProgressMenu(GrownChildProfile? profile, Farmer? farmer, out string upgradeKind)
    {
        upgradeKind = string.Empty;
        if (profile == null || farmer == null || !profile.IsIndependent || !profile.IsRancher)
            return false;
        if (GrownChildRegistryService.Instance.HasBlockingMilestonePending(profile))
            return false;
        if (profile.OwnerFarmerId != farmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
            return false;
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return false;

        if (!TryGetNextRanchUpgrade(profile, out string kind, out _, out int costGold, out _))
            return false;
        if (profile.SavingsGold < costGold)
            return false;

        upgradeKind = kind;
        return true;
    }

    private void ArmRanchRequestIfEligible()
    {
        var localFarmer = Game1.player;
        if (localFarmer == null)
            return;

        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (p == null || !p.IsIndependent || !p.IsRancher)
                continue;
            if (p.OwnerFarmerId != localFarmer.UniqueMultiplayerID && !(!Game1.IsMultiplayer && Context.IsMainPlayer))
                continue;

            if (IsEligibleForCoopRequest(p))
            {
                _pendingRequestChildId = p.ChildNpcId;
                _pendingRequestKind = "Coop";
                _requestEarliestTick = ModEntry.CurrentTick + RequestDelayTicks;
                _pendingRequestArmed = true;
                return;
            }
            if (IsEligibleForBarnRequest(p))
            {
                _pendingRequestChildId = p.ChildNpcId;
                _pendingRequestKind = "Barn";
                _requestEarliestTick = ModEntry.CurrentTick + RequestDelayTicks;
                _pendingRequestArmed = true;
                return;
            }
            if (IsEligibleForRanchUpgrade(p, out string upgKind))
            {
                _pendingRequestChildId = p.ChildNpcId;
                _pendingRequestKind = upgKind;
                _requestEarliestTick = ModEntry.CurrentTick + RequestDelayTicks;
                _pendingRequestArmed = true;
                return;
            }
        }
    }

    public void ShowRanchBuildRequestDialogue(GrownChildProfile profile, Farmer owner, string kind)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;

        _requestShownToday = true;
        _pendingRequestArmed = false;

        bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
        string prefix = isBarn ? "grown_child.ranch.barn" : "grown_child.ranch.coop";
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        GetRanchBuildCostsAndShortfall(
            profile,
            kind,
            out int reqGold,
            out int reqWood,
            out int reqStone,
            out int missingGold,
            out int missingWood,
            out int missingStone);
        bool needsParentCopay = missingGold > 0 || missingWood > 0 || missingStone > 0;
        string buildingLabel = I18n.Get(isBarn ? "grown_child.ranch_place.building.barn" : "grown_child.ranch_place.building.coop");
        string missingSummary = FormatResourceList(missingGold, missingWood, missingStone);
        string fullCostSummary = FormatResourceList(reqGold, reqWood, reqStone);

        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            savings = profile.SavingsGold.ToString("N0"),
            cost = reqGold.ToString("N0"),
            building = buildingLabel,
            missing = missingSummary,
            fullCost = fullCostSummary
        };

        string speech = needsParentCopay
            ? I18n.Get("grown_child.ranch.copay.speech", tokens)
            : I18n.Get(isBarn ? "grown_child.ranch.barn.request_speech" : "grown_child.ranch.coop.ask_place", tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = needsParentCopay
                ? I18n.Get("grown_child.ranch.copay.question", tokens)
                : I18n.Get($"{prefix}.request_question", tokens);
            var responses = needsParentCopay
                ? new[]
                {
                    new Response(isBarn ? "copay_pick_barn" : "copay_pick_coop", I18n.Get("grown_child.ranch.copay.opt_support", tokens)),
                    new Response("defer_ranch", I18n.Get("grown_child.ranch.copay.opt_save_more", tokens))
                }
                : new[]
                {
                    new Response(isBarn ? "pick_barn_spot" : "pick_coop_spot", I18n.Get($"{prefix}.opt_pick", tokens)),
                    new Response("defer_ranch", I18n.Get("grown_child.ranch.opt_defer"))
                };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;

                if (answer is "pick_coop_spot" or "pick_barn_spot" or "copay_pick_coop" or "copay_pick_barn")
                {
                    string targetKind = answer is "pick_barn_spot" or "copay_pick_barn" ? "Barn" : "Coop";
                    if (answer is "copay_pick_coop" or "copay_pick_barn")
                    {
                        GetRanchBuildCostsAndShortfall(
                            profile,
                            targetKind,
                            out int _, out int _, out int _,
                            out int mGold, out int mWood, out int mStone);
                        int parentShortGold = Math.Max(0, mGold - owner.Money);
                        int parentShortWood = Math.Max(0, mWood - owner.Items.CountId("(O)388"));
                        int parentShortStone = Math.Max(0, mStone - owner.Items.CountId("(O)390"));
                        if (parentShortGold > 0 || parentShortWood > 0 || parentShortStone > 0)
                        {
                            Game1.playSound("cancel");
                            string lackStr = FormatResourceList(parentShortGold, parentShortWood, parentShortStone);
                            Game1.addHUDMessage(new HudNotice(
                                I18n.Get("grown_child.ranch.copay.not_enough", new { missing = lackStr, building = buildingLabel }),
                                HUDMessage.error_type));
                            // v9.4.1: the parent said yes but has nothing at hand; asking again every single morning was nagging
                            ApplyRanchDecision(profile.ChildNpcId, HelpLaterDecision, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: false);
                            return;
                        }
                    }

                    GrownChildMenuLauncher.Enqueue(
                        tag: $"RanchPlacement:{profile.ChildNpcId}:{targetKind}",
                        owner: owner,
                        openAction: () =>
                        {
                            Game1.activeClickableMenu = new GrownChildRanchPlacementMenu(owner, profile, targetKind);
                        },
                        fromQuestionDialogue: true);
                    return;
                }

                ApplyRanchDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{speech}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    public void ShowRanchUpgradeRequestDialogue(GrownChildProfile profile, Farmer owner, string upgradeKind)
    {
        if (profile == null || owner == null || Game1.currentLocation == null)
            return;
        if (!TryGetUpgradeSpec(upgradeKind, out _, out _, out int costGold, out string detailKey, out string newAnimalsKey, out _))
            return;

        _requestShownToday = true;
        _pendingRequestArmed = false;

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        string buildingName = I18n.Get(detailKey);
        string animals = I18n.Get(newAnimalsKey);
        var tokens = new
        {
            parentTitle,
            childName = profile.DisplayName,
            buildingName,
            animals,
            cost = costGold.ToString("N0"),
            savings = profile.SavingsGold.ToString("N0")
        };

        string approveDecision = upgradeKind switch
        {
            "BigCoop" => "approve_big_coop",
            "DeluxeCoop" => "approve_deluxe_coop",
            "BigBarn" => "approve_big_barn",
            "DeluxeBarn" => "approve_deluxe_barn",
            _ => string.Empty
        };
        if (string.IsNullOrWhiteSpace(approveDecision))
            return;

        string speech = I18n.Get("grown_child.ranch.upgrade.ask_speech", tokens);

        Action openChoices = () =>
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            string question = I18n.Get("grown_child.ranch.upgrade.ask_question", tokens);
            var responses = new[]
            {
                new Response(approveDecision, I18n.Get("grown_child.ranch.upgrade.opt_approve", tokens)),
                new Response("defer_ranch", I18n.Get("grown_child.ranch.opt_defer"))
            };

            NpcActionExecutor.MarkVbDialogueOpened();
            Game1.currentLocation.createQuestionDialogue(question, responses, (_, answer) =>
            {
                if (string.IsNullOrWhiteSpace(answer))
                    return;

                ApplyRanchDecision(profile.ChildNpcId, answer, owner.UniqueMultiplayerID, showFeedbackToLocalPlayer: true);
            });
        };

        if (npc != null)
        {
            try
            {
                npc.faceGeneralDirection(owner.Position);
                npc.doEmote(20);
                Game1.afterDialogues = () => openChoices();
                Game1.DrawDialogue(new Dialogue(npc, null, $"{speech}$h"));
                return;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        openChoices();
    }

    public bool ApplyRanchPlacementAndDispatchToRobin(
        GrownChildProfile profile,
        string buildingKind,
        Point chosenOrigin,
        bool useAutoSpot,
        Farmer? actingFarmer,
        bool showLocalFeedback,
        int prePaidCopayGold = 0,
        int prePaidCopayWood = 0,
        int prePaidCopayStone = 0)
    {
        if (profile == null)
            return false;

        // v9.3.10 (A2a): only a new Coop / Barn can ever be ordered here. Any other kind (e.g. a Shed being moved)
        // is rejected before anything is charged; a co-pay already paid on a remote client is refunded.
        if (!string.Equals(buildingKind, "Coop", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(buildingKind, "Barn", StringComparison.OrdinalIgnoreCase))
        {
            if (Context.IsMainPlayer && actingFarmer != null
                && (prePaidCopayGold > 0 || prePaidCopayWood > 0 || prePaidCopayStone > 0))
            {
                ModEntry.MultiplayerSync?.SendChildTransferRefund(actingFarmer.UniqueMultiplayerID,
                    Math.Max(0, prePaidCopayGold), Math.Max(0, prePaidCopayWood), Math.Max(0, prePaidCopayStone));
            }
            ModEntry.ModMonitor?.Log($"[GrownChildren][RanchPlace] Rejected placement order with unsupported kind '{buildingKind}' for '{profile.DisplayName}'.", LogLevel.Debug);
            return false;
        }

        bool isBarn = string.Equals(buildingKind, "Barn", StringComparison.OrdinalIgnoreCase);
        string cleanKind = isBarn ? "Barn" : "Coop";
        string buildingLabel = I18n.Get(isBarn ? "grown_child.ranch_place.building.barn" : "grown_child.ranch_place.building.coop");
        profile.Territory ??= new ChildTerritoryData();

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            GetRanchBuildCostsAndShortfall(
                profile,
                cleanKind,
                out _, out _, out _,
                out int cMissGold, out int cMissWood, out int cMissStone);

            var localFarmer = actingFarmer ?? Game1.player;
            if (cMissGold > 0 || cMissWood > 0 || cMissStone > 0)
            {
                if (localFarmer == null)
                    return false;
                int lackGold = Math.Max(0, cMissGold - localFarmer.Money);
                int lackWood = Math.Max(0, cMissWood - localFarmer.Items.CountId("(O)388"));
                int lackStone = Math.Max(0, cMissStone - localFarmer.Items.CountId("(O)390"));
                if (lackGold > 0 || lackWood > 0 || lackStone > 0)
                {
                    if (showLocalFeedback)
                    {
                        Game1.playSound("cancel");
                        Game1.addHUDMessage(new HudNotice(
                            I18n.Get("grown_child.ranch.copay.not_enough", new
                            {
                                missing = FormatResourceList(lackGold, lackWood, lackStone),
                                building = buildingLabel
                            }),
                            HUDMessage.error_type));
                    }
                    return false;
                }

                if (cMissGold > 0)
                    localFarmer.Money = Math.Max(0, localFarmer.Money - cMissGold);
                if (cMissWood > 0)
                    localFarmer.Items.ReduceId("(O)388", cMissWood);
                if (cMissStone > 0)
                    localFarmer.Items.ReduceId("(O)390", cMissStone);

                // v9.3.11 (Co-op): the farmhand's copy of the profile is NOT credited here; only the host credits the
                // accepted part and syncs it back (any excess or a rejection is refunded to this farmhand by the host).
            }

            ModEntry.MultiplayerSync?.SendChildRanchPlacementRequest(
                profile.ChildNpcId,
                cleanKind,
                useAutoSpot ? -1 : chosenOrigin.X,
                useAutoSpot ? -1 : chosenOrigin.Y,
                useAutoSpot,
                cMissGold,
                cMissWood,
                cMissStone);
            if (showLocalFeedback)
            {
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.ranch_place.hud_sent", new { childName = profile.DisplayName }),
                    HUDMessage.newQuest_type));
            }
            return true;
        }

        // A remote Co-op Farmhand may have already paid a co-pay on their client. It is credited to the child ONLY after
        // the host accepts the placement; every host-side rejection refunds it to the sender (nothing credited, nothing lost).
        int copayGold = Math.Max(0, prePaidCopayGold);
        int copayWood = Math.Max(0, prePaidCopayWood);
        int copayStone = Math.Max(0, prePaidCopayStone);
        bool hasPrePaidCopay = copayGold > 0 || copayWood > 0 || copayStone > 0;
        bool RejectAndRefundCopay()
        {
            if (hasPrePaidCopay && Context.IsMainPlayer && actingFarmer != null)
                ModEntry.MultiplayerSync?.SendChildTransferRefund(actingFarmer.UniqueMultiplayerID, copayGold, copayWood, copayStone);
            return false;
        }

        if ((isBarn ? FindOwnedBarn(profile) : FindOwnedCoop(profile)) != null)
            return RejectAndRefundCopay();
        if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
            return RejectAndRefundCopay();

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (farm == null || !farm.IsBuildableLocation())
            return RejectAndRefundCopay();

        GetRanchFootprint(cleanKind, out int footW, out int footH, out _, out _);

        string spaceReport;
        if (!useAutoSpot)
        {
            if (chosenOrigin.X < 0 || chosenOrigin.Y < 0
                || !GrownChildEstateBuilderService.IsPatchValidForChildEstate(
                    farm, profile, chosenOrigin.X, chosenOrigin.Y, footW, footH, ignoreBuilding: null, out _, ignoreCharactersAndAnimals: true))
            {
                string blockedMsg = I18n.Get("grown_child.ranch_place.hud_blocked", new { childName = profile.DisplayName });
                if (showLocalFeedback)
                    HudNotice.ShowError(blockedMsg);
                else if (actingFarmer != null)
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, blockedMsg, isError: true);
                return RejectAndRefundCopay();
            }

            spaceReport = $"Player-chosen {footW}x{footH + 1} spot @ ({chosenOrigin.X},{chosenOrigin.Y})";
        }
        else
        {
            if (!HasClearSpaceForRanchBuilding(profile, cleanKind, out spaceReport))
            {
                var ownerForErr = actingFarmer ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                string pTitleErr = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, ownerForErr);
                string noSpaceMsg = I18n.Get("grown_child.ranch.no_space", new { parentTitle = pTitleErr, childName = profile.DisplayName, size = $"{footW}x{footH + 1}" });
                if (showLocalFeedback)
                    HudNotice.ShowError(noSpaceMsg);
                else if (actingFarmer != null)
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, noSpaceMsg, isError: true);
                return RejectAndRefundCopay();
            }
        }

        // Spot accepted: tentatively credit the Farmhand's pre-paid co-pay so the shortfall check below counts it.
        // v9.3.11 (Co-op): only what the child still lacks NOW is accepted; any excess (the child's savings grew since
        // the farmhand paid) goes straight back to the sender, so the parent never over-pays.
        if (hasPrePaidCopay)
        {
            GetRanchBuildCostsAndShortfall(
                profile,
                cleanKind,
                out _, out _, out _,
                out int needGold, out int needWood, out int needStone);
            int acceptGold = Math.Min(copayGold, Math.Max(0, needGold));
            int acceptWood = Math.Min(copayWood, Math.Max(0, needWood));
            int acceptStone = Math.Min(copayStone, Math.Max(0, needStone));
            int excessGold = copayGold - acceptGold;
            int excessWood = copayWood - acceptWood;
            int excessStone = copayStone - acceptStone;
            if ((excessGold > 0 || excessWood > 0 || excessStone > 0) && actingFarmer != null)
                ModEntry.MultiplayerSync?.SendChildTransferRefund(actingFarmer.UniqueMultiplayerID, excessGold, excessWood, excessStone);
            copayGold = acceptGold;
            copayWood = acceptWood;
            copayStone = acceptStone;
            // hasPrePaidCopay stays true: a remote request is never charged a second time on the host

            profile.SavingsGold += copayGold;
            profile.Territory.WoodCount += copayWood;
            profile.Territory.StoneCount += copayStone;
        }

        // Host/Singleplayer atomic parent co-pay (ONLY after confirming the placement spot is valid!)
        GetRanchBuildCostsAndShortfall(
            profile,
            cleanKind,
            out _, out _, out _,
            out int missingGold, out int missingWood, out int missingStone);
        if (hasPrePaidCopay && (missingGold > 0 || missingWood > 0 || missingStone > 0))
        {
            // The remote co-pay no longer covers the cost (savings changed meanwhile): roll back and refund the sender.
            profile.SavingsGold = Math.Max(0, profile.SavingsGold - copayGold);
            profile.Territory.WoodCount = Math.Max(0, profile.Territory.WoodCount - copayWood);
            profile.Territory.StoneCount = Math.Max(0, profile.Territory.StoneCount - copayStone);
            string shortMsg = I18n.Get("grown_child.ranch.copay.not_enough", new
            {
                missing = FormatResourceList(missingGold, missingWood, missingStone),
                building = buildingLabel
            });
            if (actingFarmer != null)
                ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, shortMsg, isError: true);
            return RejectAndRefundCopay();
        }

        if (hasPrePaidCopay)
        {
            profile.Territory.NormalizeAndSanitize();
            if (copayGold > 0)
            {
                GrownChildEconomyService.Instance.RecordLedgerTransaction(
                    profile,
                    copayGold,
                    "parent_copay",
                    LedgerWords.Of("grown_child.ranch.copay.ledger_detail", ("building", isBarn ? "#grown_child.ranch_place.building.barn" : "#grown_child.ranch_place.building.coop")),
                    notifyParentIfSale: false);
            }
        }

        if (missingGold > 0 || missingWood > 0 || missingStone > 0)
        {
            var payer = actingFarmer ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
            bool canChargeLocally = payer != null && (!Game1.IsMultiplayer || payer.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L));
            int lackGold = payer != null ? Math.Max(0, missingGold - payer.Money) : missingGold;
            int lackWood = payer != null ? Math.Max(0, missingWood - payer.Items.CountId("(O)388")) : missingWood;
            int lackStone = payer != null ? Math.Max(0, missingStone - payer.Items.CountId("(O)390")) : missingStone;

            if (!canChargeLocally || lackGold > 0 || lackWood > 0 || lackStone > 0)
            {
                string notEnoughMsg = I18n.Get("grown_child.ranch.copay.not_enough", new
                {
                    missing = FormatResourceList(lackGold, lackWood, lackStone),
                    building = buildingLabel
                });
                if (showLocalFeedback)
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HudNotice(notEnoughMsg, HUDMessage.error_type));
                }
                else if (actingFarmer != null)
                {
                    ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, notEnoughMsg, isError: true);
                }
                return false;
            }

            if (missingGold > 0)
                payer!.Money = Math.Max(0, payer.Money - missingGold);
            if (missingWood > 0)
                payer!.Items.ReduceId("(O)388", missingWood);
            if (missingStone > 0)
                payer!.Items.ReduceId("(O)390", missingStone);

            profile.SavingsGold += missingGold;
            profile.Territory.WoodCount += missingWood;
            profile.Territory.StoneCount += missingStone;
            profile.Territory.NormalizeAndSanitize();

            if (missingGold > 0)
            {
                GrownChildEconomyService.Instance.RecordLedgerTransaction(
                    profile,
                    missingGold,
                    "parent_copay",
                    LedgerWords.Of("grown_child.ranch.copay.ledger_detail", ("building", isBarn ? "#grown_child.ranch_place.building.barn" : "#grown_child.ranch_place.building.coop")),
                    notifyParentIfSale: false);
            }

            if (showLocalFeedback)
            {
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.ranch.copay.hud_contributed", new
                    {
                        childName = profile.DisplayName,
                        building = buildingLabel,
                        contributed = FormatResourceList(missingGold, missingWood, missingStone)
                    }),
                    HUDMessage.newQuest_type));
            }
        }

        if (!useAutoSpot)
        {
            profile.PendingRanchTileX = chosenOrigin.X;
            profile.PendingRanchTileY = chosenOrigin.Y;
        }
        else
        {
            profile.PendingRanchTileX = -1;
            profile.PendingRanchTileY = -1;
        }

        return FinishRanchPlacement(profile, actingFarmer, showLocalFeedback, isBarn, cleanKind, spaceReport);
    }

    /// <summary>Last part of <see cref="ApplyRanchPlacementAndDispatchToRobin"/>: mark the request, save, sync and say it.</summary>
    private bool FinishRanchPlacement(GrownChildProfile profile, Farmer? actingFarmer, bool showLocalFeedback, bool isBarn, string cleanKind, string spaceReport)
    {
        if (isBarn) profile.BarnRequested = true;
        else profile.CoopRequested = true;
        profile.RanchDeferredUntilTotalDay = 0;
        profile.PendingRobinErrandKind = cleanKind;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var owner = actingFarmer ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName };

        // Respect real vanilla Robin hours: CLOSED Tue & festivals; Fri 09:00-16:00; other open days 09:00-17:00.
        bool robinWindowOpen = GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow();
        bool robinOpenLaterToday = GrownChildHouseholdRoutineService.IsRobinStillOpenLaterToday();
        if (robinWindowOpen)
        {
            if (npc != null && !npc.IsInvisible)
            {
                GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                    npc, profile, "ScienceHouse", new Point(8, 20), targetFacing: 0, blockKey: 910);
            }
        }
        else if (!robinOpenLaterToday)
        {
            GrownChildHouseholdRoutineService.Instance.MarkRobinErrandDeferredToNextOpenDay(profile.ChildNpcId);
        }

        string headingMsg = robinOpenLaterToday
            ? I18n.Get(isBarn ? "grown_child.robin.heading_barn" : "grown_child.robin.heading_coop", tokens)
            : I18n.Get("grown_child.hub.guide.robin_closed_wait", tokens);
        if (showLocalFeedback)
        {
            npc?.doEmote(20);
            if (npc != null && npc.currentLocation != null && npc.currentLocation == Game1.currentLocation)
            {
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, headingMsg, 4400);
                BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, ModEntry.CurrentTick, 4400, isPrioritySpeech: true);
            }
            Game1.addHUDMessage(new HudNotice(headingMsg, HUDMessage.newQuest_type));
        }
        else if (actingFarmer != null)
        {
            ModEntry.MultiplayerSync?.SendPrivateNotice(actingFarmer.UniqueMultiplayerID, headingMsg, isError: false, hudType: HUDMessage.newQuest_type);
        }

        ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Dispatched '{profile.DisplayName}' to Robin's ScienceHouse for {cleanKind} ({spaceReport}).", LogLevel.Info);
        return true;
    }

    public void ApplyRanchDecision(string childNpcId, string decision, long fromFarmerId, bool showFeedbackToLocalPlayer)
    {
        if (string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;

        var reg = GrownChildRegistryService.Instance;
        if (!reg.TryGetProfile(childNpcId, out var profile) || profile == null)
            return;

        var owner = Game1.GetPlayer(fromFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var tokens = new { parentTitle, childName = profile.DisplayName };

        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(childNpcId, decision);
            if (showFeedbackToLocalPlayer)
            {
                Game1.playSound("smallSelect");
            }
            return;
        }

        switch (decision)
        {
            case "approve_coop":
            {
                if (FindOwnedCoop(profile) != null || !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
                    break;

                if (HasClearSpaceForRanchBuilding(profile, "Coop", out string spaceReport))
                {
                    profile.CoopRequested = true;
                    profile.PendingRanchTileX = -1;
                    profile.PendingRanchTileY = -1;
                    profile.RanchDeferredUntilTotalDay = 0;
                    profile.PendingRobinErrandKind = "Coop";
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                    bool robinOpenCoop = GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow();
                    bool robinOpenLaterCoop = GrownChildHouseholdRoutineService.IsRobinStillOpenLaterToday();
                    if (robinOpenCoop)
                    {
                        if (npc != null && !npc.IsInvisible)
                        {
                            GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                                npc, profile, "ScienceHouse", new Point(8, 20), targetFacing: 0, blockKey: 910);
                        }
                    }
                    else if (!robinOpenLaterCoop)
                    {
                        GrownChildHouseholdRoutineService.Instance.MarkRobinErrandDeferredToNextOpenDay(profile.ChildNpcId);
                    }
                    string headingMsg = robinOpenLaterCoop
                        ? I18n.Get("grown_child.robin.heading_coop", tokens)
                        : I18n.Get("grown_child.hub.guide.robin_closed_wait", tokens);
                    if (showFeedbackToLocalPlayer)
                    {
                        Game1.playSound("dwop");
                        npc?.doEmote(20);
                        ShowResponse(npc, headingMsg);
                    }
                    else
                    {
                        ModEntry.MultiplayerSync?.SendPrivateNotice(fromFarmerId, headingMsg, isError: false, hudType: HUDMessage.newQuest_type);
                    }
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Dispatched '{profile.DisplayName}' to Robin's ScienceHouse for Coop ({spaceReport}).", LogLevel.Info);
                }
                else
                {
                    string noSpaceMsg = I18n.Get("grown_child.ranch.no_space", new { parentTitle, childName = profile.DisplayName, size = "6x5" });
                    if (showFeedbackToLocalPlayer)
                    {
                        npc?.doEmote(8);
                        ShowResponse(npc, noSpaceMsg);
                    }
                    else
                    {
                        ModEntry.MultiplayerSync?.SendPrivateNotice(fromFarmerId, noSpaceMsg, isError: true);
                    }
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Coop build deferred: {spaceReport}", LogLevel.Info);
                }
                break;
            }

            case "approve_barn":
            {
                if (FindOwnedBarn(profile) != null || !string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
                    break;

                if (HasClearSpaceForRanchBuilding(profile, "Barn", out string spaceReport))
                {
                    profile.BarnRequested = true;
                    profile.PendingRanchTileX = -1;
                    profile.PendingRanchTileY = -1;
                    profile.RanchDeferredUntilTotalDay = 0;
                    profile.PendingRobinErrandKind = "Barn";
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                    bool robinOpenBarn = GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow();
                    bool robinOpenLaterBarn = GrownChildHouseholdRoutineService.IsRobinStillOpenLaterToday();
                    if (robinOpenBarn)
                    {
                        if (npc != null && !npc.IsInvisible)
                        {
                            GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                                npc, profile, "ScienceHouse", new Point(8, 20), targetFacing: 0, blockKey: 910);
                        }
                    }
                    else if (!robinOpenLaterBarn)
                    {
                        GrownChildHouseholdRoutineService.Instance.MarkRobinErrandDeferredToNextOpenDay(profile.ChildNpcId);
                    }
                    string headingMsg = robinOpenLaterBarn
                        ? I18n.Get("grown_child.robin.heading_barn", tokens)
                        : I18n.Get("grown_child.hub.guide.robin_closed_wait", tokens);
                    if (showFeedbackToLocalPlayer)
                    {
                        Game1.playSound("dwop");
                        npc?.doEmote(20);
                        ShowResponse(npc, headingMsg);
                    }
                    else
                    {
                        ModEntry.MultiplayerSync?.SendPrivateNotice(fromFarmerId, headingMsg, isError: false, hudType: HUDMessage.newQuest_type);
                    }
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Dispatched '{profile.DisplayName}' to Robin's ScienceHouse for Barn ({spaceReport}).", LogLevel.Info);
                }
                else
                {
                    string noSpaceMsg = I18n.Get("grown_child.ranch.no_space", new { parentTitle, childName = profile.DisplayName, size = "7x5" });
                    if (showFeedbackToLocalPlayer)
                    {
                        npc?.doEmote(8);
                        ShowResponse(npc, noSpaceMsg);
                    }
                    else
                    {
                        ModEntry.MultiplayerSync?.SendPrivateNotice(fromFarmerId, noSpaceMsg, isError: true);
                    }
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Barn build deferred: {spaceReport}", LogLevel.Info);
                }
                break;
            }

            case "approve_big_coop":
            case "approve_deluxe_coop":
            case "approve_big_barn":
            case "approve_deluxe_barn":
            {
                string upgKind = decision switch
                {
                    "approve_big_coop" => "BigCoop",
                    "approve_deluxe_coop" => "DeluxeCoop",
                    "approve_big_barn" => "BigBarn",
                    "approve_deluxe_barn" => "DeluxeBarn",
                    _ => string.Empty
                };
                if (!TryGetUpgradeSpec(upgKind, out bool isBarnUpg, out _, out int upgCost, out string detailKey, out _, out int reqTier))
                    break;
                if (!string.IsNullOrWhiteSpace(profile.PendingRobinErrandKind))
                    break;
                if (profile.SavingsGold < upgCost)
                    break;

                if (!TryResolveOwnedRanchBuildingForUpgrade(profile, isBarnUpg ? "Barn" : "Coop", out var upgTargetLoc, out var targetBuilding)
                    || upgTargetLoc == null
                    || targetBuilding == null
                    || targetBuilding.daysOfConstructionLeft.Value > 0
                    || targetBuilding.daysUntilUpgrade.Value > 0
                    || !string.IsNullOrWhiteSpace(targetBuilding.upgradeName.Value)
                    || GetBuildingTier(targetBuilding, isBarnUpg) != reqTier)
                    break;

                profile.RanchDeferredUntilTotalDay = 0;
                profile.PendingRobinErrandKind = upgKind;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                bool robinOpenUpg = GrownChildHouseholdRoutineService.IsRobinDispatchWindowNow();
                bool robinOpenLaterUpg = GrownChildHouseholdRoutineService.IsRobinStillOpenLaterToday();
                if (robinOpenUpg)
                {
                    if (npc != null && !npc.IsInvisible)
                    {
                        GrownChildHouseholdRoutineService.Instance.TryStartDirectMultiMapWalk(
                            npc, profile, "ScienceHouse", new Point(8, 20), targetFacing: 0, blockKey: 910);
                    }
                }
                else if (!robinOpenLaterUpg)
                {
                    GrownChildHouseholdRoutineService.Instance.MarkRobinErrandDeferredToNextOpenDay(profile.ChildNpcId);
                }

                string buildingName = I18n.Get(detailKey);
                string headingMsg = robinOpenLaterUpg
                    ? I18n.Get("grown_child.robin.heading_ranch_upgrade", new
                    {
                        parentTitle,
                        childName = profile.DisplayName,
                        buildingName,
                        cost = upgCost.ToString("N0")
                    })
                    : I18n.Get("grown_child.hub.guide.robin_closed_wait", tokens);
                if (showFeedbackToLocalPlayer)
                {
                    Game1.playSound("dwop");
                    npc?.doEmote(20);
                    ShowResponse(npc, headingMsg);
                }
                else
                {
                    ModEntry.MultiplayerSync?.SendPrivateNotice(fromFarmerId, headingMsg, isError: false, hudType: HUDMessage.newQuest_type);
                }
                ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Dispatched '{profile.DisplayName}' to Robin's ScienceHouse for {upgKind}.", LogLevel.Info);
                break;
            }

            case "defer_ranch":
                profile.RanchDeferredUntilTotalDay = Game1.Date.TotalDays + RanchDeferDays;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                if (showFeedbackToLocalPlayer)
                {
                    npc?.doEmote(32);
                    ShowResponse(npc, I18n.Get("grown_child.ranch.reply_defer", tokens));
                }
                break;

            case "clear_ranch_place_review":
                if (!string.IsNullOrWhiteSpace(profile.PendingRanchPlacementReviewKind))
                {
                    profile.PendingRanchPlacementReviewKind = string.Empty;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                }
                break;

            case HelpLaterDecision:
                profile.RanchDeferredUntilTotalDay = Game1.Date.TotalDays + HelpLaterDays;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                break;

            case "not_now_ranch":
                profile.RanchDeferredUntilTotalDay = Game1.Date.TotalDays + 28;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                if (showFeedbackToLocalPlayer)
                {
                    npc?.doEmote(20);
                    ShowResponse(npc, I18n.Get("grown_child.ranch.reply_not_now", tokens));
                }
                break;
        }
    }

    private static bool HasClearSpaceForRanchBuilding(GrownChildProfile profile, string kind, out string report)
    {
        report = string.Empty;
        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (farm == null || !farm.IsBuildableLocation())
        {
            report = "Territory location is not buildable.";
            return false;
        }

        bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
        var existing = isBarn ? FindOwnedBarn(profile) : FindOwnedCoop(profile);
        if (existing != null)
        {
            report = "Already exists.";
            return true;
        }

        GetRanchFootprint(kind, out int footW, out int footH, out _, out _);
        Point anchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        if (anchor == Point.Zero)
        {
            anchor = Game1.currentLocation == farm
                ? Game1.player.TilePoint
                : (farm is Farm mainFarm
                    ? GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, Game1.player, null)
                    : new Point(Math.Max(8, (farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerWidth : 40) / 2),
                                Math.Max(8, (farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerHeight : 40) / 2)));
        }

        if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindRanch)
            && GrownChildEstateBuilderService.TryFindClearEstateSpot(farm, profile, footW, footH, out Point coloredRanchSpot, preferredZoneKind: TerritoryColoredZone.KindRanch))
        {
            report = $"Colored ranch {footW}x{footH + 1} spot verified @ ({coloredRanchSpot.X},{coloredRanchSpot.Y})";
            return true;
        }

        if (isBarn && TryFindOrderedBarnSpotBesideCoop(farm, profile, footW, footH, out Point orderedBarnSpot, ignoreCharactersAndAnimals: true))
        {
            report = $"Ordered {footW}x{footH + 1} spot beside Coop verified @ ({orderedBarnSpot.X},{orderedBarnSpot.Y})";
            return true;
        }

        if (profile.Territory != null && profile.Territory.HasBounds)
        {
            if (GrownChildEstateBuilderService.TryFindClearEstateSpot(farm, profile, footW, footH, out Point terrSpot, preferredZoneKind: TerritoryColoredZone.KindRanch))
            {
                report = $"Territory {footW}x{footH + 1} spot verified @ ({terrSpot.X},{terrSpot.Y})";
                return true;
            }
            report = $"No clear {footW}x{footH + 1} patch found inside territory on {farm.NameOrUniqueName}.";
            return false;
        }

        if (TryFindClearRanchSpot(farm, anchor, footW, footH, out Point spot, ignoreCharactersAndAnimals: false, profile: profile))
        {
            report = $"Clear {footW}x{footH + 1} spot verified @ ({spot.X},{spot.Y})";
            return true;
        }

        report = $"No clear {footW}x{footH + 1} patch found in {farm.NameOrUniqueName} near ({anchor.X},{anchor.Y}).";
        return false;
    }

    /// <summary>
    /// v8.9.2 Executed when the Rancher child arrives at Robin's counter in ScienceHouse (8,20)
    /// — or silently by ProcessPendingRobinErrandsBeforeSleep() on DayEnding.
    /// </summary>
    public bool ExecuteRobinRanchBuildPaymentAndStart(
        GrownChildProfile profile,
        string kind,
        NPC? npc,
        bool silentBeforeSleep,
        ulong gameTick)
    {
        if (!Context.IsMainPlayer || profile == null)
            return false;

        bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);

        if ((isBarn ? FindOwnedBarn(profile) : FindOwnedCoop(profile)) != null)
        {
            profile.PendingRobinErrandKind = string.Empty;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return false;
        }

        if (!TryBuildRanchBuildingInternal(profile, isBarn ? "Barn" : "Coop", instantComplete: false, out int actualPaid, out string report))
        {
            profile.PendingRobinErrandKind = string.Empty;
            if (isBarn) profile.BarnRequested = false;
            else profile.CoopRequested = false;
            profile.PendingRanchTileX = -1;
            profile.PendingRanchTileY = -1;
            profile.RanchDeferredUntilTotalDay = Game1.Date.TotalDays + 1;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

            var ownerAbort = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            string buildingLabelAbort = I18n.Get(isBarn ? "grown_child.ranch_place.building.barn" : "grown_child.ranch_place.building.coop");
            string abortHud = I18n.Get("grown_child.ranch.build_aborted_hud", new
            {
                childName = profile.DisplayName,
                building = buildingLabelAbort
            });
            if (ownerAbort == null || ownerAbort.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
                Game1.addHUDMessage(new HudNotice(abortHud, HUDMessage.error_type));
            else
                ModEntry.MultiplayerSync?.SendPrivateNotice(ownerAbort.UniqueMultiplayerID, abortHud, isError: true);

            ModEntry.ModMonitor?.Log($"[GrownChildren][RobinErrand] Ranch build aborted: {report}", LogLevel.Warn);
            return false;
        }

        profile.PendingRobinErrandKind = string.Empty;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        int displayCost = actualPaid > 0 ? actualPaid : (isBarn ? BarnCostGold : CoopCostGold);
        var tokens = new { parentTitle, childName = profile.DisplayName, cost = displayCost.ToString("N0") };

        if (!silentBeforeSleep && npc != null && npc.currentLocation != null)
        {
            npc.faceDirection(0);
            npc.doEmote(20);
            if (Game1.currentLocation == npc.currentLocation)
            {
                try
                {
                    npc.currentLocation.playSound("coin");
                    npc.currentLocation.playSound("dwop");
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }
            string robinLine = I18n.Get(isBarn ? "grown_child.robin.pay_barn" : "grown_child.robin.pay_coop", tokens);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, robinLine, 4600);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4600, isPrioritySpeech: true);
        }

        string hudKey = isBarn ? "grown_child.ranch.barn.hud_started" : "grown_child.ranch.coop.hud_started";
        string hudText = I18n.Get(hudKey, tokens);
        if (owner == null || owner.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
            Game1.addHUDMessage(new HudNotice(hudText, HUDMessage.newQuest_type));
        else
            ModEntry.MultiplayerSync?.SendPrivateNotice(owner.UniqueMultiplayerID, hudText, isError: false, hudType: HUDMessage.newQuest_type);

        ModEntry.ModMonitor?.Log($"[GrownChildren][RobinErrand] {report} (silentSleep={silentBeforeSleep})", LogLevel.Info);
        return true;
    }

    public bool ExecuteRobinRanchUpgradePaymentAndStart(
        GrownChildProfile profile,
        string upgradeKind,
        NPC? npc,
        bool silentBeforeSleep,
        ulong gameTick)
    {
        if (!Context.IsMainPlayer || profile == null)
            return false;

        profile.PendingRobinErrandKind = string.Empty;
        if (!TryGetUpgradeSpec(upgradeKind, out bool isBarn, out string targetType, out int costGold, out string detailKey, out _, out int reqTier))
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return false;
        }

        if (!TryResolveOwnedRanchBuildingForUpgrade(profile, isBarn ? "Barn" : "Coop", out var targetLoc, out var targetBuilding)
            || targetLoc?.buildings == null
            || targetBuilding == null
            || !targetLoc.buildings.Contains(targetBuilding)
            || targetBuilding.daysOfConstructionLeft.Value > 0
            || targetBuilding.daysUntilUpgrade.Value > 0
            || !string.IsNullOrWhiteSpace(targetBuilding.upgradeName.Value)
            || GetBuildingTier(targetBuilding, isBarn) != reqTier
            || profile.SavingsGold < costGold)
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return false;
        }

        try
        {
            targetBuilding.upgradeName.Value = targetType;
            targetBuilding.daysUntilUpgrade.Value = 2;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][RobinErrand] Failed to start upgrade '{targetType}': {ex.Message}", LogLevel.Warn);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return false;
        }

        if (!string.Equals(targetBuilding.upgradeName.Value, targetType, StringComparison.OrdinalIgnoreCase)
            || targetBuilding.daysUntilUpgrade.Value <= 0)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][RobinErrand] Upgrade '{targetType}' did not arm cleanly on '{targetLoc.NameOrUniqueName}'; 0g deducted.", LogLevel.Warn);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return false;
        }

        try { Game1.netWorldState.Value?.UpdateUnderConstruction(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

        int paid = Math.Min(profile.SavingsGold, costGold);
        profile.SavingsGold = Math.Max(0, profile.SavingsGold - paid);
        profile.RanchDeferredUntilTotalDay = 0;

        string buildingName = I18n.Get(detailKey);
        if (paid > 0)
        {
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                -paid,
                "buy_upgrade",
                LedgerWords.Of(detailKey),
                notifyParentIfSale: false);
        }
        else
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        var tokens = new { parentTitle, childName = profile.DisplayName, buildingName, cost = paid.ToString("N0") };

        if (!silentBeforeSleep && npc != null && npc.currentLocation != null)
        {
            npc.faceDirection(0);
            npc.doEmote(20);
            if (Game1.currentLocation == npc.currentLocation)
            {
                try
                {
                    npc.currentLocation.playSound("coin");
                    npc.currentLocation.playSound("dwop");
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }
            string robinLine = I18n.Get("grown_child.robin.pay_ranch_upgrade", tokens);
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, robinLine, 4600);
            BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 4600, isPrioritySpeech: true);
        }

        string hudText = I18n.Get("grown_child.ranch.upgrade.hud_started", tokens);
        if (owner == null || owner.UniqueMultiplayerID == (Game1.player?.UniqueMultiplayerID ?? 0L))
            Game1.addHUDMessage(new HudNotice(hudText, HUDMessage.newQuest_type));
        else
            ModEntry.MultiplayerSync?.SendPrivateNotice(owner.UniqueMultiplayerID, hudText, isError: false, hudType: HUDMessage.newQuest_type);

        ModEntry.ModMonitor?.Log($"[GrownChildren][RobinErrand] Started vanilla in-place upgrade '{targetType}' for '{profile.DisplayName}' (paid={paid}g, days=2, silentSleep={silentBeforeSleep}).", LogLevel.Info);
        return true;
    }

    public bool TryBuildRanchBuilding(GrownChildProfile profile, string kind, bool instantComplete, out string report)
    {
        return TryBuildRanchBuildingInternal(profile, kind, instantComplete, out _, out report);
    }

    private bool TryBuildRanchBuildingInternal(GrownChildProfile profile, string kind, bool instantComplete, out int paid, out string report)
    {
        paid = 0;
        report = string.Empty;
        if (!Context.IsMainPlayer || profile == null)
        {
            report = "Host-only operation.";
            return false;
        }

        var farm = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (farm == null || !farm.IsBuildableLocation())
        {
            report = "Territory location is not buildable.";
            return false;
        }

        bool isBarn = string.Equals(kind, "Barn", StringComparison.OrdinalIgnoreCase);
        string buildingType = isBarn ? "Barn" : "Coop";
        GetRanchFootprint(buildingType, out int footW, out int footH, out _, out _);

        var existing = isBarn ? FindOwnedBarn(profile) : FindOwnedCoop(profile);
        if (existing != null)
        {
            if (instantComplete && existing.daysOfConstructionLeft.Value > 0)
            {
                try
                {
                    existing.daysOfConstructionLeft.Value = 1;
                    existing.FinishConstruction();
                }
                catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
                if (existing.daysOfConstructionLeft.Value > 0)
                    existing.daysOfConstructionLeft.Value = 0;
                EnsureStarterAnimalsAndGrowth(profile, allowSpawnInitialStarters: true);
            }
            report = $"'{profile.DisplayName}' already owns a {buildingType} at ({existing.tileX.Value},{existing.tileY.Value}) [{existing.GetIndoorsName()}].";
            return true;
        }

        profile.Territory ??= new ChildTerritoryData();
        GetRanchBuildCostsAndShortfall(
            profile,
            buildingType,
            out int reqGold,
            out int reqWood,
            out int reqStone,
            out int missingGold,
            out int missingWood,
            out int missingStone);

        if (!instantComplete && (missingGold > 0 || missingWood > 0 || missingStone > 0))
        {
            report = $"Insufficient resources for {buildingType}: missing {FormatResourceList(missingGold, missingWood, missingStone)}.";
            return false;
        }

        Point buildTile = Point.Zero;
        bool usedCustomSpot = false;
        if (profile.PendingRanchTileX >= 0 && profile.PendingRanchTileY >= 0)
        {
            if (IsPlayerChosenRanchSpotBuildable(farm, profile.PendingRanchTileX, profile.PendingRanchTileY, footW, footH, out string rejectReason, profile))
            {
                buildTile = new Point(profile.PendingRanchTileX, profile.PendingRanchTileY);
                usedCustomSpot = true;
            }
            else
            {
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][Ranch] Chosen {buildingType} spot ({profile.PendingRanchTileX},{profile.PendingRanchTileY}) in {farm.NameOrUniqueName} rejected at build time: {rejectReason}. Falling back to auto-search.",
                    LogLevel.Warn);
            }
        }

        if (!usedCustomSpot)
        {
            if (GrownChildTerritoryHelper.HasColoredZones(profile, TerritoryColoredZone.KindRanch)
                && GrownChildEstateBuilderService.TryFindClearEstateSpot(farm, profile, footW, footH, out buildTile, preferredZoneKind: TerritoryColoredZone.KindRanch))
            {
                // v9.2.0 Placed cleanly inside the player's Amber Ranch zone
            }
            else if (isBarn && TryFindOrderedBarnSpotBesideCoop(farm, profile, footW, footH, out buildTile, ignoreCharactersAndAnimals: true))
            {
                // Tidy placement right beside the child's Coop (2-tile walkway, honoring all door/facade clearances!)
            }
            else if (profile.Territory != null && profile.Territory.HasBounds)
            {
                // v9.2.1 Never fall back outside assigned territory bounds or colored zones
                if (!GrownChildEstateBuilderService.TryFindClearEstateSpot(farm, profile, footW, footH, out buildTile, preferredZoneKind: TerritoryColoredZone.KindRanch))
                {
                    report = $"No clear {footW}x{footH + 1} patch found inside territory on {farm.NameOrUniqueName}.";
                    return false;
                }
            }
            else
            {
                Point anchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
                if (anchor == Point.Zero)
                {
                    anchor = Game1.currentLocation == farm
                        ? Game1.player.TilePoint
                        : (farm is Farm mainFarm
                            ? GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, Game1.player, null)
                            : new Point(Math.Max(8, (farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerWidth : 40) / 2),
                                        Math.Max(8, (farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerHeight : 40) / 2)));
                }

                if (!TryFindClearRanchSpot(farm, anchor, footW, footH, out buildTile, ignoreCharactersAndAnimals: true, profile: profile))
                {
                    report = $"No clear {footW}x{footH + 1} patch found in {farm.NameOrUniqueName} near ({anchor.X},{anchor.Y}).";
                    return false;
                }
            }
        }

        // Clear natural grass, weeds, twigs, small stones, and empty dirt under the footprint (matching Robin vanilla)
        ClearNaturalDebrisUnderRanchFootprint(farm, buildTile.X, buildTile.Y, footW, footH, creditBackpackProfile: null, ownerChildNpcId: profile.ChildNpcId);

        Building? b = Building.CreateInstanceFromId(buildingType, new Vector2(buildTile.X, buildTile.Y));
        if (b == null)
        {
            report = $"Building.CreateInstanceFromId(\"{buildingType}\") returned null.";
            return false;
        }

        // CRITICAL: Set parentLocationName BEFORE load() so updateInteriorWarps() knows the exact parent map.
        // v9.3.10 (B1): the child's works are deliberately decoupled from Robin's builder queue (never
        // NetWorldState.MarkUnderConstruction): they advance through vanilla Building.dayUpdate and never occupy
        // Robin, so the player's own CarpenterMenu orders are never blocked.
        b.parentLocationName.Value = farm.NameOrUniqueName;
        b.owner.Value = profile.OwnerFarmerId;
        b.daysOfConstructionLeft.Value = instantComplete ? 0 : 2;
        b.modData[RanchOwnerModDataKey] = profile.ChildNpcId;
        b.modData[RanchKindModDataKey] = buildingType;
        b.modData[GrownChildSitePlanner.SiteCheckedModDataKey] = "true";
        if (instantComplete || GrownChildLiveQaService.Instance.IsActive)
            b.modData[GrownChildLiveQaService.QaTempBuildingModDataKey] = "true";
        farm.buildings.Add(b);
        b.load();
        b.updateInteriorWarps();
        EvacuateEntitiesFromRanchFootprint(farm, buildTile.X, buildTile.Y, footW, footH);
        if (!instantComplete)
        {
            try { Game1.netWorldState.Value?.UpdateUnderConstruction(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Ranch] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
        }

        string indoorsName = b.GetIndoorsName() ?? string.Empty;
        if (!instantComplete)
        {
            paid = reqGold;
            profile.SavingsGold = Math.Max(0, profile.SavingsGold - reqGold);
            profile.Territory ??= new ChildTerritoryData();
            profile.Territory.WoodCount = Math.Max(0, profile.Territory.WoodCount - reqWood);
            profile.Territory.StoneCount = Math.Max(0, profile.Territory.StoneCount - reqStone);
            profile.Territory.NormalizeAndSanitize();
        }

        if (isBarn)
        {
            profile.AssignedBarnIndoorsName = indoorsName;
            profile.AssignedBarnTileX = b.tileX.Value;
            profile.AssignedBarnTileY = b.tileY.Value;
            profile.BarnTier = 1;
            profile.BarnRequested = true;
            if (instantComplete && profile.GrowthStage < 3)
                profile.GrowthStage = 3;
        }
        else
        {
            profile.AssignedCoopIndoorsName = indoorsName;
            profile.AssignedCoopTileX = b.tileX.Value;
            profile.AssignedCoopTileY = b.tileY.Value;
            profile.CoopTier = 1;
            profile.CoopRequested = true;
        }

        profile.PendingRanchTileX = -1;
        profile.PendingRanchTileY = -1;
        profile.RanchDeferredUntilTotalDay = 0;
        profile.PendingRanchPlacementReviewKind = buildingType;
        if (string.Equals(profile.PendingRobinErrandKind, buildingType, StringComparison.OrdinalIgnoreCase))
        {
            profile.PendingRobinErrandKind = string.Empty;
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
        }
        if (paid > 0)
        {
            GrownChildEconomyService.Instance.RecordLedgerTransaction(
                profile,
                -paid,
                "buy_upgrade",
                LedgerWords.Of(isBarn ? "grown_child.ledger.detail.barn" : "grown_child.ledger.detail.coop"),
                notifyParentIfSale: false);
        }
        else
        {
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }

        if (instantComplete)
        {
            EnsureStarterAnimalsAndGrowth(profile, allowSpawnInitialStarters: true);
        }

        report = $"Built vanilla {buildingType} for '{profile.DisplayName}' at ({b.tileX.Value},{b.tileY.Value}) [{indoorsName}], customSpot={usedCustomSpot}, daysLeft={b.daysOfConstructionLeft.Value}.";
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Starter Animals & Organic Growth inside Child's Own Coop / Barn
    // ─────────────────────────────────────────────────────────────────────────

    public static Point GetRanchAnchorTile(GrownChildProfile profile)
    {
        // Only anchor to Coop/Barn coordinates when that building physically stands in the child's current territory!
        if (TryResolveOwnedRanchBuilding(profile, "Coop", out _, out var coop, currentTerritoryOnly: true) && coop != null)
            return new Point(coop.tileX.Value + Math.Max(0, coop.humanDoor.X), coop.tileY.Value + Math.Max(0, coop.humanDoor.Y) + 1);
        if (TryResolveOwnedRanchBuilding(profile, "Barn", out _, out var barn, currentTerritoryOnly: true) && barn != null)
            return new Point(barn.tileX.Value + Math.Max(0, barn.humanDoor.X), barn.tileY.Value + Math.Max(0, barn.humanDoor.Y) + 1);
        Point territoryAnchor = GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
        return territoryAnchor != Point.Zero ? territoryAnchor : GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
    }

    internal void ClearRanchPlacementReviewFlag(GrownChildProfile profile, string kind)
    {
        if (profile == null)
            return;

        _reviewedRanchPlaceThisSession.Add($"{profile.ChildNpcId}:{kind}");
        profile.PendingRanchPlacementReviewKind = string.Empty;
        if (Context.IsMainPlayer)
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
        else
            ModEntry.MultiplayerSync?.SendChildIndependenceDecisionRequest(profile.ChildNpcId, "clear_ranch_place_review");
    }

    public static bool TryFindOrderedBarnSpotBesideCoop(
        GameLocation farm,
        GrownChildProfile? profile,
        int footW,
        int footH,
        out Point found,
        bool ignoreCharactersAndAnimals = true)
    {
        found = Point.Zero;
        if (farm == null || profile == null)
            return false;

        if (!TryResolveOwnedRanchBuilding(profile, "Coop", out var coopLoc, out var coop, currentTerritoryOnly: false)
            || coop == null
            || coopLoc == null
            || (!ReferenceEquals(coopLoc, farm)
                && !string.Equals(coopLoc.NameOrUniqueName, farm.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
            return false;

        int coopW = Math.Max(1, coop.tilesWide.Value);
        int coopH = Math.Max(1, coop.tilesHigh.Value);
        int alignedBottomY = coop.tileY.Value + coopH - footH;

        Point[] candidates =
        {
            // 1. Right of Coop (2-tile neat walkway, same top row)
            new Point(coop.tileX.Value + coopW + 2, coop.tileY.Value),
            // 2. Left of Coop (2-tile neat walkway, same top row)
            new Point(coop.tileX.Value - footW - 2, coop.tileY.Value),
            // 3. Right of Coop (aligned south door line)
            new Point(coop.tileX.Value + coopW + 2, alignedBottomY),
            // 4. Left of Coop (aligned south door line)
            new Point(coop.tileX.Value - footW - 2, alignedBottomY)
        };

        bool hasColoredOnFarm = string.Equals(farm.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
            && GrownChildTerritoryHelper.HasColoredZones(profile);
        var planner = new GrownChildSitePlanner(farm, profile, ignoreBuilding: null, ignoreCharactersAndAnimals);

        foreach (var cand in candidates)
        {
            // v9.4.1 Being next to the Coop is not enough: it must also be a place that bothers nobody
            if (!planner.IsGoodSite(cand, footW, footH))
                continue;

            if (!IsPatchClearForRanchBuilding(farm, cand.X, cand.Y, footW, footH, ignoreBuilding: null, ignoreCharactersAndAnimals, allowClearableNaturalDebris: true, ownerChildNpcId: profile.ChildNpcId))
                continue;

            Rectangle footRect = new(cand.X, cand.Y, footW, footH + 1);
            if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(farm.NameOrUniqueName, footRect, profile.ChildNpcId, out _))
                continue;

            bool blockedMargin = false;
            for (int dy = 0; dy < footH + 1 && !blockedMargin; dy++)
            {
                for (int dx = 0; dx < footW; dx++)
                {
                    if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, cand.X + dx, cand.Y + dy))
                    {
                        blockedMargin = true;
                        break;
                    }
                }
            }
            if (blockedMargin)
                continue;

            if (hasColoredOnFarm)
            {
                if (!GrownChildTerritoryHelper.IsRectInsideColoredZones(profile, null, cand.X, cand.Y, footW, footH + 1))
                    continue;
                bool touchesCrops = false;
                for (int dy = 0; dy < footH + 1 && !touchesCrops; dy++)
                {
                    for (int dx = 0; dx < footW; dx++)
                    {
                        if (GrownChildTerritoryHelper.IsTileInsideColoredZones(profile, TerritoryColoredZone.KindCrops, cand.X + dx, cand.Y + dy))
                        {
                            touchesCrops = true;
                            break;
                        }
                    }
                }
                if (touchesCrops)
                    continue;
            }
            else if (profile.Territory != null && profile.Territory.HasBounds)
            {
                bool allInside = true;
                for (int dy = 0; dy < footH + 1 && allInside; dy++)
                {
                    for (int dx = 0; dx < footW; dx++)
                    {
                        if (!GrownChildTerritoryHelper.IsTileInsideTerritory(profile, new Point(cand.X + dx, cand.Y + dy)))
                        {
                            allInside = false;
                            break;
                        }
                    }
                }
                if (!allInside)
                    continue;
            }

            found = cand;
            return true;
        }

        return false;
    }

    private static bool IsTileInExistingBuildingExclusionZone(
        GameLocation farm,
        int x,
        int y,
        Building? ignoreBuilding,
        out string blockReason)
    {
        blockReason = string.Empty;
        if (farm?.buildings == null || farm.buildings.Count == 0)
            return false;

        for (int i = 0; i < farm.buildings.Count; i++)
        {
            var existing = farm.buildings[i];
            if (existing == null || (ignoreBuilding != null && ReferenceEquals(existing, ignoreBuilding)))
                continue;

            int bx = existing.tileX.Value;
            int by = existing.tileY.Value;
            int bw = Math.Max(1, existing.tilesWide.Value);
            int bh = Math.Max(1, existing.tilesHigh.Value);

            // 1. Mandatory 4-tile south exclusion zone in front of EVERY existing building's humanDoor
            if (existing.humanDoor.Value.X >= 0 && existing.humanDoor.Value.Y >= 0)
            {
                int doorX = bx + existing.humanDoor.Value.X;
                int doorY = by + existing.humanDoor.Value.Y;
                if (x >= doorX - 1 && x <= doorX + 1 && y >= doorY + 1 && y <= doorY + 4)
                {
                    blockReason = $"door_clearance:{existing.buildingType.Value}({x},{y})";
                    return true;
                }
            }

            // 2. Mandatory 4-tile south exclusion zone in front of EVERY existing building's animalDoor
            if (existing.animalDoor.Value.X >= 0 && existing.animalDoor.Value.Y >= 0)
            {
                int aDoorX = bx + existing.animalDoor.Value.X;
                int aDoorY = by + existing.animalDoor.Value.Y;
                if (x >= aDoorX - 1 && x <= aDoorX + 1 && y >= aDoorY + 1 && y <= aDoorY + 4)
                {
                    blockReason = $"animal_door_clearance:{existing.buildingType.Value}({x},{y})";
                    return true;
                }
            }

            // 3. Protect ChildCottage / BigChildCottage south facade (at least 4 clear tiles south of entire cottage front
            //    so tall buildings like Barn/Coop never visually cover the Cottage!)
            if (GrownChildBuildingCatalogService.IsChildCottage(existing))
            {
                int cBottom = by + bh - 1;
                if (x >= bx - 1 && x <= bx + bw && y >= cBottom + 1 && y <= cBottom + 4)
                {
                    blockReason = $"cottage_facade_clearance({x},{y})";
                    return true;
                }
            }
        }

        return false;
    }

    public static bool TryFindClearRanchSpot(
        GameLocation farm,
        Point anchor,
        int footW,
        int footH,
        out Point found,
        bool ignoreCharactersAndAnimals = false,
        GrownChildProfile? profile = null)
    {
        found = Point.Zero;
        if (farm?.map?.Layers == null || farm.map.Layers.Count == 0)
            return false;

        // v9.4.1 Same tile rules as always, but the spot is chosen by the site planner (routes, lanes, roofs, gardens, rows)
        var planner = new GrownChildSitePlanner(farm, profile, ignoreBuilding: null, ignoreCharactersAndAnimals);
        return planner.TryPick(GrownChildSitePlanner.Around(anchor), footW, footH, anchor, accept: null, out found);
    }

    private static bool IsMapTileBuildableGround(GameLocation farm, int x, int y)
    {
        Vector2 tile = new(x, y);
        if (farm.isBuildable(tile))
            return true;

        // SDV 1.6 GameLocation.isBuildable() also returns false when a transient character/animal
        // or clearable natural debris (twig/stone/weed/empty dirt/wild sprout) occupies the tile.
        // Inspect the underlying static map properties directly (100% viewport-free) for strict 1-to-1 parity.
        if (farm.isWaterTile(x, y))
            return false;

        string? buildableProp = farm.doesTileHaveProperty(x, y, "Buildable", "Back");
        if (!string.IsNullOrWhiteSpace(buildableProp))
        {
            if (buildableProp.Equals("f", StringComparison.OrdinalIgnoreCase)
                || buildableProp.Equals("false", StringComparison.OrdinalIgnoreCase))
                return false;
            if (buildableProp.Equals("t", StringComparison.OrdinalIgnoreCase)
                || buildableProp.Equals("true", StringComparison.OrdinalIgnoreCase))
                return GrownChildMiniFarmService.IsTileLayersPassableViewportFree(farm, x, y);
        }

        string? noSpawn = farm.doesTileHaveProperty(x, y, "NoSpawn", "Back");
        if (string.Equals(noSpawn, "All", StringComparison.OrdinalIgnoreCase)
            || string.Equals(noSpawn, "Building", StringComparison.OrdinalIgnoreCase))
            return false;

        bool diggable = !string.IsNullOrWhiteSpace(farm.doesTileHaveProperty(x, y, "Diggable", "Back"));
        return diggable && GrownChildMiniFarmService.IsTileLayersPassableViewportFree(farm, x, y);
    }

    private static bool IsClearableRanchDebrisObject(GameLocation farm, Vector2 tile, StardewValley.Object obj)
    {
        if (obj == null)
            return false;
        // Single strict predicate on EVERY map (Farm, IslandWest, modded farms): natural weeds, twigs and plain stones only.
        // Never ore / gem / geode / mystic nodes, crafted stone, player objects or anything ever held in an inventory.
        return GrownChildMiniFarmService.IsClearableNaturalFarmDebris(farm, tile, obj, out _, out _);
    }

    private static bool IsClearableRanchTerrainFeature(StardewValley.TerrainFeatures.TerrainFeature tf, bool allowClearableNaturalDebris, string? ownerChildNpcId = null)
    {
        if (tf is StardewValley.TerrainFeatures.Grass)
            return true;
        if (!allowClearableNaturalDebris)
            return false;
        if (tf is StardewValley.TerrainFeatures.HoeDirt hd && hd.crop == null)
        {
            // v9.3.10 (B3): only the building child's OWN empty tilled soil may be cleared. Untagged soil was tilled (and
            // maybe fertilized) by the player, and soil tagged by another child belongs to that sibling: both are an
            // obstacle, so the builder picks another spot instead of destroying them.
            return !string.IsNullOrWhiteSpace(ownerChildNpcId)
                && hd.modData != null
                && hd.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? dirtOwner)
                && string.Equals(dirtOwner, ownerChildNpcId, StringComparison.OrdinalIgnoreCase);
        }
        // v9.3.10 (B3): tree seeds / saplings are never cleared (SDV 1.6 keeps no "planted by a player" flag on Tree, so a
        // player's sapling cannot be told apart from a wild seed): they are an obstacle like any grown tree.
        return false;
    }

    private static bool TryCheckSingleTileForRanchBuilding(
        GameLocation farm,
        int x,
        int y,
        bool isBuildingFootprint,
        Building? ignoreBuilding,
        bool ignoreCharactersAndAnimals,
        bool allowClearableNaturalDebris,
        out string blockReason,
        string? ownerChildNpcId = null)
    {
        blockReason = string.Empty;
        if (farm?.map?.Layers == null || farm.map.Layers.Count == 0)
        {
            blockReason = "map_not_loaded";
            return false;
        }

        int mapW = farm.map.Layers[0].LayerWidth;
        int mapH = farm.map.Layers[0].LayerHeight;
        if (x < 2 || y < 4 || x >= mapW - 2 || y >= mapH - 2)
        {
            blockReason = $"out_of_bounds({x},{y})";
            return false;
        }

        Vector2 tile = new(x, y);
        Building? existingBldg = farm.getBuildingAt(tile);
        bool occupiedByIgnored = existingBldg != null && ignoreBuilding != null && ReferenceEquals(existingBldg, ignoreBuilding);

        if (farm.isWaterTile(x, y))
        {
            blockReason = $"water({x},{y})";
            return false;
        }
        if (existingBldg != null && !occupiedByIgnored)
        {
            blockReason = $"building:{existingBldg.buildingType.Value}({x},{y})";
            return false;
        }
        if (isBuildingFootprint && IsTileInExistingBuildingExclusionZone(farm, x, y, ignoreBuilding, out string clearanceReason))
        {
            blockReason = clearanceReason;
            return false;
        }
        if (isBuildingFootprint && !occupiedByIgnored && !IsMapTileBuildableGround(farm, x, y))
        {
            blockReason = $"not_buildable_ground({x},{y})";
            return false;
        }
        if (!isBuildingFootprint && !occupiedByIgnored && !GrownChildMiniFarmService.IsTileLayersPassableViewportFree(farm, x, y))
        {
            blockReason = $"apron_impassable({x},{y})";
            return false;
        }

        if (farm.objects.TryGetValue(tile, out var obj) && obj != null)
        {
            if (!allowClearableNaturalDebris || !IsClearableRanchDebrisObject(farm, tile, obj))
            {
                blockReason = $"object:{obj.Name}({x},{y})";
                return false;
            }
        }

        if (farm.terrainFeatures.TryGetValue(tile, out var tf) && tf != null)
        {
            if (!IsClearableRanchTerrainFeature(tf, allowClearableNaturalDebris, ownerChildNpcId))
            {
                blockReason = $"terrain:{tf.GetType().Name}({x},{y})";
                return false;
            }
        }

        foreach (var clump in farm.resourceClumps)
        {
            if (clump != null && clump.occupiesTile(x, y))
            {
                blockReason = $"resource_clump({x},{y})";
                return false;
            }
        }

        Rectangle tileRect = new(x * 64, y * 64, 64, 64);
        foreach (var ltf in farm.largeTerrainFeatures)
        {
            if (ltf != null && ltf.getBoundingBox().Intersects(tileRect))
            {
                blockReason = $"large_terrain_feature({x},{y})";
                return false;
            }
        }

        if (farm.furniture != null && farm.furniture.Count > 0)
        {
            for (int i = 0; i < farm.furniture.Count; i++)
            {
                var furn = farm.furniture[i];
                if (furn != null && furn.GetBoundingBox().Intersects(tileRect))
                {
                    blockReason = $"furniture:{furn.Name}({x},{y})";
                    return false;
                }
            }
        }

        // v9.3.1 (P1-1): Never place or relocate a building on top of any standing farmer (SP or Co-op).
        if (isBuildingFootprint && farm.farmers != null && farm.farmers.Any())
        {
            foreach (var f in farm.farmers)
            {
                if (f != null && f.GetBoundingBox().Intersects(tileRect))
                {
                    blockReason = $"farmer:{f.Name}({x},{y})";
                    return false;
                }
            }
        }

        if (isBuildingFootprint && !ignoreCharactersAndAnimals)
        {
            if (farm.animals != null && farm.animals.Count() > 0)
            {
                foreach (var a in farm.animals.Values)
                {
                    // v9.3.1 (P3-18): Ignore animals belonging to the building being relocated (tucked indoors right before moving).
                    if (a != null && ignoreBuilding != null && ReferenceEquals(a.home, ignoreBuilding))
                        continue;
                    if (a != null && a.GetBoundingBox().Intersects(tileRect))
                    {
                        blockReason = $"animal:{a.Name}({x},{y})";
                        return false;
                    }
                }
            }
            if (farm.characters != null && farm.characters.Count > 0)
            {
                for (int i = 0; i < farm.characters.Count; i++)
                {
                    var c = farm.characters[i];
                    if (c != null && c.GetBoundingBox().Intersects(tileRect))
                    {
                        blockReason = $"npc:{c.Name}({x},{y})";
                        return false;
                    }
                }
            }
        }

        return true;
    }

    public static bool IsSingleTileClearForRanchBuilding(GameLocation farm, int x, int y, bool isBuildingFootprint, Building? ignoreBuilding = null, bool ignoreCharactersAndAnimals = false, bool allowClearableNaturalDebris = true, string? ownerChildNpcId = null)
    {
        return TryCheckSingleTileForRanchBuilding(
            farm, x, y, isBuildingFootprint, ignoreBuilding, ignoreCharactersAndAnimals, allowClearableNaturalDebris, out _, ownerChildNpcId);
    }

    public static bool IsPatchClearForRanchBuilding(GameLocation farm, int originX, int originY, int footW, int footH, Building? ignoreBuilding = null, bool ignoreCharactersAndAnimals = false, bool allowClearableNaturalDebris = true, string? ownerChildNpcId = null)
    {
        for (int x = originX; x < originX + footW; x++)
        {
            for (int y = originY; y < originY + footH + 1; y++)
            {
                bool isBuildingFootprint = y < originY + footH;
                if (!TryCheckSingleTileForRanchBuilding(farm, x, y, isBuildingFootprint, ignoreBuilding, ignoreCharactersAndAnimals, allowClearableNaturalDebris, out _, ownerChildNpcId))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Build-time validator for a spot already chosen by the player in GrownChildRanchPlacementMenu:
    /// uses the exact same ground, safety-margin &amp; sibling rules as the aerial camera (1-to-1 parity), ignoring
    /// transient NPCs/animals and clearable natural debris, and returning the exact blocking reason if rejected.
    /// </summary>
    private static bool IsPlayerChosenRanchSpotBuildable(GameLocation farm, int originX, int originY, int footW, int footH, out string rejectReason, GrownChildProfile? profile = null)
    {
        rejectReason = string.Empty;
        if (profile != null && GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(
            farm.NameOrUniqueName, new Rectangle(originX, originY, footW, footH + 1), profile.ChildNpcId, out _))
        {
            rejectReason = $"sibling_territory({originX},{originY})";
            return false;
        }

        for (int x = originX; x < originX + footW; x++)
        {
            for (int y = originY; y < originY + footH + 1; y++)
            {
                if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(farm, profile, x, y))
                {
                    rejectReason = $"entrance_safety_margin({x},{y})";
                    return false;
                }
                if (y < originY + footH)
                {
                    if (!TryCheckSingleTileForRanchBuilding(
                        farm, x, y,
                        isBuildingFootprint: true,
                        ignoreBuilding: null,
                        ignoreCharactersAndAnimals: true,
                        allowClearableNaturalDebris: true,
                        out rejectReason,
                        ownerChildNpcId: profile?.ChildNpcId))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    internal static void ClearNaturalDebrisUnderRanchFootprint(GameLocation farm, int originX, int originY, int footW, int footH, GrownChildProfile? creditBackpackProfile = null, string? ownerChildNpcId = null)
    {
        string? effectiveOwner = ownerChildNpcId ?? creditBackpackProfile?.ChildNpcId;
        int wood = 0, stone = 0, fiber = 0;
        for (int gx = originX; gx < originX + footW; gx++)
        {
            for (int gy = originY; gy < originY + footH + 1; gy++)
            {
                Vector2 gTile = new(gx, gy);
                bool inFootprint = gy < originY + footH;

                if (farm.terrainFeatures.TryGetValue(gTile, out var tf) && tf != null)
                {
                    if (inFootprint && IsClearableRanchTerrainFeature(tf, allowClearableNaturalDebris: true, effectiveOwner))
                    {
                        farm.terrainFeatures.Remove(gTile);
                    }
                }

                if (farm.objects.TryGetValue(gTile, out var obj) && obj != null
                    && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(farm, gTile, obj, out bool isTwig, out bool isStone))
                {
                    farm.objects.Remove(gTile);
                    if (isTwig) wood += 1;
                    else if (isStone) stone += 2;
                    else fiber += 1;
                }
            }
        }

        // v8.4.0: the child who prepares their own build site keeps the cleared materials in the Backpack
        if (creditBackpackProfile != null)
        {
            if (wood > 0) creditBackpackProfile.AddMaterialToBackpack(GrownChildProfile.MaterialWood, wood);
            if (stone > 0) creditBackpackProfile.AddMaterialToBackpack(GrownChildProfile.MaterialStone, stone);
            if (fiber > 0) creditBackpackProfile.AddMaterialToBackpack(GrownChildProfile.MaterialFiber, fiber);
        }
    }

    internal static void EvacuateEntitiesFromRanchFootprint(GameLocation farm, int originX, int originY, int footW, int footH)
    {
        Rectangle footRect = new(originX * 64, originY * 64, footW * 64, footH * 64);
        Point safeExit = new(originX + footW / 2, originY + footH);

        if (farm.characters != null)
        {
            for (int i = 0; i < farm.characters.Count; i++)
            {
                var c = farm.characters[i];
                if (c == null || !c.GetBoundingBox().Intersects(footRect))
                    continue;
                Point dest = NpcActionExecutor.GetAdjacentWalkableTile(farm, safeExit, safeExit, c);
                if (dest == Point.Zero) dest = safeExit;
                c.setTileLocation(dest.ToVector2());
            }
        }

        if (farm.animals != null && farm.animals.Count() > 0)
        {
            Rectangle footprintTiles = new(originX, originY, footW, footH);
            foreach (var a in farm.animals.Values)
            {
                if (a == null || !a.GetBoundingBox().Intersects(footRect))
                    continue;
                // v9.3.1 (P3-18): Validate animal evacuation tile instead of blind (safeExit.X, safeExit.Y + 1).
                Point dest = NpcActionExecutor.GetAdjacentWalkableTile(farm, safeExit, safeExit, npc: null);
                if (dest == Point.Zero || footprintTiles.Contains(dest))
                    dest = safeExit;
                a.Position = new Vector2(dest.X * 64f, dest.Y * 64f);
            }
        }
    }
}
