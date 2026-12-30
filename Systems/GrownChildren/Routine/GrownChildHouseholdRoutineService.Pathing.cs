using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren.Storefront;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildHouseholdRoutineService
{
    /// <summary>
    /// v8.6.0 Safe FarmHouse / Cabin exterior ground tile at the foot of the stairs (NEVER behind the porch railing!).
    /// Uses Farm.GetMainFarmHouseEntry() / Cabin humanDoor and verifies walkability + open route to the farm yard.
    /// </summary>
    public static Point GetSafeFarmHouseFrontGroundTile(Farm? farm, Farmer? owner, NPC? npc = null, int slotIndex = 0)
    {
        if (farm == null)
            return new Point(64 + (slotIndex * 2), 17);

        Point entry = NpcActionExecutor.GetOwnerHomeExteriorDoorTile(farm, owner);
        int slotDx = slotIndex == 0 ? 0 : (slotIndex % 2 == 1 ? 2 : -2) * ((slotIndex + 1) / 2);
        Point yardAnchor = new(entry.X, entry.Y + 3);
        if (!IsStaticPassable(farm, yardAnchor, npc))
        {
            Point altYard = new(entry.X, entry.Y + 4);
            if (IsStaticPassable(farm, altYard, npc))
                yardAnchor = altYard;
        }

        Point[] candidates =
        {
            new(entry.X + slotDx, entry.Y + 2),
            new(entry.X + slotDx, entry.Y + 3),
            new(entry.X, entry.Y + 2),
            new(entry.X, entry.Y + 3),
            new(entry.X, entry.Y + 1),
            new(entry.X - 1, entry.Y + 2),
            new(entry.X + 1, entry.Y + 2),
            new(entry.X - 1, entry.Y + 3),
            new(entry.X + 1, entry.Y + 3),
            new(entry.X, entry.Y + 4)
        };

        foreach (var cand in candidates)
        {
            if (cand.Y < entry.Y + 1)
                continue;
            if (!IsStaticPassable(farm, cand, npc))
                continue;

            if (cand == yardAnchor)
                return cand;

            // Verify there is an actual walkable path out onto the farm yard (proves we are NOT trapped behind porch railing),
            // 100% viewport-independent even when the player is indoors or in a mine.
            var verifyPath = ComputeFullMapAStarPath(farm, cand, yardAnchor, npc, maxExpansions: 120);
            if (verifyPath != null && verifyPath.Count > 0)
                return cand;
        }

        // Last-resort walkable ground tile below the stairs
        foreach (var cand in candidates)
        {
            if (IsStaticPassable(farm, cand, npc))
                return cand;
        }

        return new Point(Math.Max(4, entry.X), Math.Max(6, entry.Y + 2));
    }

    public static Point FindIndoorExitTile(GameLocation? loc, string? preferredTargetMap = null)
    {
        if (loc == null) return Point.Zero;
        if (loc is FarmHouse fh)
            return fh.getEntryLocation();

        if (loc.warps != null && loc.warps.Count > 0)
        {
            string target = !string.IsNullOrWhiteSpace(preferredTargetMap) ? preferredTargetMap : "Farm";
            Warp? bestPreferred = null;
            Warp? bestFallback = null;

            foreach (var w in loc.warps)
            {
                if (w == null) continue;
                // Prefer the bottom-most main public exit doorway (largest Y, e.g. ScienceHouse (6,25) over side door (3,9))
                if (string.Equals(w.TargetName, target, StringComparison.OrdinalIgnoreCase))
                {
                    if (bestPreferred == null || w.Y > bestPreferred.Y)
                        bestPreferred = w;
                }
                if (bestFallback == null || w.Y > bestFallback.Y)
                    bestFallback = w;
            }

            if (bestPreferred != null)
                return new Point(bestPreferred.X, bestPreferred.Y);
            if (bestFallback != null)
                return new Point(bestFallback.X, bestFallback.Y);
        }
        return Point.Zero;
    }

    private static string? ResolveFarmBorderWarpTargetName(string? otherLocationName)
    {
        if (string.IsNullOrWhiteSpace(otherLocationName))
            return null;

        switch (otherLocationName.Trim())
        {
            case "Mountain":
            case "Backwoods":
            case "ScienceHouse":
                return "Backwoods";

            case "Forest":
            case "AnimalShop":
                return "Forest";

            case "Town":
            case "SeedShop":
            case "JojaMart":
            case "Beach":
            case "ArchaeologyHouse":
            case "BusStop":
                return "BusStop";

            default:
                return null;
        }
    }

    private static bool TryResolveFarmBorderTile(Farm farm, string? otherLocationName, NPC? npc, out Point borderTile)
    {
        borderTile = Point.Zero;
        if (farm?.warps == null)
            return false;

        string? warpTarget = ResolveFarmBorderWarpTargetName(otherLocationName);
        if (string.IsNullOrWhiteSpace(warpTarget))
            return false;

        int mapW = farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerWidth : 80;
        int mapH = farm.map?.Layers?.Count > 0 ? farm.map.Layers[0].LayerHeight : 65;

        var matchingWarps = farm.warps
            .Where(w => w != null && string.Equals(w.TargetName, warpTarget, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matchingWarps.Count == 0)
            return false;

        // Pick the middle warp tile along the border opening for the cleanest path
        var mid = matchingWarps[matchingWarps.Count / 2];
        var probes = new List<Point>(8);

        if (string.Equals(warpTarget, "BusStop", StringComparison.OrdinalIgnoreCase))
        {
            int bx = Math.Clamp(mid.X - 1, 2, mapW - 2);
            probes.Add(new Point(bx, mid.Y));
            probes.Add(new Point(Math.Max(2, bx - 1), mid.Y));
            probes.Add(new Point(Math.Max(2, bx - 1), mid.Y + 1));
            probes.Add(new Point(Math.Max(2, bx - 1), mid.Y - 1));
        }
        else if (string.Equals(warpTarget, "Backwoods", StringComparison.OrdinalIgnoreCase))
        {
            int by = Math.Clamp(mid.Y + 1, 2, mapH - 2);
            probes.Add(new Point(mid.X, by));
            probes.Add(new Point(mid.X, Math.Min(mapH - 2, by + 1)));
            probes.Add(new Point(mid.X + 1, Math.Min(mapH - 2, by + 1)));
            probes.Add(new Point(mid.X - 1, Math.Min(mapH - 2, by + 1)));
        }
        else // Forest (South border)
        {
            int by = Math.Clamp(mid.Y - 1, 2, mapH - 2);
            probes.Add(new Point(mid.X, by));
            probes.Add(new Point(mid.X, Math.Max(2, by - 1)));
            probes.Add(new Point(mid.X + 1, Math.Max(2, by - 1)));
            probes.Add(new Point(mid.X - 1, Math.Max(2, by - 1)));
        }

        foreach (var p in probes)
        {
            if (IsStaticPassable(farm, p, npc))
            {
                borderTile = p;
                return true;
            }
        }

        Point? fallback = FindNearestStaticPassableTile(farm, probes[0], npc, maxRadius: 4);
        if (fallback.HasValue && fallback.Value != Point.Zero)
        {
            borderTile = fallback.Value;
            return true;
        }
        return false;
    }

    /// <summary>v8.4.0 True when <paramref name="loc"/> is this child's own home interior (cottage or existing house). 0 allocations.</summary>
    private static bool IsProfileHomeInterior(GameLocation? loc, GrownChildProfile profile)
    {
        return loc != null
            && !loc.IsOutdoors
            && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            && string.Equals(loc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase);
    }

    private static Point ResolveCleanArrivalTile(GameLocation? fromLoc, GameLocation targetLoc, Point destTile, GrownChildProfile profile, NPC npc)
    {
        if (targetLoc is Farm targetFarm)
        {
            // Arriving on Farm from a valley map -> enter physically through the matching Farm border (East BusStop / North Backwoods / South Forest)!
            bool fromChildCottage = fromLoc != null && IsLeavingProfileCottage(fromLoc, profile);
            if (fromLoc != null
                && !(fromLoc is FarmHouse)
                && !fromChildCottage
                && TryResolveFarmBorderTile(targetFarm, fromLoc.NameOrUniqueName, npc, out Point borderArrival))
            {
                return borderArrival;
            }

            // Stepping out of Child Cottage onto Farm -> exact exterior cottage door
            if (fromChildCottage)
            {
                Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
                if (porch != Point.Zero)
                    return porch;
            }

            // Stepping out of FarmHouse / Cabin onto Farm -> safe ground tile at the foot of the stairs (NEVER behind porch railing!)
            if (fromLoc is FarmHouse)
            {
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                return GetSafeFarmHouseFrontGroundTile(targetFarm, owner, npc);
            }

            if (profile.IsIndependent)
            {
                Point porch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, targetFarm)
                    ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                    : Point.Zero;
                if (porch != Point.Zero && Vector2.Distance(porch.ToVector2(), destTile.ToVector2()) <= 24f)
                    return porch;
            }
            else
            {
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                Point porchStand = GetSafeFarmHouseFrontGroundTile(targetFarm, owner, npc);
                if (Vector2.Distance(porchStand.ToVector2(), destTile.ToVector2()) <= 18f)
                    return porchStand;
            }
            return destTile;
        }

        if (targetLoc.IsOutdoors
            && !(targetLoc is Farm)
            && fromLoc != null
            && IsProfileHomeInterior(fromLoc, profile)
            && (string.Equals(targetLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(targetLoc.NameOrUniqueName, GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile), StringComparison.OrdinalIgnoreCase)))
        {
            // v9.4.1 A home on another map has no door here: the child appears at the entrance of the land instead
            Point terrPorch = GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, targetLoc)
                ? GrownChildIndependenceService.GetCottageDoorExteriorTile(profile)
                : GrownChildIndependenceService.GetTerritoryWorkAnchorTile(profile);
            if (terrPorch != Point.Zero)
                return terrPorch;
        }

        // Entering FarmHouse / Cabin / Child Cottage / Shops / Library: spawn cleanly just inside the front door so child walks in physically!
        if (targetLoc is FarmHouse
            || GrownChildRegistryService.Instance.IsChildCottageLocation(targetLoc)
            || IsProfileHomeInterior(targetLoc, profile)
            || targetLoc.NameOrUniqueName is "SeedShop" or "JojaMart" or "AnimalShop" or "ArchaeologyHouse" or "ScienceHouse" or "FishShop")
        {
            Point exit = FindIndoorExitTile(targetLoc);
            if (exit != Point.Zero)
            {
                Point inside = new(exit.X, Math.Max(2, exit.Y - 1));
                if (IsProfileHomeInterior(targetLoc, profile) && !targetLoc.IsOutdoors)
                {
                    Point bfsInside = GrownChildTerritoryHelper.FindNearestValidIndoorTile(targetLoc, inside);
                    if (bfsInside != Point.Zero)
                        return bfsInside;
                }
                Point walkable = ResolveStaticPassableOrNearest(targetLoc, inside, npc, maxRadius: 3);
                if (walkable != Point.Zero)
                    return walkable;
            }
        }

        return destTile;
    }

    /// <summary>
    /// v8.9.1 Lightweight full-map weighted A* router (purely inside GrownChildHouseholdRoutineService.cs,
    /// zero edits to Pathfinding.cs!). Routes cleanly around the Farm pond, cabins/coops/barns, fences,
    /// Town river/buildings, and off-screen maps without ever depending on Game1.viewport!
    /// </summary>
    internal static List<Point>? ComputeFullMapAStarPath(
        GameLocation loc,
        Point start,
        Point goal,
        NPC? npc,
        int maxExpansions = 6500,
        bool avoidWarpTiles = false,
        bool requireExactGoal = false,
        HashSet<Point>? softBlockedEntities = null)
    {
        return ComputeFullMapAStarPath(
            loc,
            start,
            goal,
            npc,
            out _,
            maxExpansions: maxExpansions,
            avoidWarpTiles: avoidWarpTiles,
            requireExactGoal: requireExactGoal,
            softBlockedEntities: softBlockedEntities);
    }

    internal static List<Point>? ComputeFullMapAStarPath(
        GameLocation loc,
        Point start,
        Point goal,
        NPC? npc,
        out bool hitExpansionBudget,
        int maxExpansions = 6500,
        bool avoidWarpTiles = false,
        bool requireExactGoal = false,
        HashSet<Point>? softBlockedEntities = null)
    {
        // v9.5.0 (M-02): tiles this NPC was physically pinned against on this map (60 s memory) are hard blocks; if that
        // leaves no route at all, the plain static A* runs once more so a stale memory can never strand the NPC.
        HashSet<Point>? learnedBlocked = npc != null
            ? GrownChildNavigationService.Instance.GetLearnedBlockedTiles(npc.Name, loc)
            : null;
        if (learnedBlocked != null && learnedBlocked.Count > 0)
        {
            var avoiding = ComputeFullMapAStarPathCore(loc, start, goal, npc, out hitExpansionBudget, maxExpansions, avoidWarpTiles,
                requireExactGoal, softBlockedEntities, learnedBlocked, out bool reachedAvoiding);
            if (reachedAvoiding)
                return avoiding;
        }

        return ComputeFullMapAStarPathCore(loc, start, goal, npc, out hitExpansionBudget, maxExpansions, avoidWarpTiles,
            requireExactGoal, softBlockedEntities, hardBlockedTiles: null, out _);
    }

    private static List<Point>? ComputeFullMapAStarPathCore(
        GameLocation loc,
        Point start,
        Point goal,
        NPC? npc,
        out bool hitExpansionBudget,
        int maxExpansions,
        bool avoidWarpTiles,
        bool requireExactGoal,
        HashSet<Point>? softBlockedEntities,
        HashSet<Point>? hardBlockedTiles,
        out bool reached)
    {
        hitExpansionBudget = false;
        reached = false;
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return null;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        if (mapW <= 2 || mapH <= 2)
            return null;

        start = new Point(Math.Clamp(start.X, 0, mapW - 1), Math.Clamp(start.Y, 0, mapH - 1));
        goal = new Point(Math.Clamp(goal.X, 0, mapW - 1), Math.Clamp(goal.Y, 0, mapH - 1));
        if (start == goal)
        {
            reached = true;
            return new List<Point> { start };
        }

        // On multi-cliff / large outdoor maps (Standard/Hilltop/FourCorners/Meadowlands/Beach/modded farms), ensure long-route A* has ample budget to route via stairs/bridges;
        // when requireExactGoal is true (short local stand verification), respect the caller's exact budget to keep 60 FPS!
        if (!requireExactGoal && (loc is Farm || (loc.IsOutdoors && mapW * mapH >= 2500)) && maxExpansions < 20000)
            maxExpansions = 20000;

        // If exact goal is slightly unpassable, snap to nearest passable neighbor (unless caller strictly requires exact goal)
        if (GetStaticTileMoveCost(loc, goal.X, goal.Y, npc, allowGoalOverride: !requireExactGoal, avoidWarpTiles: avoidWarpTiles) < 0)
        {
            if (requireExactGoal)
                return null;
            Point? snapped = FindNearestStaticPassableTile(loc, goal, npc, maxRadius: 4);
            if (snapped.HasValue)
                goal = snapped.Value;
        }

        var open = new PriorityQueue<Point, int>();
        var gScore = new Dictionary<int, int>(1024);
        var cameFrom = new Dictionary<int, int>(1024);
        HashSet<Point>? solidFurnitureTiles = BuildSolidFurnitureTileSet(loc, mapW, mapH);

        int Encode(int x, int y) => y * mapW + x;
        // Balanced heuristic (11 vs step cost 10) ensures wide cliff/river detours always route around to wooden stairs instead of stalling!
        int Heuristic(int x, int y) => (Math.Abs(x - goal.X) + Math.Abs(y - goal.Y)) * 11;

        int startKey = Encode(start.X, start.Y);
        int goalKey = Encode(goal.X, goal.Y);
        gScore[startKey] = 0;
        open.Enqueue(start, Heuristic(start.X, start.Y));

        ReadOnlySpan<(int dx, int dy)> dirs = stackalloc (int, int)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };

        int bestKey = startKey;
        int bestH = Heuristic(start.X, start.Y);
        int expansions = 0;

        while (open.Count > 0 && expansions < maxExpansions)
        {
            Point cur = open.Dequeue();
            int curKey = Encode(cur.X, cur.Y);
            if (curKey == goalKey)
            {
                reached = true;
                bestKey = curKey;
                break;
            }

            expansions++;
            int curG = gScore[curKey];

            for (int d = 0; d < 4; d++)
            {
                int nx = cur.X + dirs[d].dx;
                int ny = cur.Y + dirs[d].dy;
                if (nx < 0 || ny < 0 || nx >= mapW || ny >= mapH)
                    continue;

                int nKey = Encode(nx, ny);
                bool isGoalTile = nKey == goalKey;
                if (hardBlockedTiles != null && !isGoalTile && hardBlockedTiles.Contains(new Point(nx, ny)))
                    continue;
                int stepCost = GetStaticTileMoveCost(
                    loc,
                    nx,
                    ny,
                    npc,
                    allowGoalOverride: isGoalTile && !requireExactGoal,
                    avoidWarpTiles: avoidWarpTiles,
                    softBlockedEntities: isGoalTile ? null : softBlockedEntities,
                    precomputedSolidFurniture: solidFurnitureTiles,
                    hasPrecomputedFurniture: true);
                if (stepCost < 0)
                    continue;

                int tentativeG = curG + stepCost;
                if (!gScore.TryGetValue(nKey, out int existingG) || tentativeG < existingG)
                {
                    gScore[nKey] = tentativeG;
                    cameFrom[nKey] = curKey;
                    int h = Heuristic(nx, ny);
                    if (h < bestH)
                    {
                        bestH = h;
                        bestKey = nKey;
                    }
                    open.Enqueue(new Point(nx, ny), tentativeG + h);
                }
            }
        }

        hitExpansionBudget = !reached && expansions >= maxExpansions && open.Count > 0;

        if (requireExactGoal && !reached)
            return null;

        // If goal wasn't reached within budget, still advance along the closest reachable tile (if meaningful progress)
        int endKey = reached ? goalKey : bestKey;
        if (endKey == startKey)
            return null;

        var path = new List<Point>(128);
        int walkKey = endKey;
        int guard = 0;
        while (walkKey != startKey && guard++ < 4096)
        {
            path.Add(new Point(walkKey % mapW, walkKey / mapW));
            if (!cameFrom.TryGetValue(walkKey, out int prevKey))
                return null;
            walkKey = prevKey;
        }
        path.Add(start);
        path.Reverse();
        return path;
    }

    internal static bool IsStaticPassable(GameLocation loc, Point p, NPC? npc = null)
    {
        return loc != null && GetStaticTileMoveCost(loc, p.X, p.Y, npc, allowGoalOverride: false) >= 0;
    }

    /// <summary>
    /// v9.4.0 Strict viewport-free physical collision check for TemporaryPassThrough, Gate NoClip,
    /// directional unwedge, and short exit-assist verification.
    /// Unlike `GetStaticTileMoveCost` (A* planning), this NEVER permits closed gates, Farm debris,
    /// unpassable objects, solid furniture on ANY GameLocation, or Back.NPCBarrier outside Farm.
    /// </summary>
    internal static bool IsTilePhysicallyClearForPassThrough(
        GameLocation? loc,
        Point tile,
        Rectangle? rect = null,
        NPC? npc = null)
    {
        if (loc?.map == null)
            return false;

        int x = tile.X;
        int y = tile.Y;
        var backLayer = loc.map.GetLayer("Back");
        if (backLayer == null || x < 0 || y < 0 || x >= backLayer.LayerWidth || y >= backLayer.LayerHeight)
            return false;

        var backTile = backLayer.Tiles[x, y];
        if (backTile == null)
            return false;

        // Respect Back.NPCBarrier outside Farm (counter interiors, restricted edges, shops)
        if (loc is not Farm
            && (TryGetDirectTileProperty(backTile, "NPCBarrier", out _)
                || loc.doesTileHaveProperty(x, y, "NPCBarrier", "Back") != null))
        {
            return false;
        }

        bool isBridge = IsViewportIndependentBridgeTile(loc, x, y);
        if (!isBridge)
        {
            if (loc.isWaterTile(x, y))
                return false;

            if (TryGetDirectTileProperty(backTile, "Passable", out _)
                || TryGetDirectTileProperty(backTile, "Water", out _)
                || loc.doesTileHaveProperty(x, y, "Passable", "Back") != null
                || loc.doesTileHaveProperty(x, y, "Water", "Back") != null)
            {
                return false;
            }
        }

        var buildingsLayer = loc.map.GetLayer("Buildings");
        if (!isBridge && buildingsLayer != null && x < buildingsLayer.LayerWidth && y < buildingsLayer.LayerHeight)
        {
            var bTile = buildingsLayer.Tiles[x, y];
            if (bTile != null)
            {
                bool explicitlyPassable =
                    (TryGetDirectTileProperty(bTile, "Passable", out string? bp) && !string.Equals(bp, "F", StringComparison.OrdinalIgnoreCase))
                    || TryGetDirectTileProperty(bTile, "Shadow", out _)
                    || TryGetDirectTileProperty(bTile, "NPCPassable", out _)
                    || (loc.doesTileHaveProperty(x, y, "Passable", "Buildings") is string bdp && !string.Equals(bdp, "F", StringComparison.OrdinalIgnoreCase))
                    || loc.doesTileHaveProperty(x, y, "Shadow", "Buildings") != null;
                if (!explicitlyPassable)
                    return false;
            }
        }

        var buildings2Layer = loc.map.GetLayer("Buildings2");
        if (!isBridge && buildings2Layer != null && x < buildings2Layer.LayerWidth && y < buildings2Layer.LayerHeight)
        {
            var b2Tile = buildings2Layer.Tiles[x, y];
            if (b2Tile != null)
            {
                bool explicitlyPassable2 =
                    (TryGetDirectTileProperty(b2Tile, "Passable", out string? bp2) && !string.Equals(bp2, "F", StringComparison.OrdinalIgnoreCase))
                    || TryGetDirectTileProperty(b2Tile, "Shadow", out _)
                    || TryGetDirectTileProperty(b2Tile, "NPCPassable", out _);
                if (!explicitlyPassable2)
                    return false;
            }
        }

        Vector2 vTile = new(x, y);
        var bldg = loc.getBuildingAt(vTile);
        if (bldg != null && !bldg.isTilePassable(vTile))
            return false;

        if (loc is Farm farmCheck && farmCheck.GetMainFarmHouse() is { } mainHouse
            && mainHouse.occupiesTile(x, y, true)
            && !mainHouse.isTilePassable(vTile))
        {
            return false;
        }

        if (loc.objects != null && loc.objects.TryGetValue(vTile, out var obj) && obj != null && !obj.isPassable())
        {
            // Only an OPEN fence gate is physically clear; closed gates, fences, rocks, twigs, machines all block.
            if (obj is Fence fence && fence.isGate.Value)
            {
                if (fence.gatePosition.Value < Fence.gateOpenedPosition)
                    return false;
            }
            else
            {
                return false;
            }
        }

        if (loc.terrainFeatures != null && loc.terrainFeatures.TryGetValue(vTile, out var tf) && tf != null)
        {
            bool alwaysWalkableTf = tf is StardewValley.TerrainFeatures.Grass
                || tf is StardewValley.TerrainFeatures.Flooring
                || (tf is StardewValley.TerrainFeatures.HoeDirt walkDirt && !(walkDirt.crop != null && walkDirt.crop.raisedSeeds.Value))
                || (tf is StardewValley.TerrainFeatures.Tree tSeed && tSeed.growthStage.Value <= 0);
            if (!alwaysWalkableTf && !tf.isPassable(npc))
                return false;
        }

        if (GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, x, y))
            return false;

        // SDV 1.6 allows furniture on ANY GameLocation (Farm, Town, cabins, modded maps, not just DecoratableLocation)
        if (loc.furniture != null && loc.furniture.Count > 0)
        {
            Rectangle checkRect = rect ?? new Rectangle(x * 64, y * 64, 64, 64);
            // v9.5.0 (M-08): cached tile prefilter — the exact O(furniture) box test only runs when a solid piece is near.
            if (IsRectClearOfCachedFurnitureTiles(GetFurnitureTileCache(loc), checkRect))
                return true;
            for (int i = 0; i < loc.furniture.Count; i++)
            {
                var f = loc.furniture[i];
                if (f == null)
                    continue;
                int ft = f.furniture_type.Value;
                if (ft == Furniture.rug || ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce || f.isPassable())
                    continue;
                if (f.GetBoundingBox().Intersects(checkRect))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// v9.3.12 Builds the vanilla PathFindController stack for an A* path whose first entry is the start tile.
    /// The start tile is skipped (the child already stands on it) unless the child is misaligned on the axis
    /// perpendicular to the first step: then it is kept, so vanilla aligns the child inside it and pops it with
    /// stopWithoutChangingFrame() (clearing every movement flag) before the turn. Without it, a horizontal
    /// alignment followed by a vertical move leaves moveRight latched, and MovePosition's fixed priority
    /// (Up > Right > Down > Left) walks the child endlessly to +X, through Buildings-layer cliffs.
    /// </summary>
    internal static Stack<Point> BuildAlignedPathStack(GameLocation loc, NPC npc, List<Point> path)
    {
        var stack = new Stack<Point>(Math.Max(1, path.Count));
        for (int i = path.Count - 1; i >= 1; i--)
            stack.Push(path[i]);

        if (path.Count == 0)
            return stack;

        Point startTile = path[0];
        if (path.Count == 1)
        {
            stack.Push(startTile);
            return stack;
        }

        Point firstStep = path[1];
        int stepDx = firstStep.X - startTile.X;
        int stepDy = firstStep.Y - startTile.Y;
        // Same containment rectangle as vanilla PathFindController.moveCharacter (64x64 tile, inflated -2 px horizontally)
        Rectangle bbox = npc.GetBoundingBox();
        Rectangle startRect = new(startTile.X * 64, startTile.Y * 64, 64, 64);
        startRect.Inflate(-2, 0);
        bool verticallyMisaligned = bbox.Top < startRect.Top || startRect.Bottom - bbox.Bottom < 2;
        bool horizontallyMisaligned = bbox.Left < startRect.Left || bbox.Right > startRect.Right;
        bool needsPerpendicularAlign = (stepDx != 0 && verticallyMisaligned) || (stepDy != 0 && horizontallyMisaligned);
        if (needsPerpendicularAlign && loc != null && GetStaticTileMoveCost(loc, startTile.X, startTile.Y, npc, allowGoalOverride: false) >= 0)
            stack.Push(startTile);

        return stack;
    }

    /// <summary>v9.3.12 Result of <see cref="CheckPathControllerDrift"/>.</summary>
    internal enum PathControllerDriftVerdict
    {
        None,
        /// <summary>moveRight is latched while the next node needs a vertical move: a Halt() lets vanilla recover.</summary>
        DirectionLatch,
        /// <summary>The child is more than one tile away from the controller's next node: the walk is no longer valid.</summary>
        OffPath
    }

    /// <summary>
    /// v9.3.12 Allocation-free drift check for a child walking a vanilla PathFindController (public API only, no A*).
    /// A valid walk always keeps the next node within one tile (Chebyshev) of the child's tile, and vanilla only
    /// chooses Right while the bounding box is left of the node: Right still active once aligned with the node's
    /// column while a vertical move is pending is the latch that leads to the +X escape.
    /// </summary>
    internal static PathControllerDriftVerdict CheckPathControllerDrift(NPC npc)
    {
        var stack = npc?.controller?.pathToEndPoint;
        if (npc == null || stack == null || stack.Count == 0)
            return PathControllerDriftVerdict.None;

        Point next = stack.Peek();
        Point cur = npc.TilePoint;
        if (Math.Max(Math.Abs(cur.X - next.X), Math.Abs(cur.Y - next.Y)) > 1)
            return PathControllerDriftVerdict.OffPath;

        // getDirection() reports Up before Right, so only a latch that actually drives the child right is seen here
        if (npc.getDirection() == 1)
        {
            Rectangle bbox = npc.GetBoundingBox();
            Rectangle nodeRect = new(next.X * 64, next.Y * 64, 64, 64);
            nodeRect.Inflate(-2, 0);
            bool verticallyInside = bbox.Top >= nodeRect.Top && nodeRect.Bottom - bbox.Bottom >= 2;
            if (bbox.Left >= nodeRect.Left && !verticallyInside)
                return PathControllerDriftVerdict.DirectionLatch;
        }

        return PathControllerDriftVerdict.None;
    }

    private static Point ResolveStaticPassableOrNearest(GameLocation loc, Point desired, NPC? npc, int maxRadius = 4)
    {
        if (loc == null)
            return desired;
        if (IsStaticPassable(loc, desired, npc))
            return desired;
        return FindNearestStaticPassableTile(loc, desired, npc, maxRadius) ?? desired;
    }

    private static Point? FindNearestStaticPassableTile(GameLocation loc, Point center, NPC? npc, int maxRadius, HashSet<Point>? reachable = null)
    {
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return null;
        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        if (mapW <= 0 || mapH <= 0)
            return null;
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    int nx = center.X + dx;
                    int ny = center.Y + dy;
                    if (nx < 0 || ny < 0 || nx >= mapW || ny >= mapH)
                        continue;
                    if (reachable != null && !reachable.Contains(new Point(nx, ny)))
                        continue;
                    if (GetStaticTileMoveCost(loc, nx, ny, npc, allowGoalOverride: false) >= 0)
                        return new Point(nx, ny);
                }
            }
        }
        return null;
    }

    private static bool TryGetDirectTileProperty(xTile.Tiles.Tile? tile, string key, out string? value)
    {
        value = null;
        if (tile == null)
            return false;
        if (tile.Properties != null && tile.Properties.TryGetValue(key, out var pv))
        {
            value = pv?.ToString();
            return true;
        }
        if (tile.TileIndexProperties != null && tile.TileIndexProperties.TryGetValue(key, out var tpv))
        {
            value = tpv?.ToString();
            return true;
        }
        return false;
    }

    private static bool IsViewportIndependentBridgeTile(GameLocation loc, int x, int y)
    {
        if (loc?.map == null)
            return false;

        var bLayer = loc.map.GetLayer("Buildings");
        if (bLayer != null && x >= 0 && y >= 0 && x < bLayer.LayerWidth && y < bLayer.LayerHeight)
        {
            var bTile = bLayer.Tiles[x, y];
            if (bTile != null
                && TryGetDirectTileProperty(bTile, "Passable", out string? bp)
                && !string.Equals(bp, "F", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string? bldgProp = loc.doesTileHaveProperty(x, y, "Passable", "Buildings");
        if (bldgProp != null && !string.Equals(bldgProp, "F", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    /// <summary>
    /// 100% viewport-independent static passability & movement cost for full-map routing across active & unattended maps.
    /// Faithfully mirrors Stardew Valley 1.6 isTilePassable / isCollidingPosition across Back, Buildings, Buildings2,
    /// and TileIndexProperties without ever touching Game1.viewport!
    /// Returns -1 for cliffs/water/walls/buildings/fences/trees/clumps/furniture, 10 for normal walkable tiles/stairs/bridges,
    /// and 65 for naturally clearable Farm debris (twigs/weeds/small stones) so NPCs prefer walking around them first.
    /// </summary>
    // v9.5.0 (M-08): per-location cache of solid-furniture tiles for the per-frame collision helpers outside the A*
    // (IsCollidingPosition_Postfix -> corner checks -> IsTilePhysicallyClearForPassThrough / GetStaticTileMoveCost).
    // Rebuilt when the furniture count changes or after 30 ticks; weak-keyed so unloaded locations are never retained.
    private const ulong FurnitureTileCacheTtlTicks = 30UL;

    private sealed class FurnitureTileCache
    {
        public int FurnitureCount = -1;
        public ulong BuiltTick;
        public HashSet<Point>? InsetTiles;   // same 8px-inset rule as BuildSolidFurnitureTileSet (A* semantics)
        public HashSet<Point>? OverlapTiles; // every tile any solid bounding box touches (exact-rect prefilter)
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameLocation, FurnitureTileCache> FurnitureTileCaches = new();

    private static FurnitureTileCache GetFurnitureTileCache(GameLocation loc)
    {
        var cache = FurnitureTileCaches.GetValue(loc, _ => new FurnitureTileCache());
        int count = loc.furniture?.Count ?? 0;
        ulong now = ModEntry.CurrentTick;
        if (cache.FurnitureCount == count && now < cache.BuiltTick + FurnitureTileCacheTtlTicks && now >= cache.BuiltTick)
            return cache;

        cache.FurnitureCount = count;
        cache.BuiltTick = now;
        cache.InsetTiles = null;
        cache.OverlapTiles = null;
        if (count == 0 || loc.map?.Layers == null || loc.map.Layers.Count == 0)
            return cache;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        cache.InsetTiles = BuildSolidFurnitureTileSet(loc, mapW, mapH);
        for (int i = 0; i < loc.furniture!.Count; i++)
        {
            var f = loc.furniture[i];
            if (f == null)
                continue;
            int ft = f.furniture_type.Value;
            if (ft == Furniture.rug || ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce || f.isPassable())
                continue;
            Rectangle box = f.GetBoundingBox();
            if (box.Width <= 0 || box.Height <= 0)
                continue;
            int minX = Math.Max(0, box.Left / 64);
            int maxX = Math.Min(mapW - 1, (box.Right - 1) / 64);
            int minY = Math.Max(0, box.Top / 64);
            int maxY = Math.Min(mapH - 1, (box.Bottom - 1) / 64);
            for (int tx = minX; tx <= maxX; tx++)
            {
                for (int ty = minY; ty <= maxY; ty++)
                {
                    cache.OverlapTiles ??= new HashSet<Point>(32);
                    cache.OverlapTiles.Add(new Point(tx, ty));
                }
            }
        }
        return cache;
    }

    /// <summary>True when <paramref name="rect"/> touches no tile any solid furniture box touches (exact check skipped).</summary>
    private static bool IsRectClearOfCachedFurnitureTiles(FurnitureTileCache cache, Rectangle rect)
    {
        if (cache.OverlapTiles == null || rect.Width <= 0 || rect.Height <= 0)
            return true;
        int minX = rect.Left / 64;
        int maxX = (rect.Right - 1) / 64;
        int minY = rect.Top / 64;
        int maxY = (rect.Bottom - 1) / 64;
        for (int tx = minX; tx <= maxX; tx++)
        {
            for (int ty = minY; ty <= maxY; ty++)
            {
                if (cache.OverlapTiles.Contains(new Point(tx, ty)))
                    return false;
            }
        }
        return true;
    }

    private static HashSet<Point>? BuildSolidFurnitureTileSet(GameLocation loc, int mapW, int mapH)
    {
        if (loc.furniture == null || loc.furniture.Count == 0)
            return null;

        HashSet<Point>? blocked = null;
        for (int i = 0; i < loc.furniture.Count; i++)
        {
            var f = loc.furniture[i];
            if (f == null)
                continue;
            int ft = f.furniture_type.Value;
            if (ft == Furniture.rug || ft == Furniture.painting || ft == Furniture.window || ft == Furniture.sconce || f.isPassable())
                continue;

            Rectangle box = f.GetBoundingBox();
            if (box.Width <= 0 || box.Height <= 0)
                continue;

            int minX = Math.Clamp((box.Left - 8) / 64, 0, mapW - 1);
            int maxX = Math.Clamp((box.Right + 8) / 64, 0, mapW - 1);
            int minY = Math.Clamp((box.Top - 8) / 64, 0, mapH - 1);
            int maxY = Math.Clamp((box.Bottom + 8) / 64, 0, mapH - 1);
            for (int tx = minX; tx <= maxX; tx++)
            {
                for (int ty = minY; ty <= maxY; ty++)
                {
                    Rectangle tileRect = new(tx * 64 + 8, ty * 64 + 8, 48, 48);
                    if (box.Intersects(tileRect))
                    {
                        blocked ??= new HashSet<Point>(32);
                        blocked.Add(new Point(tx, ty));
                    }
                }
            }
        }
        return blocked;
    }

    private static int GetStaticTileMoveCost(
        GameLocation loc,
        int x,
        int y,
        NPC? npc,
        bool allowGoalOverride,
        bool avoidWarpTiles = false,
        HashSet<Point>? softBlockedEntities = null,
        HashSet<Point>? precomputedSolidFurniture = null,
        bool hasPrecomputedFurniture = false)
    {
        var backLayer = loc.map?.GetLayer("Back");
        if (backLayer == null || x < 0 || y < 0 || x >= backLayer.LayerWidth || y >= backLayer.LayerHeight)
            return -1;

        var backTile = backLayer.Tiles[x, y];
        if (backTile == null)
            return -1;

        if (avoidWarpTiles && GrownChildTerritoryHelper.IsWarpOrDoorTile(loc, x, y))
            return -1;

        // Vanilla Farm border corridors place Back.NPCBarrier solely to keep standard town NPCs off Farm edges;
        // on non-Farm maps (Town, ScienceHouse, SeedShop, AnimalShop, Mountain, Forest), vanilla isCollidingPosition
        // enforces Back.NPCBarrier strictly, so A* must respect it too to avoid routing into invisible stalls!
        if (loc is not Farm
            && (TryGetDirectTileProperty(backTile, "NPCBarrier", out _)
                || loc.doesTileHaveProperty(x, y, "NPCBarrier", "Back") != null))
        {
            return -1;
        }

        bool isBridge = IsViewportIndependentBridgeTile(loc, x, y);
        if (!isBridge)
        {
            if (loc.isWaterTile(x, y))
                return -1;

            // SDV 1.6 isCollidingPosition(b__6) & isTilePassable(Vector2):
            // ANY "Passable" key on Back (Properties OR TileIndexProperties) or "Water" blocks unless bridged!
            if (TryGetDirectTileProperty(backTile, "Passable", out _)
                || TryGetDirectTileProperty(backTile, "Water", out _)
                || loc.doesTileHaveProperty(x, y, "Passable", "Back") != null
                || loc.doesTileHaveProperty(x, y, "Water", "Back") != null)
            {
                return -1;
            }
        }

        var buildingsLayer = loc.map?.GetLayer("Buildings");
        if (!isBridge && buildingsLayer != null && x < buildingsLayer.LayerWidth && y < buildingsLayer.LayerHeight)
        {
            var bTile = buildingsLayer.Tiles[x, y];
            if (bTile != null)
            {
                bool explicitlyPassable =
                    (TryGetDirectTileProperty(bTile, "Passable", out string? bp) && !string.Equals(bp, "F", StringComparison.OrdinalIgnoreCase))
                    || TryGetDirectTileProperty(bTile, "Shadow", out _)
                    || TryGetDirectTileProperty(bTile, "NPCPassable", out _)
                    || (loc.doesTileHaveProperty(x, y, "Passable", "Buildings") is string bdp && !string.Equals(bdp, "F", StringComparison.OrdinalIgnoreCase))
                    || loc.doesTileHaveProperty(x, y, "Shadow", "Buildings") != null;
                if (!explicitlyPassable)
                {
                    // Allow stepping onto explicit goal door tile if needed, otherwise solid Buildings layer tile (incl. Hilltop/FourCorners/Meadowlands cliffs!) blocks
                    if (!allowGoalOverride)
                        return -1;
                }
            }
        }

        // v8.9.10 Also check Buildings2 layer (used by Hilltop Farm_Mining, Meadowlands Farm_Ranching, and modded maps for cliffs/walls/riverbanks!)
        var buildings2Layer = loc.map?.GetLayer("Buildings2");
        if (!isBridge && buildings2Layer != null && x < buildings2Layer.LayerWidth && y < buildings2Layer.LayerHeight)
        {
            var b2Tile = buildings2Layer.Tiles[x, y];
            if (b2Tile != null)
            {
                bool explicitlyPassable2 =
                    (TryGetDirectTileProperty(b2Tile, "Passable", out string? bp2) && !string.Equals(bp2, "F", StringComparison.OrdinalIgnoreCase))
                    || TryGetDirectTileProperty(b2Tile, "Shadow", out _)
                    || TryGetDirectTileProperty(b2Tile, "NPCPassable", out _);
                if (!explicitlyPassable2 && !allowGoalOverride)
                    return -1;
            }
        }

        Vector2 vTile = new(x, y);
        var bldg = loc.getBuildingAt(vTile);
        if (bldg != null && !bldg.isTilePassable(vTile))
            return -1;

        if (loc is Farm farmCheck && farmCheck.GetMainFarmHouse() is { } mainHouse
            && mainHouse.occupiesTile(x, y, true)
            && !mainHouse.isTilePassable(vTile))
        {
            return -1;
        }

        if (loc.objects.TryGetValue(vTile, out var obj) && obj != null && !obj.isPassable())
        {
            if (obj is Fence fence && fence.isGate.Value)
                return 10; // Closed Farm gate -> auto-opened as the child walks up!

            if (loc is Farm farm
                && ModEntry.Config?.AllowGrownChildClearBlockingDebris != false
                && GrownChildMiniFarmService.IsClearableNaturalFarmDebris(farm, vTile, obj, out _, out _))
            {
                return 65; // Prefer open paths around debris, but allow routing through & clearing if blocked
            }
            return -1;
        }

        if (loc.terrainFeatures.TryGetValue(vTile, out var tf) && tf != null)
        {
            // Explicitly treat Grass (including Winter frost grass), Flooring/paths, HoeDirt, and stage-0 Tree seeds as walkable.
            // v9.3.13 Except HoeDirt with a raised trellis crop: vanilla HoeDirt.isPassable makes it solid from day 0.
            bool alwaysWalkableTf = tf is StardewValley.TerrainFeatures.Grass
                || tf is StardewValley.TerrainFeatures.Flooring
                || (tf is StardewValley.TerrainFeatures.HoeDirt walkDirt && !(walkDirt.crop != null && walkDirt.crop.raisedSeeds.Value))
                || (tf is StardewValley.TerrainFeatures.Tree tSeed && tSeed.growthStage.Value <= 0);
            if (!alwaysWalkableTf && !tf.isPassable(npc))
                return -1;
        }

        if (GrownChildTerritoryHelper.IsBlockedByLargeFeatureOrClump(loc, x, y))
            return -1;

        // SDV 1.6 allows furniture on ANY GameLocation (Farm, Town, cabins, modded maps, not just DecoratableLocation).
        // When invoked inside ComputeFullMapAStarPath, uses O(1) precomputed tile set to stay 60 FPS on heavily decorated maps!
        if (hasPrecomputedFurniture)
        {
            if (precomputedSolidFurniture != null && precomputedSolidFurniture.Contains(new Point(x, y)))
                return -1;
        }
        else if (loc.furniture != null && loc.furniture.Count > 0)
        {
            // v9.5.0 (M-08): O(1) cached tile set (same 8px-inset rule) instead of an O(furniture) scan per query
            var furnitureCache = GetFurnitureTileCache(loc);
            if (furnitureCache.InsetTiles != null && furnitureCache.InsetTiles.Contains(new Point(x, y)))
                return -1;
        }

        int baseCost = 10;
        if (softBlockedEntities != null && softBlockedEntities.Contains(new Point(x, y)))
            baseCost += GrownChildNavigationService.DynamicEntitySoftPenalty;

        // Farm's scattered NPCBarrier tiles stay walkable, but a route only crosses them when there is no way around.
        if (loc is Farm && y > 12 && TryGetDirectTileProperty(backTile, "NPCBarrier", out _))
            baseCost += GrownChildNavigationService.DynamicEntitySoftPenalty;

        return baseCost;
    }

    internal static bool IsMaritimeBridgeEdge(string? fromMap, string? toMap)
    {
        if (string.IsNullOrWhiteSpace(fromMap) || string.IsNullOrWhiteSpace(toMap))
            return false;

        return (string.Equals(fromMap, "IslandSouth", StringComparison.OrdinalIgnoreCase)
                && string.Equals(toMap, "Beach", StringComparison.OrdinalIgnoreCase))
            || (string.Equals(fromMap, "Beach", StringComparison.OrdinalIgnoreCase)
                && string.Equals(toMap, "IslandSouth", StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryResolveExitTileToAdjacentMap(
        GameLocation currentLoc,
        GameLocation nextLoc,
        GrownChildProfile profile,
        NPC npc,
        out Point exitTile)
    {
        exitTile = Point.Zero;

        // 0. Ginger Island maritime boat bridge (IslandSouth <-> Beach pier, 100% viewport-free)
        if (IsMaritimeBridgeEdge(currentLoc.NameOrUniqueName, nextLoc.NameOrUniqueName))
        {
            Point pierAnchor = string.Equals(currentLoc.NameOrUniqueName, "IslandSouth", StringComparison.OrdinalIgnoreCase)
                ? new Point(18, 42)
                : new Point(30, 34);
            exitTile = ResolveStaticPassableOrNearest(currentLoc, pierAnchor, npc, maxRadius: 5);
            return exitTile != Point.Zero;
        }

        // 1. Leaving an interior (FarmHouse / Cottage / Shop / Library / ScienceHouse) -> stand 1 tile inside its exit door toward nextLoc
        if (!currentLoc.IsOutdoors)
        {
            Point exit = FindIndoorExitTile(currentLoc, nextLoc.Name);
            if (exit != Point.Zero)
            {
                Point stand = new(exit.X, Math.Max(1, exit.Y - 1));
                exitTile = GetStaticTileMoveCost(currentLoc, stand.X, stand.Y, npc, allowGoalOverride: false) >= 0
                    ? stand
                    : (FindNearestStaticPassableTile(currentLoc, stand, npc, maxRadius: 3)
                        ?? NpcActionExecutor.GetAdjacentWalkableTile(currentLoc, stand, npc.TilePoint, npc));
                return exitTile != Point.Zero;
            }
            return false;
        }

        // 2. On outdoor territory (Farm / IslandWest / modded farm) or the home's door map entering Cottage, existing home, or FarmHouse
        if (currentLoc.IsOutdoors
            && (currentLoc is Farm
                || string.Equals(currentLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || ShopHouse.Is(nextLoc)
                || (IsProfileHomeInterior(nextLoc, profile)
                    && string.Equals(currentLoc.NameOrUniqueName, GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile), StringComparison.OrdinalIgnoreCase))))
        {
            if (GrownChildRegistryService.Instance.IsChildCottageLocation(nextLoc)
                || (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                    && string.Equals(nextLoc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase)))
            {
                Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
                if (porch != Point.Zero)
                {
                    exitTile = IsStaticPassable(currentLoc, porch, npc)
                        ? porch
                        : ResolveExteriorPorchPassableOrSouth(currentLoc, porch, npc);
                    return exitTile != Point.Zero;
                }
            }
            if (nextLoc is FarmHouse && currentLoc is Farm curFarm)
            {
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                Point porch = GetSafeFarmHouseFrontGroundTile(curFarm, owner, npc);
                exitTile = ResolveStaticPassableOrNearest(curFarm, porch, npc, maxRadius: 3);
                return exitTile != Point.Zero;
            }
            if (!nextLoc.IsOutdoors && currentLoc.buildings != null)
            {
                string targetIndoors = nextLoc.NameOrUniqueName ?? string.Empty;
                for (int i = 0; i < currentLoc.buildings.Count; i++)
                {
                    var b = currentLoc.buildings[i];
                    if (b == null || !string.Equals(b.GetIndoorsName(), targetIndoors, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Point doorFront = new(
                        b.tileX.Value + Math.Max(0, b.humanDoor.Value.X),
                        Math.Max(b.tileY.Value + Math.Max(0, b.humanDoor.Value.Y) + 1, b.tileY.Value + Math.Max(1, b.tilesHigh.Value)));
                    exitTile = IsStaticPassable(currentLoc, doorFront, npc)
                        ? doorFront
                        : ResolveExteriorPorchPassableOrSouth(currentLoc, doorFront, npc);
                    if (exitTile != Point.Zero)
                        return true;
                }
            }
        }

        // 3. Outdoor map -> adjacent map via real GameLocation.warps (middle tile of the opening, stepped 1-2 tiles inward!)
        return TryResolveWarpStandTile(currentLoc, nextLoc.Name, nextLoc.NameOrUniqueName, npc, out exitTile);
    }

    private static bool IsLeavingProfileCottage(GameLocation? fromLoc, GrownChildProfile profile)
    {
        if (fromLoc == null)
            return false;
        if (GrownChildRegistryService.Instance.IsChildCottageLocation(fromLoc))
            return true;
        return !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            && string.Equals(fromLoc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase);
    }

    private static Point ResolveExteriorPorchPassableOrSouth(GameLocation loc, Point porch, NPC? npc)
    {
        Point[] probes =
        {
            porch,
            new Point(porch.X, porch.Y + 1),
            new Point(porch.X - 1, porch.Y),
            new Point(porch.X + 1, porch.Y),
            new Point(porch.X - 1, porch.Y + 1),
            new Point(porch.X + 1, porch.Y + 1)
        };
        foreach (var p in probes)
        {
            if (p.Y < porch.Y)
                continue;
            if (loc.getBuildingAt(p.ToVector2()) != null)
                continue;
            if (IsStaticPassable(loc, p, npc))
                return p;
        }
        return porch;
    }

    private static Point ResolveEntryTileFromAdjacentMap(
        GameLocation fromLoc,
        GameLocation nextLoc,
        GrownChildProfile profile,
        NPC npc,
        out int entryFacing)
    {
        entryFacing = ResolveNaturalEntryFacing(fromLoc.Name, nextLoc.Name);

        // 0. Ginger Island maritime boat bridge arrival (IslandSouth <-> Beach pier, 100% viewport-free)
        if (IsMaritimeBridgeEdge(fromLoc.NameOrUniqueName, nextLoc.NameOrUniqueName))
        {
            entryFacing = 0;
            Point arrivalAnchor = string.Equals(nextLoc.NameOrUniqueName, "Beach", StringComparison.OrdinalIgnoreCase)
                ? new Point(30, 34)
                : new Point(18, 41);
            return ResolveStaticPassableOrNearest(nextLoc, arrivalAnchor, npc, maxRadius: 5);
        }

        // 1. Entering an interior -> stand cleanly 1 tile inside the front door leading back to fromLoc
        if (!nextLoc.IsOutdoors)
        {
            Point exit = FindIndoorExitTile(nextLoc, fromLoc.Name);
            if (exit != Point.Zero)
            {
                Point inside = new(exit.X, Math.Max(1, exit.Y - 1));
                Point bfsInside = GrownChildTerritoryHelper.FindNearestValidIndoorTile(nextLoc, inside);
                if (bfsInside != Point.Zero)
                    return bfsInside;
                Point walk = GetStaticTileMoveCost(nextLoc, inside.X, inside.Y, npc, allowGoalOverride: false) >= 0
                    ? inside
                    : (FindNearestStaticPassableTile(nextLoc, inside, npc, maxRadius: 3)
                        ?? NpcActionExecutor.GetAdjacentWalkableTile(nextLoc, inside, inside, npc));
                if (walk != Point.Zero)
                    return walk;
            }
            return GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(nextLoc, profile.SlotIndex);
        }

        // 2. Stepping onto Farm from Cottage, FarmHouse, or adjacent outdoor valley maps (BusStop / Backwoods / Forest)
        if (nextLoc is Farm nextFarm)
        {
            if (IsLeavingProfileCottage(fromLoc, profile))
            {
                entryFacing = 2;
                Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
                if (porch != Point.Zero)
                    return porch;
            }
            if (fromLoc is FarmHouse)
            {
                entryFacing = 2;
                var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                return GetSafeFarmHouseFrontGroundTile(nextFarm, owner, npc);
            }
            // v8.9.6 Entering Farm from BusStop/Backwoods/Forest: land cleanly on the playable inner side of Farm's NPCBarrier wall
            // (e.g. (77,17) West of X=78 NPCBarrier, never trapped on X=78..79!).
            if (TryResolveWarpStandTile(nextFarm, fromLoc.Name, fromLoc.NameOrUniqueName, npc, out Point safeFarmEntry))
                return safeFarmEntry;
        }

        // 2B. Stepping onto non-Farm territory (IslandWest / modded farm) from child's cottage, IslandFarmHouse, or owned Shed
        if (nextLoc.IsOutdoors
            && !(nextLoc is Farm)
            && (string.Equals(nextLoc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(nextLoc.NameOrUniqueName, GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(profile), StringComparison.OrdinalIgnoreCase)))
        {
            if (IsLeavingProfileCottage(fromLoc, profile) && GrownChildTerritoryHelper.IsHomeExteriorOnLocation(profile, nextLoc))
            {
                entryFacing = 2;
                Point terrPorch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
                if (terrPorch != Point.Zero)
                    return terrPorch;
            }
            if (!fromLoc.IsOutdoors && nextLoc.buildings != null)
            {
                string fromIndoors = fromLoc.NameOrUniqueName ?? string.Empty;
                for (int i = 0; i < nextLoc.buildings.Count; i++)
                {
                    var b = nextLoc.buildings[i];
                    if (b == null || !string.Equals(b.GetIndoorsName(), fromIndoors, StringComparison.OrdinalIgnoreCase))
                        continue;
                    entryFacing = 2;
                    Point doorFront = new(
                        b.tileX.Value + Math.Max(0, b.humanDoor.Value.X),
                        Math.Max(b.tileY.Value + Math.Max(0, b.humanDoor.Value.Y) + 1, b.tileY.Value + Math.Max(1, b.tilesHigh.Value)));
                    Point resolved = IsStaticPassable(nextLoc, doorFront, npc)
                        ? doorFront
                        : ResolveExteriorPorchPassableOrSouth(nextLoc, doorFront, npc);
                    if (resolved != Point.Zero)
                        return resolved;
                }
            }
        }

        // 3. v8.9.4 Prefer exact vanilla arrival TargetX/TargetY from fromLoc.warps (e.g. Farm -> BusStop lands at (11,23),
        //    Town -> BusStop lands at (42,23), never off-camera left/right margins!), nudged 1 tile inward off any border warp!
        if (fromLoc.warps != null && fromLoc.warps.Count > 0)
        {
            var outWarps = FilterEdgeWarpsForMap(fromLoc.Name, nextLoc.Name, fromLoc.warps
                .Where(w => w != null && (string.Equals(w.TargetName, nextLoc.Name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(w.TargetName, nextLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)))
                .ToList());

            if (outWarps.Count > 0)
            {
                outWarps.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
                var midW = outWarps[outWarps.Count / 2];
                int nextW = nextLoc.map?.Layers?.Count > 0 ? nextLoc.map.Layers[0].LayerWidth : 80;
                int nextH = nextLoc.map?.Layers?.Count > 0 ? nextLoc.map.Layers[0].LayerHeight : 65;

                int tx = Math.Clamp(midW.TargetX, 1, Math.Max(1, nextW - 2));
                int ty = Math.Clamp(midW.TargetY, 1, Math.Max(1, nextH - 2));
                // Keep 1-2 tiles inside the walkable corridor, NEVER sitting on top of a return warp!
                if (midW.TargetX <= 0) tx = Math.Min(nextW - 2, 1);
                else if (midW.TargetX >= nextW - 1) tx = Math.Max(1, nextW - 2);
                if (midW.TargetY <= 0) ty = Math.Min(nextH - 2, 1);
                else if (midW.TargetY >= nextH - 1) ty = Math.Max(1, nextH - 2);

                Point arrivalCand = new(tx, ty);
                if (GetStaticTileMoveCost(nextLoc, arrivalCand.X, arrivalCand.Y, npc, allowGoalOverride: false) >= 0)
                    return arrivalCand;

                Point? nearCand = FindNearestStaticPassableTile(nextLoc, arrivalCand, npc, maxRadius: 4);
                if (nearCand.HasValue)
                    return nearCand.Value;
            }
        }

        // 4. Outdoor arrival fallback -> find return warp pointing back to fromLoc and step 1-2 tiles inward
        if (TryResolveWarpStandTile(nextLoc, fromLoc.Name, fromLoc.NameOrUniqueName, npc, out Point arrival))
            return arrival;

        return ResolveCleanArrivalTile(fromLoc, nextLoc, new Point(10, 10), profile, npc);
    }

    private static int ResolveNaturalEntryFacing(string? fromMap, string? nextMap)
    {
        string key = $"{fromMap?.Trim() ?? string.Empty}->{nextMap?.Trim() ?? string.Empty}".ToLowerInvariant();
        return key switch
        {
            "farm->busstop" => 1,          // Walking East along BusStop road
            "busstop->town" => 1,          // Walking East into Pelican Town
            "town->busstop" => 3,          // Walking West back toward Farm
            "busstop->farm" => 3,          // Walking West onto Farm
            "farm->backwoods" => 0,        // Walking North into Backwoods
            "backwoods->farm" => 2,        // Walking South onto Farm
            "backwoods->mountain" => 1,    // Walking East into Mountain
            "mountain->backwoods" => 3,    // Walking West into Backwoods
            "farm->forest" => 2,           // Walking South into Forest
            "forest->farm" => 0,           // Walking North onto Farm
            "forest->town" => 1,           // Walking East into Town
            "town->forest" => 3,           // Walking West into Forest
            "town->mountain" => 0,         // Walking North to Mountain
            "mountain->town" => 2,         // Walking South to Town
            "town->beach" => 2,            // Walking South to Beach
            "beach->town" => 0,            // Walking North to Town
            "town->seedshop" => 0,         // Stepping North inside shop
            "town->jojamart" => 0,
            "forest->animalshop" => 0,
            "mountain->sciencehouse" => 0,
            "town->archaeologyhouse" => 0,
            "seedshop->town" => 2,         // Stepping South out of shop
            "jojamart->town" => 2,
            "animalshop->forest" => 2,
            "sciencehouse->mountain" => 2,
            "archaeologyhouse->town" => 2,
            _ => 2
        };
    }

    /// <summary>
    /// v8.9.4 Filters SDV 1.6 duplicate off-camera margin warps on BusStop:
    /// - BusStop -> Farm has both visible road warps at X=9 (Target=79,17) and legacy off-camera warps at X=-1.
    ///   Selecting X=-1 placed NPCs at X=1 (off-screen left margin behind the X=9 warp wall!).
    /// - BusStop -> Town has both visible road warps at X=44 (Target=0,54) and off-camera right margin warps at X=65.
    ///   Selecting X=65 sent NPCs 20 tiles past the visible Town border!
    /// </summary>
    private static List<Warp> FilterEdgeWarpsForMap(string? locName, string? targetName, List<Warp> warps)
    {
        if (warps == null || warps.Count <= 1)
            return warps ?? new List<Warp>();

        if (string.Equals(locName, "BusStop", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(targetName, "Farm", StringComparison.OrdinalIgnoreCase))
            {
                var visible = warps.Where(w => w.X >= 5).ToList();
                if (visible.Count > 0) return visible;
            }
            else if (string.Equals(targetName, "Town", StringComparison.OrdinalIgnoreCase))
            {
                var visible = warps.Where(w => w.X <= 50).ToList();
                if (visible.Count > 0) return visible;
            }
        }
        return warps;
    }

    private static List<Point> FilterEdgeWarpPointsForMap(string? locName, string? targetName, List<Point> points)
    {
        if (points == null || points.Count <= 1)
            return points ?? new List<Point>();

        if (string.Equals(locName, "BusStop", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(targetName, "Farm", StringComparison.OrdinalIgnoreCase))
            {
                var visible = points.Where(p => p.X >= 5).ToList();
                if (visible.Count > 0) return visible;
            }
            else if (string.Equals(targetName, "Town", StringComparison.OrdinalIgnoreCase))
            {
                var visible = points.Where(p => p.X <= 50).ToList();
                if (visible.Count > 0) return visible;
            }
        }
        return points;
    }

    /// <summary>
    /// v9.5.0 (M-04): passable, non-warp tile that touches the real <see cref="GameLocation.warps"/> threshold toward
    /// <paramref name="nextLoc"/> nearest to <paramref name="fromTile"/> (within 5 tiles), strictly closer to the warp than
    /// the child already is. Never the warp tile itself, so vanilla never auto-warps the NPC mid-step.
    /// </summary>
    private static bool TryResolveWarpThresholdApproachTile(GameLocation loc, GameLocation nextLoc, Point fromTile, NPC npc, out Point approachTile)
    {
        approachTile = Point.Zero;
        if (loc?.warps == null || loc.warps.Count == 0 || loc.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        var warpTiles = new HashSet<Point>();
        Point bestWarp = Point.Zero;
        int bestWarpDist = int.MaxValue;
        foreach (var w in loc.warps)
        {
            if (w == null)
                continue;
            warpTiles.Add(new Point(w.X, w.Y));
            bool targetsNext = string.Equals(w.TargetName, nextLoc.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.TargetName, nextLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);
            if (!targetsNext)
                continue;
            int d = Math.Abs(w.X - fromTile.X) + Math.Abs(w.Y - fromTile.Y);
            if (d < bestWarpDist)
            {
                bestWarpDist = d;
                bestWarp = new Point(w.X, w.Y);
            }
        }
        if (bestWarpDist == int.MaxValue || bestWarpDist > 5)
            return false;

        Point inside = new(Math.Clamp(bestWarp.X, 0, mapW - 1), Math.Clamp(bestWarp.Y, 0, mapH - 1));
        Point[] candidates =
        {
            inside,
            new(inside.X + 1, inside.Y), new(inside.X - 1, inside.Y),
            new(inside.X, inside.Y + 1), new(inside.X, inside.Y - 1)
        };

        int fromDist = Math.Abs(bestWarp.X - fromTile.X) + Math.Abs(bestWarp.Y - fromTile.Y);
        int bestDist = int.MaxValue;
        for (int i = 0; i < candidates.Length; i++)
        {
            Point c = candidates[i];
            if (c.X < 0 || c.Y < 0 || c.X >= mapW || c.Y >= mapH || warpTiles.Contains(c) || c == fromTile)
                continue;
            if (GetStaticTileMoveCost(loc, c.X, c.Y, npc, allowGoalOverride: false, avoidWarpTiles: true) < 0)
                continue;
            int d = Math.Abs(bestWarp.X - c.X) + Math.Abs(bestWarp.Y - c.Y);
            if (d >= fromDist || d >= bestDist)
                continue;
            bestDist = d;
            approachTile = c;
        }
        return approachTile != Point.Zero;
    }

    private static bool TryResolveWarpStandTile(
        GameLocation loc,
        string? targetName,
        string? targetUniqueName,
        NPC? npc,
        out Point standTile)
    {
        standTile = Point.Zero;
        if (loc == null)
            return false;

        int mapW = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerWidth : 80;
        int mapH = loc.map?.Layers?.Count > 0 ? loc.map.Layers[0].LayerHeight : 65;
        if (mapW < 3 || mapH < 3)
            return false;

        var matching = new List<Point>();
        if (loc.warps != null && loc.warps.Count > 0)
        {
            foreach (var w in loc.warps)
            {
                if (w == null) continue;
                if ((!string.IsNullOrWhiteSpace(targetName) && string.Equals(w.TargetName, targetName, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(targetUniqueName) && string.Equals(w.TargetName, targetUniqueName, StringComparison.OrdinalIgnoreCase)))
                {
                    matching.Add(new Point(w.X, w.Y));
                }
            }
        }

        // v8.9.2 Also inspect Buildings layer Action tiles (LockedDoorWarp / Warp) for Valley building entrances
        // like Mountain -> ScienceHouse (12,25), Town -> SeedShop (43,56), Town -> JojaMart (95,50), Town -> ArchaeologyHouse (101,89)!
        if (matching.Count == 0 && loc.map?.GetLayer("Buildings") is { } bLayer)
        {
            var unrestrictedDoors = new List<Point>();
            var restrictedDoors = new List<Point>();

            for (int y = 0; y < bLayer.LayerHeight; y++)
            {
                for (int x = 0; x < bLayer.LayerWidth; x++)
                {
                    var tile = bLayer.Tiles[x, y];
                    if (tile == null || !TryGetDirectTileProperty(tile, "Action", out string? actRaw) || string.IsNullOrWhiteSpace(actRaw))
                        continue;

                    string act = actRaw;
                    if (!act.StartsWith("LockedDoorWarp ", StringComparison.OrdinalIgnoreCase)
                        && !act.StartsWith("Warp ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string[] parts = act.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 4)
                        continue;

                    string warpDest = parts[3];
                    bool destMatches = (!string.IsNullOrWhiteSpace(targetName) && string.Equals(warpDest, targetName, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(targetUniqueName) && string.Equals(warpDest, targetUniqueName, StringComparison.OrdinalIgnoreCase));
                    if (!destMatches)
                        continue;

                    // Prefer public front doors (6 tokens: LockedDoorWarp x y Map open close) over friendship side doors (8 tokens: ... Maru 500)
                    if (parts.Length <= 6)
                        unrestrictedDoors.Add(new Point(x, y));
                    else
                        restrictedDoors.Add(new Point(x, y));
                }
            }

            matching.AddRange(unrestrictedDoors.Count > 0 ? unrestrictedDoors : restrictedDoors);
        }

        if (matching.Count == 0)
        {
            if (TryGetVerifiedVanillaEdgeTile(loc.Name, targetName, mapW, mapH, out Point knownTile))
            {
                matching.Add(knownTile);
            }
            else
            {
                return false;
            }
        }

        // v8.9.4 Filter out SDV 1.6 off-camera duplicate BusStop warps (X=-1 for Farm, X=65 for Town) BEFORE sorting!
        matching = FilterEdgeWarpPointsForMap(loc.Name, targetName, matching);

        // Sort warps spatially so matching[Count/2] is genuinely the center of the visible border opening or doorway
        matching.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var mid = matching[matching.Count / 2];

        var probes = new List<Point>(12);
        // Farm border exits (East -> BusStop, North -> Backwoods, South -> Forest):
        // Stand 1-2 real walkable tiles from the actual warp border (never retreat 9-11 tiles inward for vanilla NPCBarrier!).
        bool isFarmBusStopEdge = loc is Farm
            && string.Equals(targetName, "BusStop", StringComparison.OrdinalIgnoreCase);
        bool isFarmBackwoodsEdge = loc is Farm
            && string.Equals(targetName, "Backwoods", StringComparison.OrdinalIgnoreCase);
        bool isFarmForestEdge = loc is Farm
            && string.Equals(targetName, "Forest", StringComparison.OrdinalIgnoreCase);

        // SDV 1.6 BusStop playable road spans X=10..43 (Farm warp at X=9 -> stand X=11; Town warp at X=44 -> stand X=42)
        bool isBusStopFarmEdge = string.Equals(loc.Name, "BusStop", StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetName, "Farm", StringComparison.OrdinalIgnoreCase);
        bool isBusStopTownEdge = string.Equals(loc.Name, "BusStop", StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetName, "Town", StringComparison.OrdinalIgnoreCase);

        if (isFarmBusStopEdge)
        {
            int nearX = Math.Clamp(mid.X - 1, 1, mapW - 2);
            int step2X = Math.Clamp(mid.X - 2, 1, mapW - 2);
            int midY = Math.Clamp(mid.Y, 1, mapH - 2);

            probes.Add(new Point(nearX, midY));
            probes.Add(new Point(step2X, midY));
            probes.Add(new Point(nearX, Math.Clamp(midY + 1, 1, mapH - 2)));
            probes.Add(new Point(nearX, Math.Clamp(midY - 1, 1, mapH - 2)));
            probes.Add(new Point(step2X, Math.Clamp(midY + 1, 1, mapH - 2)));
            probes.Add(new Point(step2X, Math.Clamp(midY - 1, 1, mapH - 2)));
        }
        else if (isFarmBackwoodsEdge)
        {
            int safeX = Math.Clamp(mid.X, 1, mapW - 2);
            int nearY = Math.Clamp(mid.Y + 1, 1, mapH - 2);
            int step2Y = Math.Clamp(mid.Y + 2, 1, mapH - 2);

            probes.Add(new Point(safeX, nearY));
            probes.Add(new Point(safeX, step2Y));
            probes.Add(new Point(Math.Min(mapW - 2, safeX + 1), nearY));
            probes.Add(new Point(Math.Max(1, safeX - 1), nearY));
            probes.Add(new Point(Math.Min(mapW - 2, safeX + 1), step2Y));
            probes.Add(new Point(Math.Max(1, safeX - 1), step2Y));
        }
        else if (isFarmForestEdge)
        {
            int safeX = Math.Clamp(mid.X, 1, mapW - 2);
            int nearY = Math.Clamp(mid.Y - 1, 1, mapH - 2);
            int step2Y = Math.Clamp(mid.Y - 2, 1, mapH - 2);

            probes.Add(new Point(safeX, nearY));
            probes.Add(new Point(safeX, step2Y));
            probes.Add(new Point(Math.Min(mapW - 2, safeX + 1), nearY));
            probes.Add(new Point(Math.Max(1, safeX - 1), nearY));
            probes.Add(new Point(Math.Min(mapW - 2, safeX + 1), step2Y));
            probes.Add(new Point(Math.Max(1, safeX - 1), step2Y));
        }
        else if (isBusStopFarmEdge)
        {
            probes.Add(new Point(Math.Min(mapW - 2, mid.X + 1), mid.Y));
            probes.Add(new Point(Math.Min(mapW - 2, mid.X + 2), mid.Y));
            probes.Add(new Point(Math.Min(mapW - 2, mid.X + 3), mid.Y));
        }
        else if (isBusStopTownEdge)
        {
            probes.Add(new Point(Math.Max(1, mid.X - 1), mid.Y));
            probes.Add(new Point(Math.Max(1, mid.X - 2), mid.Y));
            probes.Add(new Point(Math.Max(1, mid.X - 3), mid.Y));
        }
        else if (mid.X <= 1)
        {
            probes.Add(new Point(Math.Min(mapW - 2, mid.X + 1), mid.Y));
            probes.Add(new Point(Math.Min(mapW - 2, mid.X + 2), mid.Y));
        }
        else if (mid.X >= mapW - 2)
        {
            probes.Add(new Point(Math.Max(1, mid.X - 1), mid.Y));
            probes.Add(new Point(Math.Max(1, mid.X - 2), mid.Y));
        }
        else if (mid.Y <= 1)
        {
            probes.Add(new Point(mid.X, Math.Min(mapH - 2, mid.Y + 1)));
            probes.Add(new Point(mid.X, Math.Min(mapH - 2, mid.Y + 2)));
        }
        else if (mid.Y >= mapH - 2)
        {
            probes.Add(new Point(mid.X, Math.Max(1, mid.Y - 1)));
            probes.Add(new Point(mid.X, Math.Max(1, mid.Y - 2)));
        }
        else
        {
            // Building doorway in middle of an outdoor map (ScienceHouse, SeedShop, JojaMart, AnimalShop, ArchaeologyHouse) -> stand south (Y + 1)
            probes.Add(new Point(mid.X, Math.Min(mapH - 2, mid.Y + 1)));
            probes.Add(new Point(mid.X, Math.Min(mapH - 2, mid.Y + 2)));
            probes.Add(new Point(mid.X, Math.Max(1, mid.Y - 1)));
        }

        // Add subtle side fallbacks
        Point primary = probes[0];
        probes.Add(new Point(Math.Clamp(primary.X + 1, 1, mapW - 2), primary.Y));
        probes.Add(new Point(Math.Clamp(primary.X - 1, 1, mapW - 2), primary.Y));
        probes.Add(new Point(primary.X, Math.Clamp(primary.Y + 1, 1, mapH - 2)));
        probes.Add(new Point(primary.X, Math.Clamp(primary.Y - 1, 1, mapH - 2)));

        // Live-tested fix: standing on (or behind) Farm's NPCBarrier strip pins a child for hours, because vanilla samples the
        // bounding box edge inclusively and reports a collision one pixel before our barrier exemption applies.
        // East and South exits therefore stand on the first free tile on the Farm side of the strip.
        // (The North corridor is always exempt, so it keeps its original tiles.)
        if (isFarmBusStopEdge || isFarmForestEdge)
        {
            Point inward = isFarmBusStopEdge ? new Point(-1, 0) : new Point(0, -1);
            for (int i = 0; i < probes.Count; i++)
                probes[i] = StepInsideFarmBarrier(loc, probes[i], inward);
            primary = probes[0];
        }

        foreach (var p in probes)
        {
            if (GetStaticTileMoveCost(loc, p.X, p.Y, npc, allowGoalOverride: false) >= 0)
            {
                standTile = p;
                return true;
            }
        }

        Point? nearStatic = FindNearestStaticPassableTile(loc, primary, npc, maxRadius: 6);
        if (nearStatic.HasValue)
        {
            standTile = nearStatic.Value;
            return true;
        }

        Point adj = NpcActionExecutor.GetAdjacentWalkableTile(loc, primary, npc?.TilePoint ?? primary, npc);
        if (adj != Point.Zero)
        {
            standTile = adj;
            return true;
        }

        return false;
    }

    /// <summary>First tile past the last NPCBarrier found within 4 tiles of <paramref name="from"/> (unchanged when there is none).</summary>
    private static Point StepInsideFarmBarrier(GameLocation loc, Point from, Point inward)
    {
        Point result = from;
        for (int step = 0; step <= 4; step++)
        {
            Point tile = new(from.X + inward.X * step, from.Y + inward.Y * step);
            if (tile.X < 1 || tile.Y < 1)
                break;
            if (IsBarrierTile(loc, tile.X, tile.Y))
                result = new Point(Math.Max(1, tile.X + inward.X), Math.Max(1, tile.Y + inward.Y));
        }
        return result;
    }

    private static bool IsBarrierTile(GameLocation loc, int x, int y)
    {
        var back = loc.map?.GetLayer("Back");
        if (back == null || x < 0 || y < 0 || x >= back.LayerWidth || y >= back.LayerHeight)
            return false;
        return TryGetDirectTileProperty(back.Tiles[x, y], "NPCBarrier", out _);
    }

    /// <summary>
    /// Verified Stardew Valley 1.6 vanilla edge/door fallback coordinates for every edge in StaticValleyMapGraph
    /// (used only if a modded/unusual map omits standard warps/LockedDoorWarp metadata so legs NEVER abort or teleport!).
    /// </summary>
    private static bool TryGetVerifiedVanillaEdgeTile(string? fromMap, string? toMap, int mapW, int mapH, out Point tile)
    {
        tile = Point.Zero;
        if (string.IsNullOrWhiteSpace(fromMap) || string.IsNullOrWhiteSpace(toMap))
            return false;

        string key = $"{fromMap.Trim()}->{toMap.Trim()}";
        switch (key.ToLowerInvariant())
        {
            case "farm->busstop":          tile = new Point(Math.Max(2, mapW - 2), 16); return true;
            case "farm->backwoods":        tile = new Point(40, 1); return true;
            case "farm->forest":           tile = new Point(41, Math.Max(2, mapH - 2)); return true;
            case "busstop->farm":          tile = new Point(9, 23); return true;
            case "busstop->town":          tile = new Point(44, 23); return true;
            case "backwoods->farm":        tile = new Point(14, Math.Max(2, mapH - 2)); return true;
            case "backwoods->mountain":    tile = new Point(Math.Max(2, mapW - 2), 14); return true;
            case "mountain->backwoods":    tile = new Point(1, 14); return true;
            case "mountain->town":         tile = new Point(15, Math.Max(2, mapH - 2)); return true;
            case "mountain->sciencehouse": tile = new Point(12, 25); return true;
            case "forest->farm":           tile = new Point(68, 1); return true;
            case "forest->town":           tile = new Point(Math.Max(2, mapW - 2), 26); return true;
            case "forest->animalshop":     tile = new Point(90, 15); return true;
            case "town->busstop":          tile = new Point(1, 54); return true;
            case "town->mountain":         tile = new Point(80, 1); return true;
            case "town->forest":           tile = new Point(1, 90); return true;
            case "town->beach":            tile = new Point(54, Math.Max(2, mapH - 2)); return true;
            case "town->seedshop":         tile = new Point(43, 56); return true;
            case "town->jojamart":         tile = new Point(95, 50); return true;
            case "town->archaeologyhouse": tile = new Point(101, 89); return true;
            case "beach->town":            tile = new Point(38, 1); return true;
            case "beach->fishshop":        tile = new Point(30, 33); return true;
            case "fishshop->beach":        tile = new Point(3, 9); return true;
            default:                       return false;
        }
    }
}
