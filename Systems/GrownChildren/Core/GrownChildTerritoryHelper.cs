using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Read-only, viewport-free descriptor of a candidate outdoor map where an independent grown child
/// can establish or expand their territory (main Farm, Ginger Island West, or modded buildable outdoor maps).
/// </summary>
public sealed class TerritoryLocationCandidate
{
    public string LocationName { get; init; } = "Farm";
    public string DisplayLabel { get; init; } = "Farm";
    public bool IsBuildable { get; init; } = true;
    public bool UsesExistingHouse { get; init; } = false;
    public bool IsGingerIsland { get; init; } = false;
    public bool IsMainFarm { get; init; } = false;
}

/// <summary>
/// Safe, viewport-free, read-only territory resolver for multi-farm grown child expansion (v8.4.0+).
/// Works uniformly with vanilla Farm, Ginger Island West, and any external mod's buildable outdoor maps
/// without hardcoding mod IDs.
/// </summary>
public static class GrownChildTerritoryHelper
{
    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> can perform outdoor/indoor mini-farming work
    /// (via Farmer vocation, Act 3 multitask capability <c>"farming"</c>, or as an automatic tropical-farming
    /// fallback when an independent Rancher lives on a non-buildable territory such as IslandWest).
    /// </summary>
    public static bool CanPerformFarming(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        if (profile.IsExpansionActive)
        {
            if (profile.Territory.HasTask("farming"))
                return true;
            // QA Fix B (Q17): the non-buildable Rancher orchard (incl. the liquidated Caretaker) keeps working once the
            // Act 3 expansion is active, live and offscreen alike, unless the parent explicitly disabled farming.
            if (profile.Territory.IsTaskDisabled("farming"))
                return false;
        }
        else if (profile.IsFarmer)
            return true;
        if (profile.IsRancher && profile.IsIndependent)
        {
            var terrLoc = ResolveTerritoryLocation(profile);
            if (terrLoc != null && !terrLoc.IsBuildableLocation())
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> is cleared to till, plant, and shop for seeds
    /// (Farmer after answering the farm-zone prompt, Act 3 multitask farming, or an independent Rancher
    /// using the tropical farming fallback on a non-buildable territory such as IslandWest).
    /// </summary>
    public static bool IsFarmingWorkUnlocked(GrownChildProfile? profile)
    {
        if (profile == null || !CanPerformFarming(profile))
            return false;
        if (profile.FarmZonePrompted || profile.IsExpansionActive)
            return true;
        if (profile.IsRancher && profile.IsIndependent)
        {
            var terrLoc = ResolveTerritoryLocation(profile);
            if (terrLoc != null && !terrLoc.IsBuildableLocation())
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> can perform fishing work
    /// (either via Fisher vocation or via Act 3 multitask capability <c>"fishing"</c>).
    /// </summary>
    public static bool CanPerformFishing(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        if (profile.IsExpansionActive)
            return profile.Territory.HasTask("fishing");
        return profile.IsFisher;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> can perform ranching care &amp; animal collection
    /// (via Rancher vocation unless toggled off in Act 3, or via Act 3 multitask capability <c>"ranching"</c>).
    /// </summary>
    public static bool CanPerformRanching(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        if (profile.IsExpansionActive)
            return profile.Territory.HasTask("ranching");
        return profile.IsRancher;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> can gather controlled wood/stone/fiber
    /// via Act 3 multitask capability <c>"forestry"</c>.
    /// </summary>
    public static bool CanPerformForestry(GrownChildProfile? profile)
    {
        return profile != null
            && profile.IsExpansionActive
            && profile.Territory.HasTask("forestry");
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> can harvest their own artisan machines
    /// via Act 3 multitask capability <c>"artisan"</c> or via v9.1.0 non-buildable Artisan Workshop mode.
    /// </summary>
    public static bool CanPerformArtisan(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        if (profile.IsExpansionActive)
        {
            if (profile.Territory.HasTask("artisan"))
                return true;
            // QA Fix B (Q17): the Artisan Workshop keeps running after the Act 3 expansion unlocks (live and offscreen
            // parity), unless the parent explicitly disabled the artisan task.
            if (profile.Territory.IsTaskDisabled("artisan"))
                return false;
        }
        return GrownChildRanchService.IsArtisanWorkshopMode(profile);
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="profile"/> can harvest their own Fish Ponds
    /// via Act 3 multitask capability <c>"fish_pond"</c>.
    /// </summary>
    public static bool CanPerformFishPond(GrownChildProfile? profile)
    {
        return profile != null
            && profile.IsExpansionActive
            && profile.Territory.HasTask("fish_pond");
    }

    /// <summary>
    /// Returns <c>true</c> if any online player is currently inside <paramref name="loc"/>.
    /// Used by the 60 FPS dual engine to decide real-time physics vs. 10-minute batch simulation.
    /// </summary>
    public static bool HasAnyOnlineFarmerInLocation(GameLocation? loc)
    {
        if (loc == null)
            return false;

        string targetName = loc.NameOrUniqueName ?? string.Empty;
        foreach (var farmer in Game1.getOnlineFarmers())
        {
            if (farmer?.currentLocation == null)
                continue;
            if (ReferenceEquals(farmer.currentLocation, loc))
                return true;
            if (!string.IsNullOrWhiteSpace(targetName)
                && string.Equals(farmer.currentLocation.NameOrUniqueName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if any online player is currently inside <paramref name="terrLoc"/>,
    /// the child's home interior (<see cref="GrownChildProfile.AssignedCottageIndoorsName"/>),
    /// or any owned estate building interior listed in <see cref="ChildTerritoryData.OwnedEstateBuildingIds"/>.
    /// </summary>
    public static bool HasAnyOnlineFarmerInTerritoryOrHome(GrownChildProfile? profile, GameLocation? terrLoc)
    {
        if (HasAnyOnlineFarmerInLocation(terrLoc))
            return true;

        if (profile == null)
            return false;

        string? cottageIndoors = profile.AssignedCottageIndoorsName;
        string? coopIndoors = profile.AssignedCoopIndoorsName;
        string? barnIndoors = profile.AssignedBarnIndoorsName;
        var ownedBuildings = profile.Territory?.OwnedEstateBuildingIds;

        foreach (var farmer in Game1.getOnlineFarmers())
        {
            var curLoc = farmer?.currentLocation;
            if (curLoc == null)
                continue;

            string curName = curLoc.NameOrUniqueName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(cottageIndoors)
                && string.Equals(curName, cottageIndoors, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(coopIndoors)
                && string.Equals(curName, coopIndoors, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(barnIndoors)
                && string.Equals(curName, barnIndoors, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (ownedBuildings != null && ownedBuildings.Count > 0 && !string.IsNullOrWhiteSpace(curName))
            {
                for (int i = 0; i < ownedBuildings.Count; i++)
                {
                    if (string.Equals(curName, ownedBuildings[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="obj"/> is a child-owned BigCraftable machine
    /// tagged with either <see cref="GrownChildMiniFarmService.MiniFarmOwnerModDataKey"/>
    /// or <see cref="GrownChildRanchService.RanchOwnerModDataKey"/> for <paramref name="childNpcId"/>.
    /// </summary>
    public static bool IsChildOwnedMachine(StardewValley.Object? obj, string? childNpcId)
    {
        if (obj == null || !obj.bigCraftable.Value || obj.modData == null || string.IsNullOrWhiteSpace(childNpcId))
            return false;

        if (obj.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? mfOwner)
            && string.Equals(mfOwner, childNpcId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (obj.modData.TryGetValue(GrownChildRanchService.RanchOwnerModDataKey, out string? ranchOwner)
            && string.Equals(ranchOwner, childNpcId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="loc"/> is an all-season/tropical territory
    /// (such as Ginger Island West) where crops never wither on season change and grow year-round.
    /// </summary>
    public static bool IsAllSeasonTerritory(GameLocation? loc)
    {
        return loc != null
            && (loc.InIslandContext()
                || string.Equals(loc.NameOrUniqueName, "IslandWest", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolves the active <see cref="GameLocation"/> for <paramref name="profile"/>'s territory,
    /// safely falling back to <see cref="Game1.getFarm"/> if the saved location is unavailable.
    /// </summary>
    public static GameLocation? ResolveTerritoryLocation(GrownChildProfile? profile)
    {
        string targetName = profile?.EffectiveTerritoryLocationName ?? "Farm";
        if (!string.IsNullOrWhiteSpace(targetName))
        {
            var resolved = Game1.getLocationFromName(targetName);
            if (resolved != null)
                return resolved;
        }

        return Game1.getFarm();
    }

    /// <summary>
    /// Returns all currently eligible outdoor territory destinations:
    /// 1. Main "Farm" (always first).
    /// 2. Any additional buildable outdoor maps discovered dynamically in <see cref="Game1.locations"/>,
    ///    deduplicated and sorted alphabetically (supports Grampleton Fields, Ferngill Republic Frontier,
    ///    Summit Farm, East Scarp, etc. without hardcoding mod IDs).
    /// 3. "IslandWest" when present in <see cref="Game1.locations"/> and the island farmhouse is unlocked
    ///    (<c>Island_UpgradeHouse</c>), automatically marking <c>UsesExistingHouse = !islandWest.IsBuildableLocation()</c>.
    /// </summary>
    public static List<TerritoryLocationCandidate> GetAvailableTerritoryLocations()
    {
        var result = new List<TerritoryLocationCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Main Farm is always first
        var farm = Game1.getFarm();
        string farmLabel = ResolveLocationDisplayLabel(farm, "Farm");
        result.Add(new TerritoryLocationCandidate
        {
            LocationName = "Farm",
            DisplayLabel = farmLabel,
            IsBuildable = true,
            UsesExistingHouse = false,
            IsGingerIsland = false,
            IsMainFarm = true
        });
        seen.Add("Farm");

        // 2. Dynamically discovered additional buildable outdoor maps (sorted alphabetically)
        var extraCandidates = new List<TerritoryLocationCandidate>();
        GameLocation? islandWestLoc = null;

        if (Game1.locations != null)
        {
            for (int i = 0; i < Game1.locations.Count; i++)
            {
                var loc = Game1.locations[i];
                if (loc == null)
                    continue;

                string locName = loc.NameOrUniqueName;
                if (string.IsNullOrWhiteSpace(locName))
                    continue;

                if (string.Equals(locName, "IslandWest", StringComparison.OrdinalIgnoreCase))
                {
                    islandWestLoc = loc;
                    continue;
                }

                if (seen.Contains(locName))
                    continue;

                if (!loc.IsOutdoors || !loc.IsBuildableLocation())
                    continue;

                seen.Add(locName);
                extraCandidates.Add(new TerritoryLocationCandidate
                {
                    LocationName = locName,
                    DisplayLabel = ResolveLocationDisplayLabel(loc, locName),
                    IsBuildable = true,
                    UsesExistingHouse = false,
                    IsGingerIsland = false,
                    IsMainFarm = false
                });
            }
        }

        extraCandidates.Sort((a, b) =>
        {
            int byLabel = string.Compare(a.DisplayLabel, b.DisplayLabel, StringComparison.OrdinalIgnoreCase);
            return byLabel != 0
                ? byLabel
                : string.Compare(a.LocationName, b.LocationName, StringComparison.OrdinalIgnoreCase);
        });
        result.AddRange(extraCandidates);

        // 3. Ginger Island West (requires Island_UpgradeHouse mail on MasterPlayer)
        islandWestLoc ??= Game1.getLocationFromName("IslandWest");
        bool islandHouseUnlocked = Game1.MasterPlayer?.hasOrWillReceiveMail("Island_UpgradeHouse") == true;
        if (islandWestLoc != null && islandHouseUnlocked && seen.Add("IslandWest"))
        {
            bool islandBuildable = islandWestLoc.IsBuildableLocation();
            result.Add(new TerritoryLocationCandidate
            {
                LocationName = "IslandWest",
                DisplayLabel = ResolveLocationDisplayLabel(islandWestLoc, "IslandWest"),
                IsBuildable = islandBuildable,
                UsesExistingHouse = !islandBuildable,
                IsGingerIsland = true,
                IsMainFarm = false
            });
        }

        return result;
    }

    /// <summary>
    /// v8.4.0 Act 3 expansion destinations, ordered: main <c>Farm</c> (always first), then every other persistent
    /// outdoor map that is buildable, a (modded) <see cref="Farm"/> subclass, or farm-type (<c>IsFarm</c>, worked with
    /// <c>Buildable=False</c> like IslandWest) with a loaded map, sorted by label,
    /// and finally <c>IslandWest</c> only when it is truly reachable (<c>willyBoatFixed</c> + <c>Island_Turtle</c> on the Host).
    /// Excludes Valley Dreams tour maps, temporary/event maps, mines, volcano, interiors, structures and greenhouses.
    /// Read-only and viewport-free; allocates only when called (menu open / host validation), never per frame.
    /// </summary>
    public static List<TerritoryLocationCandidate> GetUnlockedExpansionLocations(Farmer? owner = null)
    {
        var result = new List<TerritoryLocationCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Farm" };
        HashSet<string> occupied = CollectOccupiedTerritoryMaps();

        result.Add(new TerritoryLocationCandidate
        {
            LocationName = "Farm",
            DisplayLabel = ResolveLocationDisplayLabel(Game1.getFarm(), "Farm"),
            IsBuildable = true,
            IsMainFarm = true
        });

        var extras = new List<TerritoryLocationCandidate>();
        GameLocation? islandWest = null;
        if (Game1.locations != null)
        {
            for (int i = 0; i < Game1.locations.Count; i++)
            {
                var loc = Game1.locations[i];
                string? name = loc?.NameOrUniqueName;
                if (loc == null || string.IsNullOrWhiteSpace(name))
                    continue;

                if (string.Equals(name, "IslandWest", StringComparison.OrdinalIgnoreCase))
                {
                    islandWest = loc;
                    continue;
                }

                if (seen.Contains(name) || !IsEligibleExpansionMap(loc, name))
                    continue;
                // v9.0.0 Hotfix: extra (modded) maps are offered only once the owner or the Host physically visited
                // them (still locked behind rocks / quests otherwise). Maps already hosting a territory stay valid.
                if (!occupied.Contains(name) && !HasPlayerVisitedLocation(loc, owner))
                    continue;

                seen.Add(name);
                extras.Add(new TerritoryLocationCandidate
                {
                    LocationName = name,
                    DisplayLabel = ResolveLocationDisplayLabel(loc, name),
                    IsBuildable = loc.IsBuildableLocation()
                });
            }
        }

        extras.Sort((a, b) =>
        {
            int byLabel = string.Compare(a.DisplayLabel, b.DisplayLabel, StringComparison.OrdinalIgnoreCase);
            return byLabel != 0 ? byLabel : string.Compare(a.LocationName, b.LocationName, StringComparison.OrdinalIgnoreCase);
        });
        result.AddRange(extras);

        islandWest ??= Game1.getLocationFromName("IslandWest");
        var master = Game1.MasterPlayer;
        bool islandReachable = (master != null
                && master.hasOrWillReceiveMail("willyBoatFixed")
                && master.hasOrWillReceiveMail("Island_Turtle"))
            || (islandWest != null && HasPlayerVisitedLocation(islandWest, owner))
            || occupied.Contains("IslandWest");
        if (islandWest?.map != null && islandReachable && seen.Add("IslandWest"))
        {
            result.Add(new TerritoryLocationCandidate
            {
                LocationName = "IslandWest",
                DisplayLabel = ResolveLocationDisplayLabel(islandWest, "IslandWest"),
                IsBuildable = islandWest.IsBuildableLocation(),
                IsGingerIsland = true
            });
        }

        return result;
    }

    /// <summary>True when <paramref name="locationName"/> is one of <see cref="GetUnlockedExpansionLocations"/> (host validation).</summary>
    public static bool IsUnlockedExpansionLocation(string? locationName, Farmer? owner = null)
    {
        if (string.IsNullOrWhiteSpace(locationName))
            return false;
        var list = GetUnlockedExpansionLocations(owner);
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].LocationName, locationName.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// v9.0.0 Hotfix: true when the owner farmer or the Host has physically stepped on <paramref name="loc"/> at least
    /// once (vanilla <c>Farmer.locationsVisited</c>, synced in Co-op), matched by <c>Name</c> and <c>NameOrUniqueName</c>.
    /// </summary>
    public static bool HasPlayerVisitedLocation(GameLocation? loc, Farmer? owner)
    {
        if (loc == null)
            return false;
        string name = loc.Name ?? string.Empty;
        string unique = loc.NameOrUniqueName ?? string.Empty;
        return FarmerVisited(owner, name, unique) || FarmerVisited(Game1.MasterPlayer, name, unique);
    }

    private static bool FarmerVisited(Farmer? farmer, string name, string unique)
    {
        var visited = farmer?.locationsVisited;
        if (visited == null)
            return false;
        return (name.Length > 0 && visited.Contains(name))
            || (unique.Length > 0 && visited.Contains(unique));
    }

    /// <summary>Maps that already host a child's territory (grandfathered: never revoked by the visit filter).</summary>
    private static HashSet<string> CollectOccupiedTerritoryMaps()
    {
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            string? terrName = p?.Territory?.LocationName;
            if (!string.IsNullOrWhiteSpace(terrName))
                occupied.Add(terrName.Trim());
        }
        return occupied;
    }

    /// <summary>
    /// Tile rule for marking an expansion zone in the aerial camera: natural obstacles (trees, stumps, logs, boulders,
    /// stones, twigs, weeds, grass) are ALLOWED because the child clears them later; water, cliffs / map walls and other
    /// non-walkable map tiles, any building footprint, and warp / door tiles are rejected. Viewport-free, 0 allocations.
    /// </summary>
    public static bool IsExpansionZoneTileAssignable(GameLocation? loc, int x, int y)
    {
        if (loc == null)
            return false;
        if (loc.isWaterTile(x, y))
            return false;
        if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, x, y))
            return false;
        if (loc.getBuildingAt(new Vector2(x, y)) != null)
            return false;
        return !IsWarpOrDoorTile(loc, x, y);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v8.4.0 Real home relocation: generic existing-home detector (no mod-specific ids)
    // ─────────────────────────────────────────────────────────────────────────

    private static readonly string[] HomeNameHints = { "FarmHouse", "House", "Cabin", "Cottage", "Home" };
    private static readonly string[] NonHomeNameHints = { "Shop", "Store", "Mart", "Mine", "Cave", "Greenhouse", "Saloon", "Temp", "Tunnel", "Sewer", "Shed", "Barn", "Coop" };

    /// <summary>
    /// Finds an existing, habitable home interior reachable from <paramref name="destLoc"/>:
    /// IslandWest -> IslandFarmHouse (when unlocked), otherwise any persistent indoor map targeted by one of the map's
    /// warps / doors whose name or class looks like a house (FarmHouse / House / Cabin / Cottage / Home), that is not a
    /// player home (<see cref="FarmHouse"/> / Cabin), not a shop / mine / cave / greenhouse / temporary map, not a villager's
    /// home (Data/Characters) and not already the home of another grown child. The door closest to
    /// <paramref name="preferNearTile"/> wins. Host-side resolution only (allocates; never per frame).
    /// </summary>
    public static bool TryFindExistingHomeInterior(
        GameLocation? destLoc,
        string? excludeChildNpcId,
        Point preferNearTile,
        out string interiorName,
        out Point exteriorDoorTile)
    {
        interiorName = string.Empty;
        exteriorDoorTile = Point.Zero;
        if (destLoc == null || !destLoc.IsOutdoors)
            return false;

        string destName = destLoc.NameOrUniqueName ?? string.Empty;
        if (string.Equals(destName, "IslandWest", StringComparison.OrdinalIgnoreCase))
        {
            if (Game1.getLocationFromName("IslandFarmHouse") == null
                || Game1.MasterPlayer?.hasOrWillReceiveMail("Island_UpgradeHouse") != true
                || IsHomeOfAnotherChild("IslandFarmHouse", excludeChildNpcId))
                return false;
            interiorName = "IslandFarmHouse";
            exteriorDoorTile = ResolveDoorStandTile(destLoc, "IslandFarmHouse", new Point(77, 41));
            return true;
        }

        float bestDistSq = float.MaxValue;
        Vector2 prefer = preferNearTile.ToVector2();
        string bestName = string.Empty;
        Point bestTile = Point.Zero;

        void Consider(string? targetName, Point triggerTile)
        {
            if (string.IsNullOrWhiteSpace(targetName) || !IsHabitableExistingHome(targetName, excludeChildNpcId))
                return;
            float dSq = Vector2.DistanceSquared(prefer, triggerTile.ToVector2());
            if (dSq >= bestDistSq)
                return;
            bestDistSq = dSq;
            bestName = Game1.getLocationFromName(targetName)?.NameOrUniqueName ?? targetName;
            bestTile = triggerTile;
        }

        if (destLoc.warps != null)
        {
            for (int i = 0; i < destLoc.warps.Count; i++)
            {
                var w = destLoc.warps[i];
                if (w != null)
                    Consider(w.TargetName, new Point(w.X, w.Y));
            }
        }
        if (destLoc.doors != null)
        {
            foreach (var kv in destLoc.doors.Pairs)
                Consider(kv.Value, kv.Key);
        }

        if (string.IsNullOrWhiteSpace(bestName))
            return false;

        interiorName = bestName;
        exteriorDoorTile = ResolveDoorStandTile(destLoc, bestName, bestTile);
        return true;
    }

    private static bool IsHabitableExistingHome(string targetName, string? excludeChildNpcId)
    {
        var target = Game1.getLocationFromName(targetName);
        if (target == null || target.IsOutdoors || target.map == null)
            return false;
        // Player homes / cabins and engine-special interiors are never taken over
        if (target is StardewValley.Locations.FarmHouse || target.IsGreenhouse
            || target is StardewValley.Locations.MineShaft || target is StardewValley.Locations.VolcanoDungeon)
            return false;
        // Persistent world map only (building interiors and temporary maps are not in Game1.locations)
        if (Game1.locations == null || !Game1.locations.Contains(target))
            return false;

        string name = target.NameOrUniqueName ?? targetName;
        string typeName = target.GetType().Name;
        for (int i = 0; i < NonHomeNameHints.Length; i++)
        {
            if (name.Contains(NonHomeNameHints[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }
        bool looksLikeHome = target is StardewValley.Locations.IslandFarmHouse;
        for (int i = 0; !looksLikeHome && i < HomeNameHints.Length; i++)
        {
            looksLikeHome = name.Contains(HomeNameHints[i], StringComparison.OrdinalIgnoreCase)
                || typeName.Contains(HomeNameHints[i], StringComparison.OrdinalIgnoreCase);
        }
        if (!looksLikeHome)
            return false;

        return !IsVillagerHome(name) && !IsHomeOfAnotherChild(name, excludeChildNpcId);
    }

    private static bool IsVillagerHome(string locationName)
    {
        if (Game1.characterData == null)
            return false;
        foreach (var kv in Game1.characterData)
        {
            var homes = kv.Value?.Home;
            if (homes == null)
                continue;
            for (int i = 0; i < homes.Count; i++)
            {
                if (string.Equals(homes[i]?.Location, locationName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static bool IsHomeOfAnotherChild(string interiorName, string? excludeChildNpcId)
    {
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            if (p == null || !p.IsIndependent
                || string.Equals(p.ChildNpcId, excludeChildNpcId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(p.AssignedCottageIndoorsName, interiorName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Walkable tile just outside the warp / door leading from <paramref name="exteriorLoc"/> into <paramref name="interiorName"/>.</summary>
    public static Point ResolveDoorStandTile(GameLocation exteriorLoc, string interiorName, Point fallbackTrigger)
    {
        Point trigger = fallbackTrigger;
        if (exteriorLoc.warps != null)
        {
            for (int i = 0; i < exteriorLoc.warps.Count; i++)
            {
                var w = exteriorLoc.warps[i];
                if (w != null && string.Equals(w.TargetName, interiorName, StringComparison.OrdinalIgnoreCase))
                {
                    trigger = new Point(w.X, w.Y);
                    break;
                }
            }
        }

        Point[] candidates =
        {
            new(trigger.X, trigger.Y + 1),
            new(trigger.X, trigger.Y + 2),
            new(trigger.X - 1, trigger.Y + 1),
            new(trigger.X + 1, trigger.Y + 1),
            trigger
        };
        for (int i = 0; i < candidates.Length; i++)
        {
            Point c = candidates[i];
            if (!IsWarpOrDoorTile(exteriorLoc, c.X, c.Y)
                && GrownChildMiniFarmService.IsLocationTileStaticPassable(exteriorLoc, c.X, c.Y, null, allowFarmGrassAndFlatDirt: true))
                return c;
        }
        return new Point(trigger.X, trigger.Y + 1);
    }

    /// <summary>
    /// Outdoor map where the child's HOME door is (may differ from the territory where they work):
    /// existing house -> <c>HomeExteriorLocationName</c> (IslandFarmHouse -> IslandWest), cottage -> its building's map,
    /// still living with the parent -> "Farm".
    /// </summary>
    public static string ResolveHomeExteriorLocationName(GrownChildProfile? profile)
    {
        if (profile == null)
            return "Farm";
        if (profile.Territory?.UsesExistingHouse == true)
        {
            if (!string.IsNullOrWhiteSpace(profile.Territory.HomeExteriorLocationName))
                return profile.Territory.HomeExteriorLocationName;
            return string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase)
                ? "IslandWest"
                : profile.EffectiveTerritoryLocationName;
        }
        if (profile.IsIndependent)
        {
            GrownChildIndependenceService.FindAssignedCottageBuildingWithLocation(profile, out var cottageLoc);
            if (!string.IsNullOrWhiteSpace(cottageLoc?.NameOrUniqueName))
                return cottageLoc.NameOrUniqueName;
            return profile.EffectiveTerritoryLocationName;
        }
        return "Farm";
    }

    /// <summary>True when the home door lies on the same map the child works on (commute-free day).</summary>
    public static bool IsHomeExteriorOnTerritory(GrownChildProfile? profile)
    {
        if (profile == null)
            return false;
        if (profile.Territory?.UsesExistingHouse == true || !profile.IsIndependent)
            return string.Equals(ResolveHomeExteriorLocationName(profile), profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase);

        // Cottage: scan only the territory map's buildings (0 allocations; called from work ticks)
        string cottageName = profile.AssignedCottageIndoorsName ?? string.Empty;
        var terrLoc = ResolveTerritoryLocation(profile);
        if (terrLoc?.buildings == null || cottageName.Length == 0)
            return false;
        foreach (var b in terrLoc.buildings)
        {
            if (b != null && string.Equals(b.GetIndoorsName(), cottageName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>True when (x, y) is a map warp or door tile of <paramref name="loc"/>. 0 allocations.</summary>
    public static bool IsWarpOrDoorTile(GameLocation? loc, int x, int y)
    {
        if (loc == null)
            return false;
        if (loc.warps != null)
        {
            for (int i = 0; i < loc.warps.Count; i++)
            {
                var w = loc.warps[i];
                if (w != null && w.X == x && w.Y == y)
                    return true;
            }
        }
        return loc.doors != null && loc.doors.ContainsKey(new Point(x, y));
    }

    private static bool IsEligibleExpansionMap(GameLocation loc, string name)
        => ClassifyExpansionMap(loc, name, out _);

    /// <summary>
    /// Generic expansion-map rule (no mod-specific ids): persistent outdoor maps with a loaded map that are either
    /// buildable (Robin works there) or farm-type (<c>IsFarm</c>, e.g. modded fields / vineyards). Farm-type maps that
    /// are not buildable behave like IslandWest (<c>Buildable=False</c>): zone clearing, crops, foraging, fishing and
    /// machines, but no Robin construction. <paramref name="reason"/> explains exclusions for diagnostics.
    /// </summary>
    public static bool ClassifyExpansionMap(GameLocation loc, string name, out string reason)
    {
        reason = "OK";
        if (loc.map == null) { reason = "NoMapLoaded"; return false; }
        if (!loc.IsOutdoors) { reason = "Interior"; return false; }
        if (loc.isStructure.Value) { reason = "Structure"; return false; }
        if (loc.IsGreenhouse) { reason = "Greenhouse"; return false; }
        if (loc is StardewValley.Locations.MineShaft || loc is StardewValley.Locations.VolcanoDungeon
            || name.StartsWith("UndergroundMine", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase))
        { reason = "MineOrVolcano"; return false; }
        if (name.StartsWith("ValleyDreams_Tour", StringComparison.OrdinalIgnoreCase)) { reason = "TourMap"; return false; }
        if (name.StartsWith("Temp", StringComparison.OrdinalIgnoreCase)) { reason = "Temporary"; return false; }
        if (loc is Farm || loc.IsFarm || loc.IsBuildableLocation())
            return true;
        reason = "NotBuildableNorFarm";
        return false;
    }

    /// <summary>
    /// QA diagnostics for <c>vb_gc_territory list all</c>: every loaded outdoor map that is buildable, farm-type,
    /// or whose name looks farm-like, with Buildable / IsFarm / Included and the exclusion reason. Console only.
    /// </summary>
    public static List<string> BuildExpansionMapDiagnostics()
    {
        var lines = new List<string>();
        if (Game1.locations == null)
            return lines;

        var included = GetUnlockedExpansionLocations();
        for (int i = 0; i < Game1.locations.Count; i++)
        {
            var loc = Game1.locations[i];
            string? name = loc?.NameOrUniqueName;
            if (loc == null || string.IsNullOrWhiteSpace(name) || !loc.IsOutdoors)
                continue;

            bool looksFarmLike = name.Contains("Farm", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Field", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Vineyard", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Garden", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Island", StringComparison.OrdinalIgnoreCase);
            bool buildable = loc.IsBuildableLocation();
            if (!buildable && !loc.IsFarm && !looksFarmLike)
                continue;

            bool isIncluded = false;
            for (int k = 0; k < included.Count; k++)
            {
                if (string.Equals(included[k].LocationName, name, StringComparison.OrdinalIgnoreCase))
                {
                    isIncluded = true;
                    break;
                }
            }

            string reason;
            if (isIncluded)
                reason = "OK";
            else if (string.Equals(name, "IslandWest", StringComparison.OrdinalIgnoreCase))
                reason = "IslandLocked (needs willyBoatFixed + Island_Turtle, or a visit)";
            else if (ClassifyExpansionMap(loc, name, out reason) && !HasPlayerVisitedLocation(loc, null))
                reason = "not_visited_yet";

            lines.Add($"{name} ('{ResolveLocationDisplayLabel(loc, name)}') | Buildable={buildable} | IsFarm={loc.IsFarm} | Included={isIncluded}{(isIncluded ? string.Empty : $" | Reason={reason}")}");
        }
        return lines;
    }

    /// <summary>
    /// Checks whether <paramref name="candidateRect"/> on <paramref name="locationName"/> overlaps
    /// any sibling's assigned territory bounds on the same map.
    /// </summary>
    public static bool DoesRectOverlapAnySiblingTerritory(
        string? locationName,
        Rectangle candidateRect,
        string? excludeChildNpcId,
        out string? conflictingChildName)
    {
        conflictingChildName = null;
        if (candidateRect == Rectangle.Empty || candidateRect.Width <= 0 || candidateRect.Height <= 0)
            return false;

        string targetLoc = string.IsNullOrWhiteSpace(locationName) ? "Farm" : locationName.Trim();
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var other = profiles[i];
            if (other == null)
                continue;

            if (!string.IsNullOrWhiteSpace(excludeChildNpcId)
                && string.Equals(other.ChildNpcId, excludeChildNpcId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(other.EffectiveTerritoryLocationName, targetLoc, StringComparison.OrdinalIgnoreCase))
                continue;

            if (other.Territory == null || !other.Territory.HasBounds)
                continue;

            Rectangle otherRect = other.Territory.GetBoundsRect();
            if (otherRect != Rectangle.Empty && otherRect.Intersects(candidateRect))
            {
                conflictingChildName = !string.IsNullOrWhiteSpace(other.DisplayName)
                    ? other.DisplayName
                    : other.ChildNpcId;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// v9.0 Host revalidation: true when <paramref name="rect"/> on <paramref name="locationName"/> overlaps another
    /// child's territory bounds OR custom mini-farm zone on the same map. Allocation-free (plain for loop, no LINQ).
    /// </summary>
    public static bool DoesRectOverlapAnyOtherChildZone(
        string? locationName,
        Rectangle rect,
        string? excludeChildId,
        out string conflictingChildName)
    {
        conflictingChildName = string.Empty;
        if (rect == Rectangle.Empty || rect.Width <= 0 || rect.Height <= 0)
            return false;

        string targetLoc = string.IsNullOrWhiteSpace(locationName) ? "Farm" : locationName.Trim();
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var other = profiles[i];
            if (other == null
                || (!string.IsNullOrWhiteSpace(excludeChildId)
                    && string.Equals(other.ChildNpcId, excludeChildId, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!string.Equals(other.EffectiveTerritoryLocationName, targetLoc, StringComparison.OrdinalIgnoreCase))
                continue;

            Rectangle otherBounds = other.Territory != null && other.Territory.HasBounds
                ? other.Territory.GetBoundsRect()
                : Rectangle.Empty;
            Rectangle otherZone = other.GetCustomMiniFarmRect();
            if ((otherBounds != Rectangle.Empty && otherBounds.Intersects(rect))
                || (otherZone != Rectangle.Empty && otherZone.Intersects(rect)))
            {
                conflictingChildName = !string.IsNullOrWhiteSpace(other.DisplayName) ? other.DisplayName : other.ChildNpcId;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="tile"/> lies inside <paramref name="profile"/>'s assigned
    /// territory bounds, or if no restricted bounds are configured (<c>!HasBounds</c>).
    /// </summary>
    public static bool IsTileInsideTerritory(GrownChildProfile? profile, Point tile)
    {
        if (profile?.Territory == null || !profile.Territory.HasBounds)
            return true;

        return profile.Territory.GetBoundsRect().Contains(tile);
    }

    /// <summary>
    /// Player-facing map label: the localized DisplayName when it is real, otherwise a cleaned raw id
    /// ("(no translation:X)" -> X; "Custom_GrampletonFields_Small" -> "Grampleton Fields Small").
    /// </summary>
    public static string ResolveLocationDisplayLabel(GameLocation? loc, string fallbackName)
    {
        if (loc != null)
        {
            try
            {
                string display = loc.DisplayName;
                if (!string.IsNullOrWhiteSpace(display))
                    return CleanRawLocationLabel(display.Trim());
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Territory] DisplayName unavailable for '{loc.NameOrUniqueName}': {ex.Message}", StardewModdingAPI.LogLevel.Trace);
            }

            if (!string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
                return CleanRawLocationLabel(loc.NameOrUniqueName.Trim());
        }

        return string.IsNullOrWhiteSpace(fallbackName) ? "Farm" : CleanRawLocationLabel(fallbackName.Trim());
    }

    /// <summary>
    /// Turns raw / untranslated map ids into readable labels. Real display names (spaces, no '_' / "Custom_" /
    /// translation marker) are returned unchanged.
    /// </summary>
    internal static string CleanRawLocationLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return label ?? string.Empty;
        // Cached: some callers draw the label every frame (0 allocations after the first call per label)
        if (_cleanLabelCache.TryGetValue(label, out string? cached))
            return cached;
        if (_cleanLabelCache.Count > 256)
            _cleanLabelCache.Clear();
        string result = CleanRawLocationLabelUncached(label);
        _cleanLabelCache[label] = result;
        return result;
    }

    private static readonly Dictionary<string, string> _cleanLabelCache = new(StringComparer.Ordinal);

    internal static void ClearLabelCache() => _cleanLabelCache.Clear();

    private static string CleanRawLocationLabelUncached(string label)
    {
        string s = label.Trim();
        const string noTranslation = "(no translation:";
        if (s.StartsWith(noTranslation, StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(noTranslation.Length).TrimEnd(')').Trim();
            // Keys like "Strings\\Locations:Custom_Town_East" -> keep the last segment
            int sep = Math.Max(s.LastIndexOf(':'), Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/')));
            if (sep >= 0 && sep < s.Length - 1)
                s = s.Substring(sep + 1);
        }

        bool looksRaw = s.IndexOf('_') >= 0
            || s.StartsWith("Custom", StringComparison.Ordinal)
            || (s.IndexOf(' ') < 0 && HasInnerCapital(s));
        if (!looksRaw)
            return s;

        if (s.StartsWith("Custom_", StringComparison.OrdinalIgnoreCase))
            s = s.Substring("Custom_".Length);

        var sb = new System.Text.StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '_' || c == '-' || c == '.')
            {
                if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                    sb.Append(' ');
                continue;
            }
            if (i > 0 && sb.Length > 0 && sb[sb.Length - 1] != ' ')
            {
                char prev = s[i - 1];
                bool nextIsLower = i + 1 < s.Length && char.IsLower(s[i + 1]);
                // "TownEast" -> "Town East", "IslandWest2" -> "Island West 2", "ABCHouse" -> "ABC House"
                if ((char.IsUpper(c) && (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextIsLower)))
                    || (char.IsDigit(c) && char.IsLetter(prev)))
                    sb.Append(' ');
            }
            sb.Append(c);
        }

        string cleaned = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? label.Trim() : cleaned;
    }

    private static bool HasInnerCapital(string s)
    {
        for (int i = 1; i < s.Length; i++)
        {
            if (char.IsUpper(s[i]) && char.IsLower(s[i - 1]))
                return true;
        }
        return false;
    }
}
