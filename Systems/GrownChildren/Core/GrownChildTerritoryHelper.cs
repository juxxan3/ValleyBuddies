using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;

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
    /// <summary>
    /// v9.5.0 (M-06/M-07): a residual warp of a grown child or partner is only allowed when NO online farmer (host or any
    /// farmhand) is on the source map nor on the destination map, so nobody can ever see the NPC vanish or pop in.
    /// </summary>
    public static bool IsWarpUnobserved(GameLocation? from, GameLocation? to)
    {
        return !HasAnyOnlineFarmerInLocation(from) && !HasAnyOnlineFarmerInLocation(to);
    }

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
    public static List<TerritoryLocationCandidate> GetAvailableTerritoryLocations(string? forChildNpcId = null)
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
        bool islandWestBuildable = islandWestLoc?.IsBuildableLocation() == true;
        // v9.3.10 (A3f): a non-buildable IslandWest only offers the island house, which is never shared by two siblings
        bool islandHouseTaken = !islandWestBuildable && IsHomeOfAnotherChild("IslandFarmHouse", forChildNpcId);
        if (islandWestLoc != null && islandHouseUnlocked && !islandHouseTaken && seen.Add("IslandWest"))
        {
            bool islandBuildable = islandWestBuildable;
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

    internal static bool IsHomeOfAnotherChild(string interiorName, string? excludeChildNpcId)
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
    /// v9.2.1 Returns the effective territory rectangles for <paramref name="profile"/>:
    /// individual <see cref="ChildTerritoryData.ColoredZones"/> when present, otherwise legacy
    /// <see cref="ChildTerritoryData.GetBoundsRect"/>, plus <see cref="GrownChildProfile.GetCustomMiniFarmRect"/>
    /// when <paramref name="includeCustomMiniFarm"/> is true.
    /// </summary>
    public static List<Rectangle> GetEffectiveTerritoryRects(GrownChildProfile? profile, bool includeCustomMiniFarm = true)
    {
        var rects = new List<Rectangle>(4);
        if (profile == null)
            return rects;

        if (profile.Territory != null)
        {
            if (HasColoredZones(profile))
            {
                var zones = profile.Territory.ColoredZones;
                if (zones != null)
                {
                    for (int i = 0; i < zones.Count; i++)
                    {
                        var z = zones[i];
                        if (z == null || z.Width <= 0 || z.Height <= 0)
                            continue;
                        rects.Add(z.ToRectangle());
                    }
                }
            }
            else if (profile.Territory.HasBounds)
            {
                Rectangle bounds = profile.Territory.GetBoundsRect();
                if (bounds != Rectangle.Empty)
                    rects.Add(bounds);
            }
        }

        if (includeCustomMiniFarm && profile.HasCustomMiniFarmZone)
        {
            Rectangle customRect = profile.GetCustomMiniFarmRect();
            if (customRect != Rectangle.Empty)
                rects.Add(customRect);
        }

        return rects;
    }

    internal static bool DoesProfileEffectiveTerritoryIntersect(GrownChildProfile? other, Rectangle candidateRect, bool includeCustomMiniFarm)
    {
        if (other == null || candidateRect == Rectangle.Empty || candidateRect.Width <= 0 || candidateRect.Height <= 0)
            return false;

        if (other.Territory != null)
        {
            if (HasColoredZones(other))
            {
                var zones = other.Territory.ColoredZones;
                if (zones != null)
                {
                    for (int i = 0; i < zones.Count; i++)
                    {
                        var z = zones[i];
                        if (z == null || z.Width <= 0 || z.Height <= 0)
                            continue;
                        if (z.ToRectangle().Intersects(candidateRect))
                            return true;
                    }
                }
            }
            else if (other.Territory.HasBounds)
            {
                Rectangle otherBounds = other.Territory.GetBoundsRect();
                if (otherBounds != Rectangle.Empty && otherBounds.Intersects(candidateRect))
                    return true;
            }
        }

        if (includeCustomMiniFarm && other.HasCustomMiniFarmZone)
        {
            Rectangle otherZone = other.GetCustomMiniFarmRect();
            if (otherZone != Rectangle.Empty && otherZone.Intersects(candidateRect))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Checks whether <paramref name="candidateRect"/> on <paramref name="locationName"/> overlaps
    /// any sibling's assigned territory (zone-by-zone when colored zones are present, or legacy Bounds + custom mini-farm)
    /// on the same map. Allocation-free.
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

            if (DoesProfileEffectiveTerritoryIntersect(other, candidateRect, includeCustomMiniFarm: true))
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
    /// v9.0/v9.2.1 Host revalidation: true when <paramref name="rect"/> on <paramref name="locationName"/> overlaps another
    /// child's individual colored zones, legacy territory bounds, OR custom mini-farm zone on the same map. Allocation-free.
    /// </summary>
    public static bool DoesRectOverlapAnyOtherChildZone(
        string? locationName,
        Rectangle rect,
        string? excludeChildId,
        out string conflictingChildName)
    {
        if (DoesRectOverlapAnySiblingTerritory(locationName, rect, excludeChildId, out string? conflict))
        {
            conflictingChildName = conflict ?? string.Empty;
            return true;
        }
        conflictingChildName = string.Empty;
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

    // ─────────────────────────────────────────────────────────────────────────
    // v9.2.0 Multi-Zone Colored Territory Helpers
    // ─────────────────────────────────────────────────────────────────────────

    public static List<TerritoryColoredZone> GetColoredZones(GrownChildProfile? profile, string? kind = null)
    {
        var result = new List<TerritoryColoredZone>();
        var list = profile?.Territory?.ColoredZones;
        if (list == null || list.Count == 0)
            return result;

        string? normKind = string.IsNullOrWhiteSpace(kind) ? null : TerritoryColoredZone.NormalizeKind(kind);
        for (int i = 0; i < list.Count; i++)
        {
            var z = list[i];
            if (z == null || z.Width <= 0 || z.Height <= 0)
                continue;
            if (normKind == null || string.Equals(z.Kind, normKind, StringComparison.OrdinalIgnoreCase))
                result.Add(z);
        }
        return result;
    }

    public static bool HasColoredZones(GrownChildProfile? profile, string? kind = null)
    {
        var list = profile?.Territory?.ColoredZones;
        if (list == null || list.Count == 0)
            return false;

        string? normKind = string.IsNullOrWhiteSpace(kind) ? null : TerritoryColoredZone.NormalizeKind(kind);
        for (int i = 0; i < list.Count; i++)
        {
            var z = list[i];
            if (z == null || z.Width <= 0 || z.Height <= 0)
                continue;
            if (normKind == null || string.Equals(z.Kind, normKind, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsTileInsideColoredZones(GrownChildProfile? profile, string? kind, int tx, int ty)
    {
        var list = profile?.Territory?.ColoredZones;
        if (list == null || list.Count == 0)
            return false;

        string? normKind = string.IsNullOrWhiteSpace(kind) ? null : TerritoryColoredZone.NormalizeKind(kind);
        for (int i = 0; i < list.Count; i++)
        {
            var z = list[i];
            if (z == null || z.Width <= 0 || z.Height <= 0)
                continue;
            if (normKind != null && !string.Equals(z.Kind, normKind, StringComparison.OrdinalIgnoreCase))
                continue;
            if (tx >= z.X && ty >= z.Y && tx < z.X + z.Width && ty < z.Y + z.Height)
                return true;
        }
        return false;
    }

    public static bool IsRectInsideColoredZones(GrownChildProfile? profile, string? kind, Rectangle rect)
        => IsRectInsideColoredZones(profile, kind, rect.X, rect.Y, rect.Width, rect.Height);

    public static bool IsRectInsideColoredZones(GrownChildProfile? profile, string? kind, int originX, int originY, int width, int height)
    {
        if (width <= 0 || height <= 0 || !HasColoredZones(profile, kind))
            return false;

        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
            {
                if (!IsTileInsideColoredZones(profile, kind, originX + dx, originY + dy))
                    return false;
            }
        }
        return true;
    }

    public static Rectangle ComputeBoundingRect(IReadOnlyList<TerritoryColoredZone>? zones)
    {
        if (zones == null || zones.Count == 0)
            return Rectangle.Empty;

        int minX = int.MaxValue;
        int minY = int.MaxValue;
        int maxX = int.MinValue;
        int maxY = int.MinValue;
        bool any = false;

        for (int i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            if (z == null || z.X < 0 || z.Y < 0 || z.Width <= 0 || z.Height <= 0)
                continue;
            any = true;
            if (z.X < minX) minX = z.X;
            if (z.Y < minY) minY = z.Y;
            if (z.X + z.Width > maxX) maxX = z.X + z.Width;
            if (z.Y + z.Height > maxY) maxY = z.Y + z.Height;
        }

        return any && maxX > minX && maxY > minY
            ? new Rectangle(minX, minY, maxX - minX, maxY - minY)
            : Rectangle.Empty;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.2.0 House Entrance & Mailbox Safety Margin
    // ─────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, (int Fingerprint, List<Point> Tiles)> s_mailboxTilesCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] MailboxLayerNames = { "Buildings", "Buildings2", "Back" };

    /// <summary>
    /// v9.3.1 (P1-2): Zero-allocation O(N_buildings) fingerprint of every building's footprint and position on
    /// <paramref name="loc"/> (including main FarmHouse). Automatically invalidates cached BFS reachability and
    /// mailbox tiles when a Co-op Farmhand or third-party mod moves a building in-place without triggering
    /// local CarpenterMenu / BuildingListChanged events.
    /// </summary>
    private static int ComputeBuildingsFingerprint(GameLocation? loc)
    {
        if (loc == null)
            return 0;

        unchecked
        {
            int hash = 17;
            if (loc.buildings != null)
            {
                int count = loc.buildings.Count;
                hash = hash * 31 + count;
                for (int i = 0; i < count; i++)
                {
                    var b = loc.buildings[i];
                    if (b == null)
                        continue;
                    hash = hash * 31 + b.tileX.Value;
                    hash = hash * 31 + b.tileY.Value;
                    hash = hash * 31 + b.tilesWide.Value;
                    hash = hash * 31 + b.tilesHigh.Value;
                }
            }

            if (loc is Farm mainFarm && mainFarm.GetMainFarmHouse() is { } mainHouse)
            {
                hash = hash * 31 + mainHouse.tileX.Value;
                hash = hash * 31 + mainHouse.tileY.Value;
                hash = hash * 31 + mainHouse.tilesWide.Value;
                hash = hash * 31 + mainHouse.tilesHigh.Value;
            }

            if (loc.resourceClumps != null)
            {
                int rcCount = loc.resourceClumps.Count;
                hash = hash * 31 + rcCount;
                for (int i = 0; i < rcCount; i++)
                {
                    var rc = loc.resourceClumps[i];
                    if (rc == null) continue;
                    hash = hash * 31 + (int)rc.Tile.X;
                    hash = hash * 31 + (int)rc.Tile.Y;
                }
            }

            if (loc.largeTerrainFeatures != null)
            {
                hash = hash * 31 + loc.largeTerrainFeatures.Count;
            }

            return hash;
        }
    }

    private static List<Point> GetMailboxTilesForLocation(GameLocation? loc)
    {
        if (loc == null || string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
            return new List<Point>(0);

        string key = loc.NameOrUniqueName;
        int fp = ComputeBuildingsFingerprint(loc);
        if (s_mailboxTilesCache.TryGetValue(key, out var cached) && cached.Fingerprint == fp)
            return cached.Tiles;

        var result = new List<Point>(4);
        var seen = new HashSet<Point>();

        void AddUnique(Point pt)
        {
            if (pt != Point.Zero && seen.Add(pt))
                result.Add(pt);
        }

        try
        {
            // 1. SDV 1.6 Farm main mailbox (FarmHouse is a Building in 1.6, no longer on map Buildings layer)
            if (loc is Farm mainFarm)
            {
                AddUnique(mainFarm.GetMainMailboxPosition());
            }

            // 2. SDV 1.6 Building ActionTiles (FarmHouse, Co-op Cabins, modded habitable buildings)
            if (loc.buildings != null)
            {
                for (int i = 0; i < loc.buildings.Count; i++)
                {
                    var b = loc.buildings[i];
                    var actionTiles = b?.GetData()?.ActionTiles;
                    if (b == null || actionTiles == null || actionTiles.Count == 0)
                        continue;

                    for (int j = 0; j < actionTiles.Count; j++)
                    {
                        var at = actionTiles[j];
                        if (at != null && !string.IsNullOrEmpty(at.Action)
                            && at.Action.Contains("Mailbox", StringComparison.OrdinalIgnoreCase))
                        {
                            AddUnique(new Point(b.tileX.Value + at.Tile.X, b.tileY.Value + at.Tile.Y));
                        }
                    }
                }
            }

            // 3. Map tile properties across Buildings, Buildings2, and Back (Action / TouchAction) for modded maps
            if (loc.map != null)
            {
                for (int li = 0; li < MailboxLayerNames.Length; li++)
                {
                    string layerName = MailboxLayerNames[li];
                    var layer = loc.map.GetLayer(layerName);
                    if (layer == null)
                        continue;

                    for (int y = 0; y < layer.LayerHeight; y++)
                    {
                        for (int x = 0; x < layer.LayerWidth; x++)
                        {
                            string? act = loc.doesTileHaveProperty(x, y, "Action", layerName);
                            if (!string.IsNullOrEmpty(act) && act.Contains("Mailbox", StringComparison.OrdinalIgnoreCase))
                            {
                                AddUnique(new Point(x, y));
                                continue;
                            }
                            string? touchAct = loc.doesTileHaveProperty(x, y, "TouchAction", layerName);
                            if (!string.IsNullOrEmpty(touchAct) && touchAct.Contains("Mailbox", StringComparison.OrdinalIgnoreCase))
                            {
                                AddUnique(new Point(x, y));
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            GrownChildDiag.Ignored("TerritoryMailbox", ex);
        }

        if (s_mailboxTilesCache.Count > 32)
            s_mailboxTilesCache.Clear();
        s_mailboxTilesCache[key] = (fp, result);
        return result;
    }

    /// <summary>
    /// Returns true when <c>(tx, ty)</c> lies inside the automatic safety margin in front of the child's house
    /// exterior door (<c>doorX +/- 1, doorY..doorY+2</c>) or immediately around a Mailbox tile on <paramref name="loc"/>.
    /// Prevents crops, sprinklers, machines, buildings, and signboards from ever blocking the house entrance.
    /// </summary>
    public static bool IsTileInHouseEntranceSafetyMargin(GameLocation? loc, GrownChildProfile? profile, int tx, int ty)
    {
        if (loc == null)
            return false;

        if (profile != null && IsHomeExteriorOnLocation(profile, loc))
        {
            Point door = GrownChildIndependenceService.GetFixedCottageDoorExteriorTile(profile);
            if (door != Point.Zero && Math.Abs(tx - door.X) <= 1 && ty >= door.Y && ty <= door.Y + 2)
                return true;
        }

        if (loc is Farm mainFarm)
        {
            Point mainDoor = mainFarm.GetMainFarmHouseEntry();
            if (mainDoor != Point.Zero && Math.Abs(tx - mainDoor.X) <= 1 && ty >= mainDoor.Y && ty <= mainDoor.Y + 2)
                return true;
        }

        var mailboxes = GetMailboxTilesForLocation(loc);
        for (int i = 0; i < mailboxes.Count; i++)
        {
            Point mb = mailboxes[i];
            if (Math.Abs(tx - mb.X) <= 1 && Math.Abs(ty - mb.Y) <= 1)
                return true;
        }

        return false;
    }

    public static bool IsHomeExteriorOnLocation(GrownChildProfile? profile, GameLocation? loc)
    {
        if (profile == null || loc == null)
            return false;
        string homeExt = ResolveHomeExteriorLocationName(profile);
        return !string.IsNullOrWhiteSpace(homeExt)
            && !string.IsNullOrWhiteSpace(loc.NameOrUniqueName)
            && string.Equals(homeExt, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Computes the small list of house-door and mailbox safety-margin rectangles on <paramref name="loc"/>
    /// (called once on aerial menu open / layout, never per frame).
    /// </summary>
    public static List<Rectangle> GetHouseEntranceSafetyRects(GameLocation? loc, GrownChildProfile? profile)
    {
        var rects = new List<Rectangle>(4);
        if (loc == null)
            return rects;

        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 80;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 65;

        void AddClamped(int x, int y, int w, int h)
        {
            int x1 = Math.Clamp(x, 0, Math.Max(0, mapW - 1));
            int y1 = Math.Clamp(y, 0, Math.Max(0, mapH - 1));
            int x2 = Math.Clamp(x + w, x1, mapW);
            int y2 = Math.Clamp(y + h, y1, mapH);
            if (x2 > x1 && y2 > y1)
            {
                var r = new Rectangle(x1, y1, x2 - x1, y2 - y1);
                if (!rects.Contains(r))
                    rects.Add(r);
            }
        }

        if (profile != null && IsHomeExteriorOnLocation(profile, loc))
        {
            Point door = GrownChildIndependenceService.GetFixedCottageDoorExteriorTile(profile);
            if (door != Point.Zero)
                AddClamped(door.X - 1, door.Y, 3, 3);
        }
        else if (profile != null
            && TryFindExistingHomeInterior(loc, profile.ChildNpcId, Point.Zero, out _, out Point existingDoor)
            && existingDoor != Point.Zero)
        {
            // Relocation preview onto a map with an existing habitable house: show its door safety margin
            AddClamped(existingDoor.X - 1, existingDoor.Y, 3, 3);
        }

        if (loc is Farm mainFarm)
        {
            Point mainDoor = mainFarm.GetMainFarmHouseEntry();
            if (mainDoor != Point.Zero)
                AddClamped(mainDoor.X - 1, mainDoor.Y, 3, 3);
        }

        var mailboxes = GetMailboxTilesForLocation(loc);
        for (int i = 0; i < mailboxes.Count; i++)
            AddClamped(mailboxes[i].X - 1, mailboxes[i].Y - 1, 3, 3);

        return rects;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.2.0/v9.2.1 Cached BFS Walkable Reachability Map (Cliff / Border Hard-Block)
    // ─────────────────────────────────────────────────────────────────────────

    private const int MaxBfsVisitedTiles = 65536;
    private const int MaxIndoorBfsVisitedTiles = 8192;
    private static readonly Dictionary<(string LocKey, Point Anchor), (int Fingerprint, HashSet<Point> Tiles)> s_reachabilityCache = new();
    private static readonly Dictionary<string, HashSet<Point>> s_indoorReachableCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (string LocName, Point LastTile, int ConsecutiveStrikes)> s_offReachableRescueStrikes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Point[] BfsCardinalOffsets = { new(0, 1), new(1, 0), new(-1, 0), new(0, -1) };

    internal static void InvalidateReachabilityCache(string? locationName = null)
    {
        if (string.IsNullOrWhiteSpace(locationName))
        {
            s_reachabilityCache.Clear();
            s_indoorReachableCache.Clear();
            s_mailboxTilesCache.Clear();
            s_offReachableRescueStrikes.Clear();
            return;
        }

        string trimmed = locationName.Trim();
        s_mailboxTilesCache.Remove(trimmed);
        s_indoorReachableCache.Remove(trimmed);

        string clean = trimmed.ToLowerInvariant();
        List<(string, Point)>? toRemove = null;
        foreach (var key in s_reachabilityCache.Keys)
        {
            if (string.Equals(key.LocKey, clean, StringComparison.OrdinalIgnoreCase))
            {
                toRemove ??= new List<(string, Point)>();
                toRemove.Add(key);
            }
        }
        if (toRemove != null)
        {
            for (int i = 0; i < toRemove.Count; i++)
                s_reachabilityCache.Remove(toRemove[i]);
        }
    }

    internal static void ClearAllStaticCaches()
    {
        _cleanLabelCache.Clear();
        s_mailboxTilesCache.Clear();
        s_reachabilityCache.Clear();
        s_indoorReachableCache.Clear();
        s_offReachableRescueStrikes.Clear();
    }

    /// <summary>
    /// v9.3.3 True when tile <c>(x, y)</c> intersects any <see cref="StardewValley.TerrainFeatures.LargeTerrainFeature"/>
    /// (<c>Bush</c>) bounding box or any <see cref="StardewValley.TerrainFeatures.ResourceClump"/> (2x2) footprint.
    /// Viewport-free, zero allocations.
    /// </summary>
    public static bool IsBlockedByLargeFeatureOrClump(GameLocation? loc, int x, int y)
    {
        if (loc == null)
            return false;

        Rectangle tileRect = new(x * 64, y * 64, 64, 64);

        if (loc.resourceClumps != null && loc.resourceClumps.Count > 0)
        {
            for (int i = 0; i < loc.resourceClumps.Count; i++)
            {
                var rc = loc.resourceClumps[i];
                if (rc != null && (rc.occupiesTile(x, y) || rc.getBoundingBox().Intersects(tileRect)))
                    return true;
            }
        }

        if (loc.largeTerrainFeatures != null && loc.largeTerrainFeatures.Count > 0)
        {
            for (int i = 0; i < loc.largeTerrainFeatures.Count; i++)
            {
                var ltf = loc.largeTerrainFeatures[i];
                if (ltf != null && ltf.getBoundingBox().Intersects(tileRect))
                    return true;
            }
        }

        return false;
    }

    private static HashSet<Point>? BuildBlockedLargeFeaturesAndClumpsSet(GameLocation loc, int mapW, int mapH)
    {
        HashSet<Point>? blocked = null;

        if (loc.resourceClumps != null && loc.resourceClumps.Count > 0)
        {
            for (int i = 0; i < loc.resourceClumps.Count; i++)
            {
                var rc = loc.resourceClumps[i];
                if (rc == null)
                    continue;
                int x0 = (int)rc.Tile.X;
                int y0 = (int)rc.Tile.Y;
                int w = Math.Max(1, rc.width.Value);
                int h = Math.Max(1, rc.height.Value);
                for (int dy = 0; dy < h; dy++)
                {
                    for (int dx = 0; dx < w; dx++)
                    {
                        int tx = x0 + dx;
                        int ty = y0 + dy;
                        if (tx >= 0 && ty >= 0 && tx < mapW && ty < mapH)
                        {
                            blocked ??= new HashSet<Point>(64);
                            blocked.Add(new Point(tx, ty));
                        }
                    }
                }
                Rectangle bb = rc.getBoundingBox();
                if (bb.Width > 0 && bb.Height > 0)
                {
                    int minTx = Math.Max(0, bb.Left / 64);
                    int maxTx = Math.Min(mapW - 1, (bb.Right - 1) / 64);
                    int minTy = Math.Max(0, bb.Top / 64);
                    int maxTy = Math.Min(mapH - 1, (bb.Bottom - 1) / 64);
                    for (int ty = minTy; ty <= maxTy; ty++)
                    {
                        for (int tx = minTx; tx <= maxTx; tx++)
                        {
                            if (bb.Intersects(new Rectangle(tx * 64, ty * 64, 64, 64)))
                            {
                                blocked ??= new HashSet<Point>(64);
                                blocked.Add(new Point(tx, ty));
                            }
                        }
                    }
                }
            }
        }

        if (loc.largeTerrainFeatures != null && loc.largeTerrainFeatures.Count > 0)
        {
            for (int i = 0; i < loc.largeTerrainFeatures.Count; i++)
            {
                var ltf = loc.largeTerrainFeatures[i];
                if (ltf == null)
                    continue;
                Rectangle bb = ltf.getBoundingBox();
                if (bb.Width <= 0 || bb.Height <= 0)
                    continue;
                int minTx = Math.Max(0, bb.Left / 64);
                int maxTx = Math.Min(mapW - 1, (bb.Right - 1) / 64);
                int minTy = Math.Max(0, bb.Top / 64);
                int maxTy = Math.Min(mapH - 1, (bb.Bottom - 1) / 64);
                for (int ty = minTy; ty <= maxTy; ty++)
                {
                    for (int tx = minTx; tx <= maxTx; tx++)
                    {
                        if (bb.Intersects(new Rectangle(tx * 64, ty * 64, 64, 64)))
                        {
                            blocked ??= new HashSet<Point>(64);
                            blocked.Add(new Point(tx, ty));
                        }
                    }
                }
            }
        }

        return blocked;
    }

    private static HashSet<Point>? BuildBlockedBuildingTilesSet(GameLocation loc)
    {
        HashSet<Point>? blocked = null;

        void AddBuildingBlocked(StardewValley.Buildings.Building b, bool checkOccupiesPad)
        {
            int bx = b.tileX.Value;
            int by = b.tileY.Value;
            int bw = Math.Max(1, b.tilesWide.Value);
            int bh = Math.Max(1, b.tilesHigh.Value);
            int pad = checkOccupiesPad ? 2 : 0;

            for (int dy = -pad; dy < bh + pad; dy++)
            {
                for (int dx = -pad; dx < bw + pad; dx++)
                {
                    int tx = bx + dx;
                    int ty = by + dy;
                    if (checkOccupiesPad && !b.occupiesTile(tx, ty, true))
                        continue;
                    if (!b.isTilePassable(new Vector2(tx, ty)))
                    {
                        blocked ??= new HashSet<Point>(64);
                        blocked.Add(new Point(tx, ty));
                    }
                }
            }

            var extraTiles = b.GetData()?.AdditionalPlacementTiles;
            if (extraTiles != null)
            {
                for (int ei = 0; ei < extraTiles.Count; ei++)
                {
                    var area = extraTiles[ei]?.TileArea;
                    if (area == null)
                        continue;
                    Rectangle r = area.Value;
                    for (int dy = 0; dy < r.Height; dy++)
                    {
                        for (int dx = 0; dx < r.Width; dx++)
                        {
                            int tx = bx + r.X + dx;
                            int ty = by + r.Y + dy;
                            if (!b.isTilePassable(new Vector2(tx, ty)))
                            {
                                blocked ??= new HashSet<Point>(64);
                                blocked.Add(new Point(tx, ty));
                            }
                        }
                    }
                }
            }
        }

        if (loc.buildings != null)
        {
            for (int i = 0; i < loc.buildings.Count; i++)
            {
                var b = loc.buildings[i];
                if (b != null)
                    AddBuildingBlocked(b, checkOccupiesPad: false);
            }
        }

        if (loc is Farm farmCheck && farmCheck.GetMainFarmHouse() is { } mainHouse)
            AddBuildingBlocked(mainHouse, checkOccupiesPad: true);

        return blocked;
    }

    private static bool IsTileReachableGeometry(GameLocation loc, int mapW, int mapH, int x, int y, HashSet<Point>? blockedBuildings = null, HashSet<Point>? blockedFeatures = null)
    {
        // v9.3.6 Allow walkable perimeter tiles up to map bounds (0..mapW-1, 0..mapH-1) so full-map clearing reaches
        // real walkable edges and walking near borders/roads never triggers false CliffRescue warps.
        // Warp tiles are excluded by clearing stand selection, not by blinding BFS to walkable borders.
        if (x < 0 || y < 0 || x >= mapW || y >= mapH)
            return false;

        if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, x, y))
            return false;

        Point pt = new(x, y);
        if (blockedFeatures != null)
        {
            if (blockedFeatures.Contains(pt))
                return false;
        }
        else if (IsBlockedByLargeFeatureOrClump(loc, x, y))
        {
            return false;
        }

        if (blockedBuildings != null)
            return !blockedBuildings.Contains(pt);

        Vector2 v = new(x, y);
        if (loc.getBuildingAt(v) is StardewValley.Buildings.Building bAt && !bAt.isTilePassable(v))
            return false;

        if (loc is Farm farmCheck && farmCheck.GetMainFarmHouse() is { } mainHouse
            && mainHouse.occupiesTile(x, y, true)
            && !mainHouse.isTilePassable(v))
        {
            return false;
        }

        return true;
    }

    internal static Point TryFindWalkableEntryWarpTile(GameLocation loc, int mapW, int mapH, HashSet<Point>? blockedBuildings = null)
    {
        if (loc.warps == null || loc.warps.Count == 0)
            return Point.Zero;

        // Pass 0: edge warps (road/path entrances along the perimeter connect reliably to the playable ground).
        // Pass 1: any other warp on the map.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < loc.warps.Count; i++)
            {
                var w = loc.warps[i];
                if (w == null)
                    continue;

                bool isEdge = w.X <= 1 || w.X >= mapW - 2 || w.Y <= 1 || w.Y >= mapH - 2;
                if (pass == 0 && !isEdge)
                    continue;
                if (pass == 1 && isEdge)
                    continue;

                int cx = Math.Clamp(w.X, 1, Math.Max(1, mapW - 2));
                int cy = Math.Clamp(w.Y, 1, Math.Max(1, mapH - 2));
                if (IsTileReachableGeometry(loc, mapW, mapH, cx, cy, blockedBuildings))
                    return new Point(cx, cy);

                for (int r = 1; r <= 3; r++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                                continue;
                            int tx = cx + dx;
                            int ty = cy + dy;
                            if (IsTileReachableGeometry(loc, mapW, mapH, tx, ty, blockedBuildings))
                                return new Point(tx, ty);
                        }
                    }
                }
            }
        }

        return Point.Zero;
    }

    public static Point ResolveReachabilitySeedTile(GameLocation? loc, GrownChildProfile? profile)
        => ResolveReachabilitySeedTileInternal(loc, profile, blockedBuildings: null);

    private static Point ResolveReachabilitySeedTileInternal(GameLocation? loc, GrownChildProfile? profile, HashSet<Point>? blockedBuildings)
    {
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return Point.Zero;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;

        Point anchor = Point.Zero;
        bool homeOnLoc = profile != null && IsHomeExteriorOnLocation(profile, loc);
        if (homeOnLoc)
            anchor = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile!);
        if (anchor == Point.Zero && loc is Farm mainFarm)
            anchor = mainFarm.GetMainFarmHouseEntry();

        // Commuter mode (external map without own house there): prefer a genuinely walkable map entry warp first
        // so the BFS always seeds on the connected playable ground rather than an arbitrary coordinate.
        if (anchor == Point.Zero && !homeOnLoc)
            anchor = TryFindWalkableEntryWarpTile(loc, mapW, mapH, blockedBuildings);

        if (anchor == Point.Zero && profile != null)
            anchor = GrownChildEstateBuilderService.ResolveTerritoryAnchor(loc, profile);
        if (anchor == Point.Zero)
            anchor = TryFindWalkableEntryWarpTile(loc, mapW, mapH, blockedBuildings);
        if (anchor == Point.Zero)
            anchor = new Point(mapW / 2, mapH / 2);

        if (IsTileReachableGeometry(loc, mapW, mapH, anchor.X, anchor.Y, blockedBuildings))
            return anchor;

        for (int r = 1; r <= 8; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    int tx = anchor.X + dx;
                    int ty = anchor.Y + dy;
                    if (IsTileReachableGeometry(loc, mapW, mapH, tx, ty, blockedBuildings))
                        return new Point(tx, ty);
                }
            }
        }

        return Point.Zero;
    }

    /// <summary>
    /// Cached lightweight BFS of every tile reachable on foot from the territory's walkable door/anchor
    /// without crossing cliff walls, water, buildings, or impassable map layers.
    /// Clearable obstacles (weeds/grass/twigs/stones/trees) on genuinely walkable Back layers remain reachable.
    /// </summary>
    public static HashSet<Point> GetReachableTilesForTerritory(GameLocation? loc, GrownChildProfile? profile)
    {
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return new HashSet<Point>(0);

        Point seed = ResolveReachabilitySeedTile(loc, profile);
        if (seed == Point.Zero)
            return new HashSet<Point>(0);

        string locKey = (loc.NameOrUniqueName ?? "Farm").ToLowerInvariant();
        var cacheKey = (locKey, seed);
        int fp = ComputeBuildingsFingerprint(loc);
        if (s_reachabilityCache.TryGetValue(cacheKey, out var cached) && cached.Fingerprint == fp)
            return cached.Tiles;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        var blockedBuildings = BuildBlockedBuildingTilesSet(loc);
        var blockedFeatures = BuildBlockedLargeFeaturesAndClumpsSet(loc, mapW, mapH);
        var visited = new HashSet<Point>(512);
        var queue = new Queue<Point>(256);

        visited.Add(seed);
        queue.Enqueue(seed);

        while (queue.Count > 0 && visited.Count < MaxBfsVisitedTiles)
        {
            Point cur = queue.Dequeue();
            for (int i = 0; i < BfsCardinalOffsets.Length; i++)
            {
                int nx = cur.X + BfsCardinalOffsets[i].X;
                int ny = cur.Y + BfsCardinalOffsets[i].Y;
                Point next = new(nx, ny);
                if (visited.Contains(next))
                    continue;
                if (!IsTileReachableGeometry(loc, mapW, mapH, nx, ny, blockedBuildings, blockedFeatures))
                    continue;
                visited.Add(next);
                if (visited.Count >= MaxBfsVisitedTiles)
                    break;
                queue.Enqueue(next);
            }
        }

        if (s_reachabilityCache.Count >= 16)
            s_reachabilityCache.Clear();
        s_reachabilityCache[cacheKey] = (fp, visited);
        return visited;
    }

    public static bool IsTileReachableFromTerritoryAnchor(GameLocation? loc, GrownChildProfile? profile, Point tile)
    {
        var reachable = GetReachableTilesForTerritory(loc, profile);
        return reachable.Count == 0 || reachable.Contains(tile);
    }

    public static bool HasReachableAdjacentTile(HashSet<Point> reachable, Point targetTile)
    {
        if (reachable.Count == 0)
            return true;
        for (int i = 0; i < BfsCardinalOffsets.Length; i++)
        {
            if (reachable.Contains(new Point(targetTile.X + BfsCardinalOffsets[i].X, targetTile.Y + BfsCardinalOffsets[i].Y)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// v9.3.6 Conservative auto-rescue: NEVER teleports an NPC standing on a genuinely passable walkable tile or
    /// actively moving with a valid controller (for example near map edges/warps). Only rescues when the NPC is
    /// genuinely stranded on an out-of-bounds / void / water / impassable tile (or stationary off-reachable for
    /// 3+ consecutive checks), and moves them to the NEAREST valid walkable tile first (falling back to the house
    /// door seed only if no nearby reachable tile exists within 12 tiles). Host-only.
    /// </summary>
    public static bool TryRescueNpcIfOffReachableArea(GameLocation? loc, NPC? npc, GrownChildProfile? profile, string roleTag)
    {
        if (!StardewModdingAPI.Context.IsMainPlayer || loc == null || npc == null || profile == null)
            return false;
        if (npc.IsInvisible || npc.isSleeping.Value || !ReferenceEquals(npc.currentLocation, loc))
            return false;

        string npcKey = npc.Name ?? string.Empty;
        string locName = loc.NameOrUniqueName ?? string.Empty;

        // Never interrupt a companion/job, multi-map commute, door transition, or active event
        var activeOwner = GrownChildControlArbiter.GetActiveOwner(npcKey);
        if (activeOwner is ChildControlOwner.CompanionOrJob
            or ChildControlOwner.MultiMapJourney
            or ChildControlOwner.DoorTransition
            or ChildControlOwner.ApproachMilestone)
        {
            s_offReachableRescueStrikes.Remove(npcKey);
            return false;
        }

        Point curTile = npc.TilePoint;
        if (IsWarpOrDoorTile(loc, curTile.X, curTile.Y))
        {
            s_offReachableRescueStrikes.Remove(npcKey);
            return false;
        }

        var reachable = GetReachableTilesForTerritory(loc, profile);
        if (reachable.Count == 0 || reachable.Contains(curTile))
        {
            s_offReachableRescueStrikes.Remove(npcKey);
            return false;
        }

        // Evaluate whether the tile itself is genuinely void / OOB / water / impassable
        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 0;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 0;
        var backLayer = loc.map?.GetLayer("Back");
        bool inBounds = mapW > 0 && mapH > 0
            && curTile.X >= 0 && curTile.Y >= 0 && curTile.X < mapW && curTile.Y < mapH
            && backLayer != null && curTile.X < backLayer.LayerWidth && curTile.Y < backLayer.LayerHeight
            && backLayer.Tiles[curTile.X, curTile.Y] != null;
        bool onWater = inBounds && loc.isWaterTile(curTile.X, curTile.Y)
            && !GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, curTile.X, curTile.Y);
        bool tilePassable = inBounds && !onWater
            && GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, curTile.X, curTile.Y)
            && !IsBlockedByLargeFeatureOrClump(loc, curTile.X, curTile.Y)
            && (loc.getBuildingAt(curTile.ToVector2()) is not StardewValley.Buildings.Building bAt || bAt.isTilePassable(curTile.ToVector2()));

        // v9.4.0 Anti-Teleport Guard (Category C strict): during live updates (!isDayStart), NEVER warp an NPC
        // standing on a passable tile or anywhere in-bounds off water — only rescue true void/OOB/water traps!
        bool isDayStart = !string.IsNullOrEmpty(roleTag) && roleTag.EndsWith(":day_start", StringComparison.OrdinalIgnoreCase);
        if (!isDayStart && (tilePassable || (inBounds && !onWater)))
        {
            s_offReachableRescueStrikes.Remove(npcKey);
            return false;
        }

        // If the NPC is actively walking on a valid passable tile (e.g., heading near an edge/road), NEVER hijack or warp!
        if (tilePassable && npc.controller != null)
        {
            s_offReachableRescueStrikes.Remove(npcKey);
            return false;
        }

        // If standing on a genuinely passable tile near an edge or exit warp (within 2 tiles), never warp them back to the door
        if (tilePassable && loc.warps != null)
        {
            for (int wi = 0; wi < loc.warps.Count; wi++)
            {
                var w = loc.warps[wi];
                if (w != null && Math.Abs(w.X - curTile.X) <= 2 && Math.Abs(w.Y - curTile.Y) <= 2)
                {
                    s_offReachableRescueStrikes.Remove(npcKey);
                    return false;
                }
            }
        }

        // Require multiple consecutive stationary checks before rescuing (prevents transient 1-tick false rescues while moving)
        int strikesRequired = (!inBounds || onWater) ? (isDayStart ? 1 : 2) : (tilePassable ? 5 : 3);
        int strikes = 1;
        if (s_offReachableRescueStrikes.TryGetValue(npcKey, out var prev)
            && string.Equals(prev.LocName, locName, StringComparison.OrdinalIgnoreCase)
            && Math.Abs(prev.LastTile.X - curTile.X) <= 1
            && Math.Abs(prev.LastTile.Y - curTile.Y) <= 1)
        {
            strikes = prev.ConsecutiveStrikes + 1;
        }
        s_offReachableRescueStrikes[npcKey] = (locName, curTile, strikes);

        if (strikes < strikesRequired)
            return false;

        // If standing on a passable tile that is merely off the cached BFS pocket, only rescue if truly stationary with no controller
        if (tilePassable && npc.controller != null)
            return false;

        // Find NEAREST valid walkable tile around current position first (r = 1..12) instead of teleporting far away to the house door
        Point safeTile = Point.Zero;
        for (int r = 1; r <= 12 && safeTile == Point.Zero; r++)
        {
            for (int dy = -r; dy <= r && safeTile == Point.Zero; dy++)
            {
                for (int dx = -r; dx <= r && safeTile == Point.Zero; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    Point cand = new(curTile.X + dx, curTile.Y + dy);
                    if (reachable.Contains(cand)
                        && !IsWarpOrDoorTile(loc, cand.X, cand.Y)
                        && GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand))
                    {
                        safeTile = cand;
                    }
                }
            }
        }

        // v9.3.9 An NPC standing on a genuinely passable tile (e.g. clearing near a map edge opened by the v9.3.6 perimeter
        // BFS) is never warped back to the house door: with no reachable tile within 12 it simply stays where it is.
        if (safeTile == Point.Zero && tilePassable)
        {
            s_offReachableRescueStrikes.Remove(npcKey);
            return false;
        }

        // Fall back to territory door/seed ONLY when the NPC is truly stranded (void / out of bounds / water / impassable)
        if (safeTile == Point.Zero)
        {
            Point seed = ResolveReachabilitySeedTile(loc, profile);
            if (seed == Point.Zero)
                return false;

            safeTile = seed;
            for (int r = 0; r <= 4; r++)
            {
                bool found = false;
                for (int dy = -r; dy <= r && !found; dy++)
                {
                    for (int dx = -r; dx <= r && !found; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                            continue;
                        Point cand = new(seed.X + dx, seed.Y + dy);
                        if (reachable.Contains(cand) && GrownChildHouseholdRoutineService.IsStaticPassable(loc, cand))
                        {
                            safeTile = cand;
                            found = true;
                        }
                    }
                }
                if (found)
                    break;
            }
        }

        // v9.5.0 (M-06): a live rescue never happens in front of anyone — while any online farmer (host or farmhand) is on
        // this map the child waits (strikes kept) and is moved only once nobody is watching. Day-start placement is exempt.
        if (!isDayStart && !IsWarpUnobserved(loc, loc))
            return false;

        s_offReachableRescueStrikes.Remove(npcKey);
        npc.controller = null;
        npc.temporaryController = null;
        npc.Halt();
        Game1.warpCharacter(npc, locName, safeTile.ToVector2());
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][CliffRescue] Rescued {roleTag} '{npc.Name}' from stranded tile ({curTile.X},{curTile.Y}) -> ({safeTile.X},{safeTile.Y}) on '{locName}' (inBounds={inBounds}, water={onWater}, passable={tilePassable}, strikes={strikes}).",
            StardewModdingAPI.LogLevel.Debug);
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // v9.3.3 Cached Indoor BFS Walkable Reachability (Anti-Black-Void Shield)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// True when <paramref name="loc"/> is the assigned existing-house interior (<c>UsesExistingHouse == true</c>)
    /// of <paramref name="profile"/>.
    /// </summary>
    public static bool IsExistingHouseInterior(GameLocation? loc, GrownChildProfile? profile)
    {
        return loc != null
            && !loc.IsOutdoors
            && profile?.Territory?.UsesExistingHouse == true
            && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            && string.Equals(loc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when <paramref name="loc"/> is an existing-house interior (<c>UsesExistingHouse == true</c>) for any grown child.
    /// </summary>
    public static bool IsExistingHouseInteriorForAnyProfile(GameLocation? loc)
    {
        if (loc == null || loc.IsOutdoors || string.IsNullOrWhiteSpace(loc.NameOrUniqueName))
            return false;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            if (IsExistingHouseInterior(loc, profiles[i]))
                return true;
        }
        return false;
    }

    private static bool IsTileValidIndoorFloor(GameLocation loc, xTile.Layers.Layer backLayer, int mapW, int mapH, int x, int y, bool allowWarp)
    {
        if (x < 0 || y < 0 || x >= mapW || y >= mapH || x >= backLayer.LayerWidth || y >= backLayer.LayerHeight)
            return false;
        if (backLayer.Tiles[x, y] == null)
            return false;
        if (!allowWarp && IsWarpOrDoorTile(loc, x, y))
            return false;
        if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, x, y))
            return false;

        Vector2 v = new(x, y);
        if (loc.objects != null && loc.objects.TryGetValue(v, out var obj) && obj != null && !obj.isPassable())
            return false;

        if (loc.furniture != null && loc.furniture.Count > 0)
        {
            Rectangle tileRect = new(x * 64, y * 64, 64, 64);
            for (int i = 0; i < loc.furniture.Count; i++)
            {
                var f = loc.furniture[i];
                if (f == null)
                    continue;
                int ft = f.furniture_type.Value;
                if (ft == Furniture.rug || ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce)
                    continue;
                if (!f.isPassable() && f.GetBoundingBox().Intersects(tileRect))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Cached BFS of valid, door-connected indoor floor tiles for <paramref name="loc"/> (cached per map name and
    /// invalidated on day start/end and return to title). Strictly requires <c>Back.Tiles[x, y] != null</c>, passable
    /// layers, no blocking furniture or objects, no exit warp tiles, and in-bounds coordinates — preventing spawns,
    /// kitchen spots, rest spots, or indoor strolls from ever landing in black void tiles on existing/modded houses.
    /// </summary>
    public static HashSet<Point> GetReachableIndoorTiles(GameLocation? loc)
    {
        if (loc == null || loc.IsOutdoors || loc.map == null)
            return new HashSet<Point>(0);

        string locKey = loc.NameOrUniqueName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(locKey))
            return new HashSet<Point>(0);

        if (s_indoorReachableCache.TryGetValue(locKey, out var cached))
            return cached;

        var backLayer = loc.map.GetLayer("Back");
        if (backLayer == null || loc.map.Layers == null || loc.map.Layers.Count == 0)
            return new HashSet<Point>(0);

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        if (mapW <= 1 || mapH <= 1)
            return new HashSet<Point>(0);

        Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(loc);
        Point seed = Point.Zero;
        bool seedIsWarp = false;

        if (exitTile != Point.Zero)
        {
            Point[] immediateProbes =
            {
                new(exitTile.X, exitTile.Y - 1),
                new(exitTile.X, exitTile.Y - 2),
                new(exitTile.X - 1, exitTile.Y - 1),
                new(exitTile.X + 1, exitTile.Y - 1),
                new(exitTile.X, exitTile.Y + 1),
                new(exitTile.X - 1, exitTile.Y),
                new(exitTile.X + 1, exitTile.Y)
            };
            for (int i = 0; i < immediateProbes.Length; i++)
            {
                Point p = immediateProbes[i];
                if (IsTileValidIndoorFloor(loc, backLayer, mapW, mapH, p.X, p.Y, allowWarp: false))
                {
                    seed = p;
                    break;
                }
            }

            if (seed == Point.Zero)
            {
                for (int r = 1; r <= 4 && seed == Point.Zero; r++)
                {
                    for (int dy = -r; dy <= r && seed == Point.Zero; dy++)
                    {
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                                continue;
                            int tx = exitTile.X + dx;
                            int ty = exitTile.Y - 1 + dy;
                            if (IsTileValidIndoorFloor(loc, backLayer, mapW, mapH, tx, ty, allowWarp: false))
                            {
                                seed = new Point(tx, ty);
                                break;
                            }
                        }
                    }
                }
            }

            if (seed == Point.Zero && exitTile.X >= 0 && exitTile.Y >= 0 && exitTile.X < mapW && exitTile.Y < mapH
                && backLayer.Tiles[exitTile.X, exitTile.Y] != null)
            {
                seed = exitTile;
                seedIsWarp = true;
            }
        }

        if (seed == Point.Zero)
        {
            Point center = new(mapW / 2, mapH / 2);
            int maxR = Math.Max(mapW, mapH);
            for (int r = 0; r <= maxR && seed == Point.Zero; r++)
            {
                for (int dy = -r; dy <= r && seed == Point.Zero; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                            continue;
                        int tx = center.X + dx;
                        int ty = center.Y + dy;
                        if (IsTileValidIndoorFloor(loc, backLayer, mapW, mapH, tx, ty, allowWarp: false))
                        {
                            seed = new Point(tx, ty);
                            break;
                        }
                    }
                }
            }
        }

        var result = new HashSet<Point>(128);
        if (seed != Point.Zero)
        {
            var visited = new HashSet<Point>(128) { seed };
            var queue = new Queue<Point>(128);
            queue.Enqueue(seed);
            if (!seedIsWarp)
                result.Add(seed);

            while (queue.Count > 0 && visited.Count < MaxIndoorBfsVisitedTiles)
            {
                Point cur = queue.Dequeue();
                for (int i = 0; i < BfsCardinalOffsets.Length; i++)
                {
                    int nx = cur.X + BfsCardinalOffsets[i].X;
                    int ny = cur.Y + BfsCardinalOffsets[i].Y;
                    Point next = new(nx, ny);
                    if (visited.Contains(next))
                        continue;
                    if (!IsTileValidIndoorFloor(loc, backLayer, mapW, mapH, nx, ny, allowWarp: false))
                        continue;
                    visited.Add(next);
                    result.Add(next);
                    if (visited.Count >= MaxIndoorBfsVisitedTiles)
                        break;
                    queue.Enqueue(next);
                }
            }
        }

        if (s_indoorReachableCache.Count >= 32)
            s_indoorReachableCache.Clear();
        s_indoorReachableCache[locKey] = result;
        return result;
    }

    /// <summary>
    /// Returns the valid indoor BFS tile closest to <paramref name="desiredTile"/> (optionally keeping a minimum
    /// distance from <paramref name="avoidNearTile"/> such as the entry doorway). Returns <see cref="Point.Zero"/>
    /// only when <see cref="GetReachableIndoorTiles"/> is empty.
    /// </summary>
    public static Point FindNearestValidIndoorTile(
        GameLocation? loc,
        Point desiredTile,
        Point? avoidNearTile = null,
        float minAvoidDist = 0f)
    {
        var reachable = GetReachableIndoorTiles(loc);
        if (reachable.Count == 0)
            return Point.Zero;

        float minAvoidSq = minAvoidDist * minAvoidDist;
        bool HasClearance(Point p)
        {
            if (!avoidNearTile.HasValue || minAvoidSq <= 0f)
                return true;
            float dx = p.X - avoidNearTile.Value.X;
            float dy = p.Y - avoidNearTile.Value.Y;
            return (dx * dx + dy * dy) >= minAvoidSq;
        }

        if (desiredTile != Point.Zero && reachable.Contains(desiredTile) && HasClearance(desiredTile))
            return desiredTile;

        Point bestCleared = Point.Zero;
        int bestClearedDistSq = int.MaxValue;
        Point bestAny = Point.Zero;
        int bestAnyDistSq = int.MaxValue;

        foreach (Point p in reachable)
        {
            int dx = p.X - desiredTile.X;
            int dy = p.Y - desiredTile.Y;
            int dSq = dx * dx + dy * dy;
            if (dSq < bestAnyDistSq)
            {
                bestAnyDistSq = dSq;
                bestAny = p;
            }
            if (HasClearance(p) && dSq < bestClearedDistSq)
            {
                bestClearedDistSq = dSq;
                bestCleared = p;
            }
        }

        return bestCleared != Point.Zero ? bestCleared : bestAny;
    }

    /// <summary>
    /// Gentle indoor auto-rescue: if <paramref name="npc"/> is stranded outside the door-connected indoor BFS
    /// (for example floating in the black void on the right of an existing house), warps them cleanly to the
    /// nearest valid indoor floor tile. Preserves valid bedtime placement on a real bed adjacent to the floor.
    /// </summary>
    public static bool TryRescueNpcIfOffIndoorReachableArea(GameLocation? loc, NPC? npc, GrownChildProfile? profile, string roleTag)
    {
        if (!StardewModdingAPI.Context.IsMainPlayer || loc == null || loc.IsOutdoors || npc == null)
            return false;
        if (npc.IsInvisible || npc.isSleeping.Value || !ReferenceEquals(npc.currentLocation, loc))
            return false;
        if (npc.controller != null)
            return false;

        var activeOwner = GrownChildControlArbiter.GetActiveOwner(npc.Name);
        if (activeOwner is ChildControlOwner.CompanionOrJob
            or ChildControlOwner.MultiMapJourney
            or ChildControlOwner.DoorTransition
            or ChildControlOwner.ApproachMilestone)
        {
            return false;
        }

        Point curTile = npc.TilePoint;
        if (IsWarpOrDoorTile(loc, curTile.X, curTile.Y))
            return false;

        var indoorReach = GetReachableIndoorTiles(loc);
        if (indoorReach.Count == 0 || indoorReach.Contains(curTile))
            return false;

        // Allow resting directly on top of a real BedFurniture tile at bedtime (>= 21:30) as long as the tile has a real Back tile and borders the indoor floor
        var backLayer = loc.map?.GetLayer("Back");
        bool hasRealBackTile = backLayer != null
            && curTile.X >= 0 && curTile.Y >= 0
            && curTile.X < backLayer.LayerWidth && curTile.Y < backLayer.LayerHeight
            && backLayer.Tiles[curTile.X, curTile.Y] != null;

        // v9.4.0 Anti-Teleport Guard (Category C strict): during live updates (!isDayStart), ONLY rescue when
        // literally stranded in black void (Back == null / OOB) — NEVER teleport an NPC standing on real indoor floor!
        bool isDayStart = !string.IsNullOrEmpty(roleTag) && roleTag.EndsWith(":day_start", StringComparison.OrdinalIgnoreCase);
        if (!isDayStart && hasRealBackTile)
            return false;

        if (Game1.timeOfDay >= 2130 && hasRealBackTile && HasReachableAdjacentTile(indoorReach, curTile) && loc.furniture != null)
        {
            Rectangle npcRect = new(curTile.X * 64 + 16, curTile.Y * 64 + 16, 32, 32);
            for (int i = 0; i < loc.furniture.Count; i++)
            {
                if (loc.furniture[i] is BedFurniture bed && bed.GetBoundingBox().Intersects(npcRect))
                    return false;
            }
        }

        // Only rescue inside existing houses OR when standing on a null Back void tile / unreachable corner
        if (hasRealBackTile && !IsExistingHouseInterior(loc, profile) && !IsExistingHouseInteriorForAnyProfile(loc))
            return false;

        Point exitTile = GrownChildHouseholdRoutineService.FindIndoorExitTile(loc);
        Point safeTile = FindNearestValidIndoorTile(loc, curTile, exitTile != Point.Zero ? exitTile : null, minAvoidDist: 1.5f);
        if (safeTile == Point.Zero)
            return false;

        // v9.5.0 (M-06): live indoor rescue only while no online farmer is inside (day-start placement is exempt)
        if (!isDayStart && !IsWarpUnobserved(loc, loc))
            return false;

        npc.controller = null;
        npc.temporaryController = null;
        npc.Halt();
        Game1.warpCharacter(npc, loc.NameOrUniqueName, safeTile.ToVector2());
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][IndoorRescue] Rescued {roleTag} '{npc.Name}' from invalid indoor tile ({curTile.X},{curTile.Y}) -> ({safeTile.X},{safeTile.Y}) in '{loc.NameOrUniqueName}'.",
            StardewModdingAPI.LogLevel.Debug);
        return true;
    }
}
