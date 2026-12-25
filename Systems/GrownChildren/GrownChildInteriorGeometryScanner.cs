using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// High-level structural layout classification produced by <see cref="GrownChildInteriorGeometryScanner"/>.
/// Covers vanilla Shed cottages, FarmHouse1 big cottages (on Farm or relocated), IslandFarmHouse,
/// and any modded/custom existing interior (DecoratableLocation or generic GameLocation).
/// </summary>
public enum InteriorLayoutKind
{
    Unknown = 0,
    ShedSingleRoom = 1,
    FarmHouse1MultiRoom = 2,
    CustomMultiRoom = 3,
    CustomSingleRoom = 4
}

/// <summary>Functional role inferred for a room or geometric sub-zone inside any child home.</summary>
public enum InteriorRoomRole
{
    General = 0,
    LivingRoom = 1,
    Bedroom = 2,
    Kitchen = 3,
    Hallway = 4,
    StudyOrExtra = 5,
    EntryZone = 6
}

/// <summary>Architectural corner orientation (requires 2 orthogonal solid/non-walkable sides).</summary>
public enum CornerOrientation
{
    NorthWest = 0,
    NorthEast = 1,
    SouthWest = 2,
    SouthEast = 3
}

/// <summary>Detected room or functional sub-zone inside an interior.</summary>
public sealed class InteriorRoomZone
{
    public string RoomId { get; }
    public InteriorRoomRole Role { get; internal set; }
    public Rectangle Bounds { get; }
    public IReadOnlySet<Point> Tiles { get; }
    public Point Center { get; }
    public int Area => Tiles.Count;
    public bool IsGeometricSubZone { get; }
    public bool HasKitchenOrFridge { get; internal set; }
    public bool HasBed { get; internal set; }
    public bool HasExitDoor { get; internal set; }
    public string? FloorZoneId { get; internal set; }
    public string? WallZoneId { get; internal set; }

    public InteriorRoomZone(
        string roomId,
        InteriorRoomRole role,
        Rectangle bounds,
        HashSet<Point> tiles,
        bool isGeometricSubZone,
        string? floorZoneId = null,
        string? wallZoneId = null)
    {
        RoomId = roomId;
        Role = role;
        Bounds = bounds;
        Tiles = tiles;
        IsGeometricSubZone = isGeometricSubZone;
        FloorZoneId = floorZoneId;
        WallZoneId = wallZoneId;

        if (tiles.Count > 0)
        {
            long sumX = 0;
            long sumY = 0;
            foreach (Point p in tiles)
            {
                sumX += p.X;
                sumY += p.Y;
            }
            Center = new Point((int)(sumX / tiles.Count), (int)(sumY / tiles.Count));
        }
        else
        {
            Center = bounds.Center;
        }
    }
}

/// <summary>Contiguous valid north-wall span where wall-mounted paintings, windows, or sconces may hang.</summary>
public sealed record InteriorWallSpan(
    string RoomId,
    InteriorRoomRole RoomRole,
    int StartX,
    int EndX,
    int WallY,
    int FloorY,
    int WallHeight,
    string? WallZoneId)
{
    public int Width => Math.Max(0, EndX - StartX + 1);
}

/// <summary>True architectural room corner (at least 2 orthogonal solid borders, never mid-floor).</summary>
public sealed record InteriorCornerSlot(
    Point Tile,
    string RoomId,
    InteriorRoomRole RoomRole,
    CornerOrientation Orientation,
    int DistanceFromExit,
    bool IsNorthBacked);

/// <summary>
/// Immutable per-scan architectural map of any indoor <see cref="GameLocation"/>.
/// 100% viewport-independent, null-safe, and compatible with vanilla cottages, relocated cottages,
/// IslandFarmHouse, and any custom/modded interior.
/// </summary>
public sealed class InteriorBlueprintMap
{
    public static InteriorBlueprintMap Empty { get; } = new(
        locationName: string.Empty,
        layoutKind: InteriorLayoutKind.Unknown,
        isDecoratableLocation: false,
        mapWidth: 0,
        mapHeight: 0,
        exitTile: Point.Zero,
        entrySeedTile: Point.Zero,
        reachableFloor: new HashSet<Point>(0),
        rooms: Array.Empty<InteriorRoomZone>(),
        wallSpans: Array.Empty<InteriorWallSpan>(),
        sacredTiles: new HashSet<Point>(0),
        cornerSlots: Array.Empty<InteriorCornerSlot>(),
        playerProtectedRects: Array.Empty<Rectangle>(),
        playerProtectedFloorRects: Array.Empty<Rectangle>(),
        playerProtectedWallRects: Array.Empty<Rectangle>(),
        playerProtectedTiles: new HashSet<Point>(0),
        floorZoneRoles: new Dictionary<string, InteriorRoomRole>(StringComparer.OrdinalIgnoreCase),
        wallZoneRoles: new Dictionary<string, InteriorRoomRole>(StringComparer.OrdinalIgnoreCase));

    public string LocationName { get; }
    public InteriorLayoutKind LayoutKind { get; }
    public bool IsDecoratableLocation { get; }
    public int MapWidth { get; }
    public int MapHeight { get; }
    public Point ExitTile { get; }
    public Point EntrySeedTile { get; }
    public IReadOnlySet<Point> ReachableFloor { get; }
    public IReadOnlyList<InteriorRoomZone> Rooms { get; }
    public IReadOnlyList<InteriorWallSpan> WallSpans { get; }
    public IReadOnlySet<Point> SacredTiles { get; }
    public IReadOnlyList<InteriorCornerSlot> CornerSlots { get; }
    /// <summary>Combined pixel-space bounding boxes (64px/tile) of all player-owned furniture, rugs, and objects.</summary>
    public IReadOnlyList<Rectangle> PlayerProtectedRects { get; }
    /// <summary>Pixel-space bounding boxes of player-owned floor furniture, rugs, and objects.</summary>
    public IReadOnlyList<Rectangle> PlayerProtectedFloorRects { get; }
    /// <summary>Pixel-space bounding boxes of player-owned wall furniture (paintings, windows, sconces).</summary>
    public IReadOnlyList<Rectangle> PlayerProtectedWallRects { get; }
    /// <summary>Tile-space set of all tiles occupied by player-owned floor furniture, rugs, or objects.</summary>
    public IReadOnlySet<Point> PlayerProtectedTiles { get; }
    public IReadOnlyDictionary<string, InteriorRoomRole> FloorZoneRoles { get; }
    public IReadOnlyDictionary<string, InteriorRoomRole> WallZoneRoles { get; }

    public bool IsValid => LayoutKind != InteriorLayoutKind.Unknown && ReachableFloor.Count > 0;
    public bool IsMultiRoom => LayoutKind is InteriorLayoutKind.FarmHouse1MultiRoom or InteriorLayoutKind.CustomMultiRoom
        || Rooms.Count(r => !r.IsGeometricSubZone) > 1;

    public InteriorBlueprintMap(
        string locationName,
        InteriorLayoutKind layoutKind,
        bool isDecoratableLocation,
        int mapWidth,
        int mapHeight,
        Point exitTile,
        Point entrySeedTile,
        HashSet<Point> reachableFloor,
        IReadOnlyList<InteriorRoomZone> rooms,
        IReadOnlyList<InteriorWallSpan> wallSpans,
        HashSet<Point> sacredTiles,
        IReadOnlyList<InteriorCornerSlot> cornerSlots,
        IReadOnlyList<Rectangle> playerProtectedRects,
        IReadOnlyList<Rectangle> playerProtectedFloorRects,
        IReadOnlyList<Rectangle> playerProtectedWallRects,
        HashSet<Point> playerProtectedTiles,
        Dictionary<string, InteriorRoomRole> floorZoneRoles,
        Dictionary<string, InteriorRoomRole> wallZoneRoles)
    {
        LocationName = locationName;
        LayoutKind = layoutKind;
        IsDecoratableLocation = isDecoratableLocation;
        MapWidth = mapWidth;
        MapHeight = mapHeight;
        ExitTile = exitTile;
        EntrySeedTile = entrySeedTile;
        ReachableFloor = reachableFloor;
        Rooms = rooms;
        WallSpans = wallSpans;
        SacredTiles = sacredTiles;
        CornerSlots = cornerSlots;
        PlayerProtectedRects = playerProtectedRects;
        PlayerProtectedFloorRects = playerProtectedFloorRects;
        PlayerProtectedWallRects = playerProtectedWallRects;
        PlayerProtectedTiles = playerProtectedTiles;
        FloorZoneRoles = floorZoneRoles;
        WallZoneRoles = wallZoneRoles;
    }

    public InteriorRoomZone? FindPrimaryRoom(InteriorRoomRole role)
    {
        InteriorRoomZone? best = null;
        for (int i = 0; i < Rooms.Count; i++)
        {
            var r = Rooms[i];
            if (r.Role != role)
                continue;
            if (best == null || r.Area > best.Area)
                best = r;
        }
        return best;
    }

    public InteriorRoomZone? FindRoomContaining(Point tile)
    {
        for (int i = 0; i < Rooms.Count; i++)
        {
            if (Rooms[i].Tiles.Contains(tile))
                return Rooms[i];
        }
        return null;
    }

    public bool IntersectsPlayerProtectedFloor(Rectangle pixelProbe)
    {
        for (int i = 0; i < PlayerProtectedFloorRects.Count; i++)
        {
            if (PlayerProtectedFloorRects[i].Intersects(pixelProbe))
                return true;
        }
        return false;
    }

    public bool IntersectsPlayerProtectedWall(Rectangle pixelProbe)
    {
        for (int i = 0; i < PlayerProtectedWallRects.Count; i++)
        {
            if (PlayerProtectedWallRects[i].Intersects(pixelProbe))
                return true;
        }
        return false;
    }
}

/// <summary>
/// Universal, viewport-independent, 60-FPS-safe interior geometry scanner for Valley Buddies v9.4.0+.
/// Works on ChildCottage (Maps/Shed 13x14), BigChildCottage (Maps/FarmHouse1 30x12), relocated cottages,
/// IslandFarmHouse, and any modded/custom existing house (DecoratableLocation or generic GameLocation).
/// </summary>
public static class GrownChildInteriorGeometryScanner
{
    private const int MaxScanTiles = 8192;
    private const int MinBottleneckRoomArea = 12;

    private static readonly Point[] CardinalOffsets =
    {
        new(0, 1), new(1, 0), new(-1, 0), new(0, -1)
    };

    // v9.4.0 Phase 2B.5 (C2): corridor tracing order N->E->W->S keeps sacred BFS paths hugging protected doorways/walls
    // instead of flooding open rooms along the south edge.
    private static readonly Point[] CorridorOffsets =
    {
        new(0, -1), new(1, 0), new(-1, 0), new(0, 1)
    };

    /// <summary>
    /// Scans <paramref name="loc"/> and returns an immutable <see cref="InteriorBlueprintMap"/>.
    /// Never throws on null, outdoor, or empty/malformed maps (returns <see cref="InteriorBlueprintMap.Empty"/>).
    /// </summary>
    public static InteriorBlueprintMap Scan(GameLocation? loc, string? childNpcId = null)
    {
        if (loc == null || loc.IsOutdoors || loc.map?.Layers == null || loc.map.Layers.Count == 0)
            return InteriorBlueprintMap.Empty;

        try
        {
            var backLayer = loc.map.GetLayer("Back");
            if (backLayer == null)
                return InteriorBlueprintMap.Empty;

            int mapW = loc.map.Layers[0].LayerWidth;
            int mapH = loc.map.Layers[0].LayerHeight;
            if (mapW <= 2 || mapH <= 2)
                return InteriorBlueprintMap.Empty;

            var bldgLayer = loc.map.GetLayer("Buildings");
            var frontLayer = loc.map.GetLayer("Front");
            DecoratableLocation? decor = loc as DecoratableLocation;

            // Ensure DecoratableLocation wallpaper/floor rectangles are loaded if available
            if (decor != null)
            {
                try
                {
                    if ((decor.floorIDs == null || decor.floorIDs.Count == 0)
                        && (decor.wallpaperIDs == null || decor.wallpaperIDs.Count == 0))
                    {
                        decor.ReadWallpaperAndFloorTileData();
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] ReadWallpaperAndFloorTileData skipped for '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
                }
            }

            // 1. Collect warps, doors, and static exit tile
            Point exitTile = ResolveExitTileSafe(loc, mapW, mapH);
            var warpAndDoorTiles = CollectWarpAndDoorTiles(loc, exitTile, mapW, mapH);

            // 2. BFS static walkable floor from entry seed (viewport-independent, ignores decor so room geometry stays stable)
            Point entrySeed = FindEntrySeedTile(loc, backLayer, bldgLayer, mapW, mapH, exitTile, warpAndDoorTiles);
            var reachableFloor = ComputeStaticReachableFloor(loc, backLayer, bldgLayer, mapW, mapH, entrySeed, warpAndDoorTiles);
            if (reachableFloor.Count == 0)
                return InteriorBlueprintMap.Empty;

            // 3. Collect player-protected rectangles (furniture, rugs, wall items, objects) + beds + kitchen/fridge
            CollectPlayerProtectedData(
                loc,
                childNpcId,
                mapW,
                mapH,
                out var protectedAllRects,
                out var protectedFloorRects,
                out var protectedWallRects,
                out var protectedTiles,
                out var tallPlayerWallBlockingTiles,
                out var playerInteractiveTargets);

            var bedApronTiles = new HashSet<Point>();
            var bedAnchorTiles = new List<Point>();
            var bedFootTargets = new List<Point>();
            CollectBeds(loc, mapW, mapH, bedApronTiles, bedAnchorTiles, bedFootTargets);

            var kitchenTiles = CollectKitchenAndFridgeTiles(loc, reachableFloor, mapW, mapH);

            // 4. Detect rooms (DecoratableLocation multi-floor, bottleneck split, or single-room functional sub-zones)
            var rooms = DetectRooms(
                loc,
                decor,
                reachableFloor,
                exitTile,
                entrySeed,
                bedAnchorTiles,
                kitchenTiles,
                out bool usedRealMultiRoomSplit,
                out var bottleneckTiles,
                out var floorZoneRoles,
                out var wallZoneRoles);

            // 5. Determine overall layout kind
            InteriorLayoutKind layoutKind = ClassifyLayoutKind(loc, decor, mapW, mapH, rooms, usedRealMultiRoomSplit);

            // 6. Compute SacredTiles (Claude REQ): entry apron + warps + kitchen/fridge + beds + player chest fronts + BFS corridors
            var sacredTiles = ComputeSacredTiles(
                reachableFloor,
                exitTile,
                entrySeed,
                warpAndDoorTiles,
                bottleneckTiles,
                bedApronTiles,
                bedFootTargets,
                kitchenTiles,
                playerInteractiveTargets);

            // 7. Extract valid north WallSpans per room (excluding baked windows/hoods, player wall items, tall player furniture)
            var wallSpans = DetectNorthWallSpans(
                loc,
                decor,
                backLayer,
                bldgLayer,
                frontLayer,
                mapW,
                mapH,
                reachableFloor,
                rooms,
                warpAndDoorTiles,
                kitchenTiles,
                protectedWallRects,
                tallPlayerWallBlockingTiles);

            // 8. Extract true architectural CornerSlots (2+ orthogonal solid borders, never mid-floor)
            var cornerSlots = DetectCornerSlots(
                reachableFloor,
                rooms,
                sacredTiles,
                protectedTiles,
                exitTile);

            return new InteriorBlueprintMap(
                locationName: loc.NameOrUniqueName ?? string.Empty,
                layoutKind: layoutKind,
                isDecoratableLocation: decor != null,
                mapWidth: mapW,
                mapHeight: mapH,
                exitTile: exitTile,
                entrySeedTile: entrySeed,
                reachableFloor: reachableFloor,
                rooms: rooms,
                wallSpans: wallSpans,
                sacredTiles: sacredTiles,
                cornerSlots: cornerSlots,
                playerProtectedRects: protectedAllRects,
                playerProtectedFloorRects: protectedFloorRects,
                playerProtectedWallRects: protectedWallRects,
                playerProtectedTiles: protectedTiles,
                floorZoneRoles: floorZoneRoles,
                wallZoneRoles: wallZoneRoles);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] Scan failed safely for '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
            return InteriorBlueprintMap.Empty;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. Entry, Warps & Static Walkable Floor BFS
    // ─────────────────────────────────────────────────────────────────────────

    private static Point ResolveExitTileSafe(GameLocation loc, int mapW, int mapH)
    {
        Point exit = GrownChildHouseholdRoutineService.FindIndoorExitTile(loc);
        if (exit != Point.Zero)
            return exit;

        if (loc.warps != null && loc.warps.Count > 0)
        {
            var w = loc.warps[0];
            if (w != null)
                return new Point(Math.Clamp(w.X, 0, mapW - 1), Math.Clamp(w.Y, 0, mapH - 1));
        }

        return new Point(mapW / 2, Math.Max(1, mapH - 2));
    }

    private static HashSet<Point> CollectWarpAndDoorTiles(GameLocation loc, Point exitTile, int mapW, int mapH)
    {
        var set = new HashSet<Point>();
        if (exitTile != Point.Zero)
            set.Add(exitTile);

        if (loc.warps != null)
        {
            for (int i = 0; i < loc.warps.Count; i++)
            {
                var w = loc.warps[i];
                if (w != null)
                    set.Add(new Point(w.X, w.Y));
            }
        }

        if (loc.doors != null)
        {
            foreach (var kv in loc.doors.Pairs)
                set.Add(kv.Key);
        }

        // Scan Buildings/Back properties for Warp/Door/Stair/Cellar/Ladder/Exit actions
        for (int y = 0; y < mapH; y++)
        {
            for (int x = 0; x < mapW; x++)
            {
                string? bAct = loc.doesTileHaveProperty(x, y, "Action", "Buildings");
                string? backTouch = loc.doesTileHaveProperty(x, y, "TouchAction", "Back");
                string? bTouch = loc.doesTileHaveProperty(x, y, "TouchAction", "Buildings");
                if (ContainsAnyToken(bAct, "Warp", "Door", "Stair", "Cellar", "Exit", "Ladder")
                    || ContainsAnyToken(backTouch, "Warp", "Door", "Stair", "Cellar", "Exit", "Ladder")
                    || ContainsAnyToken(bTouch, "Warp", "Door", "Stair", "Cellar", "Exit", "Ladder"))
                {
                    set.Add(new Point(x, y));
                }
            }
        }

        return set;
    }

    private static bool IsStaticFloorTile(
        GameLocation loc,
        xTile.Layers.Layer backLayer,
        xTile.Layers.Layer? bldgLayer,
        int mapW,
        int mapH,
        int x,
        int y,
        HashSet<Point> warps,
        bool allowWarp = false)
    {
        if (x < 0 || y < 0 || x >= mapW || y >= mapH)
            return false;
        if (x >= backLayer.LayerWidth || y >= backLayer.LayerHeight || backLayer.Tiles[x, y] == null)
            return false;
        if (!allowWarp && warps.Contains(new Point(x, y)))
            return false;
        if (string.Equals(loc.doesTileHaveProperty(x, y, "Passable", "Back"), "F", StringComparison.OrdinalIgnoreCase))
            return false;

        if (bldgLayer != null && x < bldgLayer.LayerWidth && y < bldgLayer.LayerHeight && bldgLayer.Tiles[x, y] != null)
        {
            bool passableBldg = string.Equals(loc.doesTileHaveProperty(x, y, "Passable", "Buildings"), "T", StringComparison.OrdinalIgnoreCase)
                || loc.doesTileHaveProperty(x, y, "Shadow", "Buildings") != null;
            if (!passableBldg)
                return false;
        }

        return true;
    }

    private static Point FindEntrySeedTile(
        GameLocation loc,
        xTile.Layers.Layer backLayer,
        xTile.Layers.Layer? bldgLayer,
        int mapW,
        int mapH,
        Point exitTile,
        HashSet<Point> warps)
    {
        if (exitTile != Point.Zero)
        {
            Point[] immediate =
            {
                new(exitTile.X, exitTile.Y - 1),
                new(exitTile.X, exitTile.Y - 2),
                new(exitTile.X - 1, exitTile.Y - 1),
                new(exitTile.X + 1, exitTile.Y - 1),
                new(exitTile.X, exitTile.Y + 1),
                new(exitTile.X - 1, exitTile.Y),
                new(exitTile.X + 1, exitTile.Y)
            };
            for (int i = 0; i < immediate.Length; i++)
            {
                Point p = immediate[i];
                if (IsStaticFloorTile(loc, backLayer, bldgLayer, mapW, mapH, p.X, p.Y, warps, allowWarp: false))
                    return p;
            }

            for (int r = 1; r <= 5; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                            continue;
                        int tx = exitTile.X + dx;
                        int ty = exitTile.Y - 1 + dy;
                        if (IsStaticFloorTile(loc, backLayer, bldgLayer, mapW, mapH, tx, ty, warps, allowWarp: false))
                            return new Point(tx, ty);
                    }
                }
            }
        }

        Point center = new(mapW / 2, mapH / 2);
        int maxR = Math.Max(mapW, mapH);
        for (int r = 0; r <= maxR; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    int tx = center.X + dx;
                    int ty = center.Y + dy;
                    if (IsStaticFloorTile(loc, backLayer, bldgLayer, mapW, mapH, tx, ty, warps, allowWarp: false))
                        return new Point(tx, ty);
                }
            }
        }

        return Point.Zero;
    }

    private static HashSet<Point> ComputeStaticReachableFloor(
        GameLocation loc,
        xTile.Layers.Layer backLayer,
        xTile.Layers.Layer? bldgLayer,
        int mapW,
        int mapH,
        Point seed,
        HashSet<Point> warps)
    {
        var result = new HashSet<Point>(256);
        if (seed == Point.Zero)
            return result;

        var queue = new Queue<Point>(256);
        result.Add(seed);
        queue.Enqueue(seed);

        while (queue.Count > 0 && result.Count < MaxScanTiles)
        {
            Point cur = queue.Dequeue();
            for (int i = 0; i < CardinalOffsets.Length; i++)
            {
                int nx = cur.X + CardinalOffsets[i].X;
                int ny = cur.Y + CardinalOffsets[i].Y;
                Point next = new(nx, ny);
                if (result.Contains(next))
                    continue;
                if (!IsStaticFloorTile(loc, backLayer, bldgLayer, mapW, mapH, nx, ny, warps, allowWarp: false))
                    continue;
                result.Add(next);
                if (result.Count >= MaxScanTiles)
                    break;
                queue.Enqueue(next);
            }
        }

        return result;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. Player Protection, Beds & Kitchen/Fridge Detection
    // ─────────────────────────────────────────────────────────────────────────

    private static bool IsChildOrStarterManagedFurniture(Furniture f, string? childNpcId)
    {
        if (f.modData == null)
            return false;
        if (f.modData.ContainsKey(GrownChildBuildingCatalogService.StarterDecorModDataKey))
            return true;
        if (f.modData.TryGetValue(GrownChildHomeDecorService.AutoDecorModDataKey, out string? oid))
        {
            if (string.IsNullOrWhiteSpace(childNpcId)
                || string.Equals(oid, childNpcId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsChildManagedObject(StardewValley.Object obj, string? childNpcId)
    {
        if (obj.modData == null)
            return false;
        if (obj.modData.TryGetValue(GrownChildMiniFarmService.MiniFarmOwnerModDataKey, out string? mfOwner)
            && (string.IsNullOrWhiteSpace(childNpcId) || string.Equals(mfOwner, childNpcId, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        if (obj.modData.TryGetValue(GrownChildRanchService.RanchOwnerModDataKey, out string? rOwner)
            && (string.IsNullOrWhiteSpace(childNpcId) || string.Equals(rOwner, childNpcId, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        return false;
    }

    private static void CollectPlayerProtectedData(
        GameLocation loc,
        string? childNpcId,
        int mapW,
        int mapH,
        out List<Rectangle> allRects,
        out List<Rectangle> floorRects,
        out List<Rectangle> wallRects,
        out HashSet<Point> protectedTiles,
        out HashSet<Point> tallWallBlockingFloorTiles,
        out List<Point> playerInteractiveTargets)
    {
        allRects = new List<Rectangle>();
        floorRects = new List<Rectangle>();
        wallRects = new List<Rectangle>();
        protectedTiles = new HashSet<Point>();
        tallWallBlockingFloorTiles = new HashSet<Point>();
        playerInteractiveTargets = new List<Point>();

        if (loc.furniture != null)
        {
            for (int i = 0; i < loc.furniture.Count; i++)
            {
                var f = loc.furniture[i];
                if (f == null || IsChildOrStarterManagedFurniture(f, childNpcId))
                    continue;

                int ft = f.furniture_type.Value;
                bool isWall = ft is Furniture.painting or Furniture.window or Furniture.sconce;
                int tw = Math.Max(1, Math.Max(f.getTilesWide(), f.boundingBox.Width / 64));
                int th = Math.Max(1, Math.Max(f.getTilesHigh(), f.boundingBox.Height / 64));
                int tx = (int)f.TileLocation.X;
                int ty = (int)f.TileLocation.Y;
                Rectangle rect = isWall
                    ? new Rectangle(tx * 64, ty * 64, tw * 64, Math.Max(128, th * 64))
                    : new Rectangle(tx * 64, ty * 64, tw * 64, th * 64);

                allRects.Add(rect);
                if (isWall)
                {
                    wallRects.Add(rect);
                }
                else
                {
                    floorRects.Add(rect);
                    bool isTallPiece = ft is Furniture.bookcase or Furniture.fireplace or Furniture.lamp or Furniture.dresser
                        || f is TV or FishTankFurniture
                        || (f.defaultSourceRect.Height >= 32 && ft != Furniture.rug && ft != Furniture.chair);

                    for (int dx = 0; dx < tw; dx++)
                    {
                        for (int dy = 0; dy < th; dy++)
                        {
                            int px = tx + dx;
                            int py = ty + dy;
                            if (px >= 0 && py >= 0 && px < mapW && py < mapH)
                            {
                                Point pt = new(px, py);
                                protectedTiles.Add(pt);
                                if (isTallPiece)
                                    tallWallBlockingFloorTiles.Add(pt);
                            }
                        }
                    }

                    // Keep front tile reachable for player chests / storage / TV / interactive pieces
                    if (f is StorageFurniture or TV or BedFurniture || f.IsTable())
                    {
                        playerInteractiveTargets.Add(new Point(tx + tw / 2, ty + th));
                    }
                }
            }
        }

        if (loc.objects != null)
        {
            foreach (var kv in loc.objects.Pairs)
            {
                if (kv.Value == null || IsChildManagedObject(kv.Value, childNpcId))
                    continue;

                int tx = (int)kv.Key.X;
                int ty = (int)kv.Key.Y;
                if (tx < 0 || ty < 0 || tx >= mapW || ty >= mapH)
                    continue;

                Rectangle rect = new(tx * 64, ty * 64, 64, 64);
                allRects.Add(rect);
                floorRects.Add(rect);
                Point objPt = new(tx, ty);
                protectedTiles.Add(objPt);

                if (kv.Value.bigCraftable.Value)
                    tallWallBlockingFloorTiles.Add(objPt);

                // Protect front tile of every player chest, machine, workbench, or placed object
                playerInteractiveTargets.Add(new Point(tx, ty + 1));
                playerInteractiveTargets.Add(objPt);
            }
        }
    }

    private static void CollectBeds(GameLocation loc, int mapW, int mapH, HashSet<Point> bedApronTiles, List<Point> bedAnchorTiles, List<Point> bedFootTargets)
    {
        if (loc.furniture == null)
            return;

        for (int i = 0; i < loc.furniture.Count; i++)
        {
            if (loc.furniture[i] is not BedFurniture bed)
                continue;

            Rectangle bb = bed.GetBoundingBox();
            int x0 = Math.Max(0, bb.Left / 64 - 1);
            int y0 = Math.Max(0, bb.Top / 64 - 1);
            int x1 = Math.Min(mapW - 1, (bb.Right - 1) / 64 + 1);
            int y1 = Math.Min(mapH - 1, (bb.Bottom - 1) / 64 + 1);
            for (int x = x0; x <= x1; x++)
            {
                for (int y = y0; y <= y1; y++)
                    bedApronTiles.Add(new Point(x, y));
            }

            Point spot = bed.GetBedSpot();
            if (spot != Point.Zero)
                bedAnchorTiles.Add(spot);
            Point foot = new(Math.Clamp(bb.Left / 64, 0, mapW - 1), Math.Clamp((bb.Bottom - 1) / 64 + 1, 0, mapH - 1));
            bedAnchorTiles.Add(foot);
            bedFootTargets.Add(foot);
        }
    }

    private static HashSet<Point> CollectKitchenAndFridgeTiles(GameLocation loc, HashSet<Point> reachableFloor, int mapW, int mapH)
    {
        var kitchen = new HashSet<Point>();

        try
        {
            Point? fridge = loc.GetFridgePosition();
            if (fridge.HasValue && fridge.Value != Point.Zero)
            {
                kitchen.Add(fridge.Value);
                kitchen.Add(new Point(fridge.Value.X, fridge.Value.Y + 1));
            }
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] GetFridgePosition skipped for '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
        }

        var scanned = new HashSet<Point>(reachableFloor.Count + 64);
        foreach (Point p in reachableFloor)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = p.X + dx;
                    int y = p.Y + dy;
                    if (x < 0 || y < 0 || x >= mapW || y >= mapH)
                        continue;
                    Point cand = new(x, y);
                    if (!scanned.Add(cand))
                        continue;

                    string? bAct = loc.doesTileHaveProperty(x, y, "Action", "Buildings");
                    string? backTouch = loc.doesTileHaveProperty(x, y, "TouchAction", "Back");
                    if (ContainsAnyToken(bAct, "Kitchen", "Fridge")
                        || ContainsAnyToken(backTouch, "Kitchen", "Fridge"))
                    {
                        kitchen.Add(cand);
                        kitchen.Add(new Point(x, y + 1));
                    }
                }
            }
        }

        return kitchen;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. Universal Room Detection & Role Inference
    // ─────────────────────────────────────────────────────────────────────────

    private static List<InteriorRoomZone> DetectRooms(
        GameLocation loc,
        DecoratableLocation? decor,
        HashSet<Point> reachableFloor,
        Point exitTile,
        Point entrySeed,
        List<Point> bedAnchorTiles,
        HashSet<Point> kitchenTiles,
        out bool usedRealMultiRoomSplit,
        out HashSet<Point> bottleneckTiles,
        out Dictionary<string, InteriorRoomRole> floorZoneRoles,
        out Dictionary<string, InteriorRoomRole> wallZoneRoles)
    {
        usedRealMultiRoomSplit = false;
        bottleneckTiles = new HashSet<Point>();
        floorZoneRoles = new Dictionary<string, InteriorRoomRole>(StringComparer.OrdinalIgnoreCase);
        wallZoneRoles = new Dictionary<string, InteriorRoomRole>(StringComparer.OrdinalIgnoreCase);

        // Path A: DecoratableLocation with multiple FloorIDs (FarmHouse1, IslandFarmHouse, modded farmhouses)
        if (decor != null)
        {
            var floorIds = decor.floorIDs;
            var floorTilesMap = decor.floorTiles;
            bool hasMultiFloorData = (floorIds != null && floorIds.Count > 1)
                || (floorTilesMap != null && floorTilesMap.Count > 1);

            if (hasMultiFloorData)
            {
                var roomTilesByKey = new Dictionary<string, HashSet<Point>>(StringComparer.OrdinalIgnoreCase);
                var unassigned = new HashSet<Point>();

                // Pre-index tile -> floorZoneId directly from SDV 1.6 decor.floorTiles (exact even for L-shaped rooms!)
                var tileToFloorZone = new Dictionary<Point, string>();
                if (floorTilesMap != null)
                {
                    foreach (var kv in floorTilesMap)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null)
                            continue;
                        for (int i = 0; i < kv.Value.Count; i++)
                        {
                            var v = kv.Value[i];
                            tileToFloorZone[new Point((int)v.X, (int)v.Y)] = kv.Key;
                        }
                    }
                }

                List<Rectangle>? floorRects = null;
                if (tileToFloorZone.Count == 0)
                {
                    try { floorRects = decor.getFloors(); }
                    catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] getFloors skipped: {ex.Message}", LogLevel.Trace); }
                }

                foreach (Point pt in reachableFloor)
                {
                    string? matchedId = null;

                    if (tileToFloorZone.TryGetValue(pt, out string? exactZone))
                    {
                        matchedId = exactZone;
                    }
                    else
                    {
                        try
                        {
                            string? fid = decor.GetFloorID(pt.X, pt.Y);
                            if (!string.IsNullOrWhiteSpace(fid))
                                matchedId = fid;
                        }
                        catch (Exception ex)
                        {
                            ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] GetFloorID skipped: {ex.Message}", LogLevel.Trace);
                        }
                    }

                    if (matchedId == null && floorRects != null)
                    {
                        for (int i = 0; i < floorRects.Count; i++)
                        {
                            if (floorRects[i].Contains(pt))
                            {
                                matchedId = (floorIds != null && i < floorIds.Count && !string.IsNullOrWhiteSpace(floorIds[i]))
                                    ? floorIds[i]
                                    : $"Room_{i}";
                                break;
                            }
                        }
                    }

                    if (matchedId != null)
                    {
                        if (!roomTilesByKey.TryGetValue(matchedId, out var set))
                        {
                            set = new HashSet<Point>();
                            roomTilesByKey[matchedId] = set;
                        }
                        set.Add(pt);
                    }
                    else
                    {
                        unassigned.Add(pt);
                    }
                }

                // Assign any doorway/edge tiles outside floor rects to their nearest neighbor room
                AttachUnassignedTilesToNearestRoom(unassigned, roomTilesByKey);

                if (roomTilesByKey.Count > 1)
                {
                    var builtRooms = new List<InteriorRoomZone>(roomTilesByKey.Count);
                    foreach (var kv in roomTilesByKey)
                    {
                        if (kv.Value.Count == 0)
                            continue;
                        Rectangle bounds = ComputeBounds(kv.Value);
                        builtRooms.Add(new InteriorRoomZone(
                            roomId: kv.Key,
                            role: InteriorRoomRole.General,
                            bounds: bounds,
                            tiles: kv.Value,
                            isGeometricSubZone: false,
                            floorZoneId: kv.Key));
                    }

                    if (builtRooms.Count > 1)
                    {
                        usedRealMultiRoomSplit = true;
                        ClassifyRoomRoles(builtRooms, exitTile, entrySeed, bedAnchorTiles, kitchenTiles);
                        MapDecorZoneRoles(decor, builtRooms, floorZoneRoles, wallZoneRoles);
                        // Also collect inter-room doorway tiles for sacred corridor preservation
                        bottleneckTiles = FindInterRoomDoorwayTiles(builtRooms, reachableFloor);
                        return builtRooms;
                    }
                }
            }
        }

        // Path B: Generic GameLocation or single-FloorID multi-room interior -> try bottleneck segmentation
        if (TrySegmentByBottlenecks(reachableFloor, out var segmentedRooms, out bottleneckTiles))
        {
            usedRealMultiRoomSplit = true;
            ClassifyRoomRoles(segmentedRooms, exitTile, entrySeed, bedAnchorTiles, kitchenTiles);
            if (decor != null)
                MapDecorZoneRoles(decor, segmentedRooms, floorZoneRoles, wallZoneRoles);
            return segmentedRooms;
        }

        // Path C: True single-room interior (Maps/Shed 13x14 or custom 1-room cabin) -> geometric functional sub-zones
        var subZones = BuildSingleRoomSubZones(reachableFloor, exitTile, entrySeed, bedAnchorTiles, kitchenTiles, decor);
        if (decor != null)
            MapDecorZoneRoles(decor, subZones, floorZoneRoles, wallZoneRoles);
        return subZones;
    }

    private static void AttachUnassignedTilesToNearestRoom(
        HashSet<Point> unassigned,
        Dictionary<string, HashSet<Point>> roomTilesByKey)
    {
        if (unassigned.Count == 0 || roomTilesByKey.Count == 0)
            return;

        foreach (Point pt in unassigned)
        {
            string? bestKey = null;
            int bestDistSq = int.MaxValue;
            foreach (var kv in roomTilesByKey)
            {
                foreach (Point rt in kv.Value)
                {
                    int dx = pt.X - rt.X;
                    int dy = pt.Y - rt.Y;
                    int dSq = dx * dx + dy * dy;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestKey = kv.Key;
                        if (dSq == 1)
                            break;
                    }
                }
                if (bestDistSq == 1)
                    break;
            }
            if (bestKey != null)
                roomTilesByKey[bestKey].Add(pt);
        }
    }

    private static HashSet<Point> FindInterRoomDoorwayTiles(List<InteriorRoomZone> rooms, HashSet<Point> reachableFloor)
    {
        var doorways = new HashSet<Point>();
        var ownerByTile = new Dictionary<Point, string>(reachableFloor.Count);
        for (int i = 0; i < rooms.Count; i++)
        {
            foreach (Point p in rooms[i].Tiles)
                ownerByTile[p] = rooms[i].RoomId;
        }

        foreach (var kv in ownerByTile)
        {
            Point p = kv.Key;
            string myRoom = kv.Value;
            for (int i = 0; i < CardinalOffsets.Length; i++)
            {
                Point n = new(p.X + CardinalOffsets[i].X, p.Y + CardinalOffsets[i].Y);
                if (ownerByTile.TryGetValue(n, out string? otherRoom)
                    && !string.Equals(myRoom, otherRoom, StringComparison.OrdinalIgnoreCase))
                {
                    doorways.Add(p);
                    break;
                }
            }
        }
        return doorways;
    }

    private static bool TrySegmentByBottlenecks(
        HashSet<Point> reachableFloor,
        out List<InteriorRoomZone> rooms,
        out HashSet<Point> bottleneckTiles)
    {
        rooms = new List<InteriorRoomZone>();
        bottleneckTiles = new HashSet<Point>();

        if (reachableFloor.Count < MinBottleneckRoomArea * 2 + 4)
            return false;

        // Detect narrow doorway tiles (contiguous span <= 2 tiles bounded by walls on both opposing sides)
        var candidates = new HashSet<Point>();
        foreach (Point p in reachableFloor)
        {
            int hSpan = MeasureSpan(reachableFloor, p, dx: 1, dy: 0);
            int vSpan = MeasureSpan(reachableFloor, p, dx: 0, dy: 1);

            bool narrowHorizontalPassage = hSpan <= 2 && vSpan >= 3;
            bool narrowVerticalPassage = vSpan <= 2 && hSpan >= 3;
            if (narrowHorizontalPassage || narrowVerticalPassage)
            {
                // Avoid flagging outer perimeter corners as bottlenecks
                if (HasOppositeWalkableNeighbors(reachableFloor, p, horizontal: narrowVerticalPassage))
                    candidates.Add(p);
            }
        }

        if (candidates.Count == 0 || candidates.Count > reachableFloor.Count / 3)
            return false;

        // Flood-fill remaining tiles to find substantial room components
        var remaining = new HashSet<Point>(reachableFloor);
        remaining.ExceptWith(candidates);

        var visited = new HashSet<Point>(remaining.Count);
        var components = new List<HashSet<Point>>();

        foreach (Point start in remaining)
        {
            if (visited.Contains(start))
                continue;
            var comp = new HashSet<Point>();
            var q = new Queue<Point>();
            visited.Add(start);
            comp.Add(start);
            q.Enqueue(start);
            while (q.Count > 0)
            {
                Point cur = q.Dequeue();
                for (int i = 0; i < CardinalOffsets.Length; i++)
                {
                    Point next = new(cur.X + CardinalOffsets[i].X, cur.Y + CardinalOffsets[i].Y);
                    if (!remaining.Contains(next) || visited.Contains(next))
                        continue;
                    visited.Add(next);
                    comp.Add(next);
                    q.Enqueue(next);
                }
            }
            components.Add(comp);
        }

        var substantial = components.Where(c => c.Count >= MinBottleneckRoomArea).OrderByDescending(c => c.Count).ToList();
        if (substantial.Count < 2)
            return false;

        // Merge tiny non-substantial pockets back into bottleneckTiles
        var hallTiles = new HashSet<Point>(candidates);
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i].Count < MinBottleneckRoomArea)
                hallTiles.UnionWith(components[i]);
        }

        for (int i = 0; i < substantial.Count; i++)
        {
            var tiles = substantial[i];
            rooms.Add(new InteriorRoomZone(
                roomId: $"Room_{i + 1}",
                role: InteriorRoomRole.General,
                bounds: ComputeBounds(tiles),
                tiles: tiles,
                isGeometricSubZone: false));
        }

        if (hallTiles.Count > 0)
        {
            rooms.Add(new InteriorRoomZone(
                roomId: "Hallway",
                role: InteriorRoomRole.Hallway,
                bounds: ComputeBounds(hallTiles),
                tiles: hallTiles,
                isGeometricSubZone: false));
        }

        bottleneckTiles = hallTiles;
        return true;
    }

    private static int MeasureSpan(HashSet<Point> floor, Point p, int dx, int dy)
    {
        int count = 1;
        for (int step = 1; step <= 4; step++)
        {
            if (floor.Contains(new Point(p.X + dx * step, p.Y + dy * step))) count++;
            else break;
        }
        for (int step = 1; step <= 4; step++)
        {
            if (floor.Contains(new Point(p.X - dx * step, p.Y - dy * step))) count++;
            else break;
        }
        return count;
    }

    private static bool HasOppositeWalkableNeighbors(HashSet<Point> floor, Point p, bool horizontal)
    {
        if (horizontal)
            return floor.Contains(new Point(p.X - 1, p.Y)) && floor.Contains(new Point(p.X + 1, p.Y));
        return floor.Contains(new Point(p.X, p.Y - 1)) && floor.Contains(new Point(p.X, p.Y + 1));
    }

    private static List<InteriorRoomZone> BuildSingleRoomSubZones(
        HashSet<Point> reachableFloor,
        Point exitTile,
        Point entrySeed,
        List<Point> bedAnchorTiles,
        HashSet<Point> kitchenTiles,
        DecoratableLocation? decor)
    {
        Rectangle overall = ComputeBounds(reachableFloor);
        string? singleFloorId = (decor?.floorIDs != null && decor.floorIDs.Count == 1) ? decor.floorIDs[0] : null;
        string? singleWallId = (decor?.wallpaperIDs != null && decor.wallpaperIDs.Count == 1) ? decor.wallpaperIDs[0] : null;

        // Determine bed wing side from real bed if present, otherwise default to north-east wing (matches Maps/Shed)
        int midX = overall.Left + overall.Width / 2;
        int midY = overall.Top + overall.Height / 2;
        bool bedOnRight = true;
        if (bedAnchorTiles.Count > 0)
        {
            bedOnRight = bedAnchorTiles[0].X >= midX;
        }

        Point exitRef = entrySeed != Point.Zero ? entrySeed : exitTile;
        var entryTiles = new HashSet<Point>();
        var bedTiles = new HashSet<Point>();
        var kitchenZoneTiles = new HashSet<Point>();
        var livingTiles = new HashSet<Point>();

        foreach (Point p in reachableFloor)
        {
            if (exitRef != Point.Zero
                && Math.Abs(p.X - exitRef.X) <= 1
                && p.Y >= Math.Max(overall.Top + 2, exitRef.Y - 2))
            {
                entryTiles.Add(p);
                continue;
            }

            if (kitchenTiles.Count > 0 && kitchenTiles.Any(k => Math.Abs(k.X - p.X) <= 2 && Math.Abs(k.Y - p.Y) <= 2))
            {
                kitchenZoneTiles.Add(p);
                continue;
            }

            bool inBedSide = bedOnRight
                ? (p.X >= midX + 2 && p.Y <= midY + 1)
                : (p.X <= midX - 2 && p.Y <= midY + 1);
            if (inBedSide)
            {
                bedTiles.Add(p);
                continue;
            }

            livingTiles.Add(p);
        }

        var result = new List<InteriorRoomZone>(4);
        if (livingTiles.Count > 0)
        {
            var r = new InteriorRoomZone("LivingWing", InteriorRoomRole.LivingRoom, ComputeBounds(livingTiles), livingTiles, isGeometricSubZone: true, singleFloorId, singleWallId);
            result.Add(r);
        }
        if (bedTiles.Count > 0)
        {
            var r = new InteriorRoomZone("BedWing", InteriorRoomRole.Bedroom, ComputeBounds(bedTiles), bedTiles, isGeometricSubZone: true, singleFloorId, singleWallId)
            {
                HasBed = bedAnchorTiles.Count > 0
            };
            result.Add(r);
        }
        if (entryTiles.Count > 0)
        {
            var r = new InteriorRoomZone("EntryZone", InteriorRoomRole.EntryZone, ComputeBounds(entryTiles), entryTiles, isGeometricSubZone: true, singleFloorId, singleWallId)
            {
                HasExitDoor = true
            };
            result.Add(r);
        }
        if (kitchenZoneTiles.Count > 0)
        {
            var r = new InteriorRoomZone("KitchenZone", InteriorRoomRole.Kitchen, ComputeBounds(kitchenZoneTiles), kitchenZoneTiles, isGeometricSubZone: true, singleFloorId, singleWallId)
            {
                HasKitchenOrFridge = true
            };
            result.Add(r);
        }

        if (result.Count == 0)
        {
            result.Add(new InteriorRoomZone("MainRoom", InteriorRoomRole.LivingRoom, overall, new HashSet<Point>(reachableFloor), isGeometricSubZone: true, singleFloorId, singleWallId)
            {
                HasExitDoor = true
            });
        }

        return result;
    }

    private static void ClassifyRoomRoles(
        List<InteriorRoomZone> rooms,
        Point exitTile,
        Point entrySeed,
        List<Point> bedAnchorTiles,
        HashSet<Point> kitchenTiles)
    {
        Point exitRef = entrySeed != Point.Zero ? entrySeed : exitTile;

        for (int i = 0; i < rooms.Count; i++)
        {
            var r = rooms[i];
            r.HasKitchenOrFridge = kitchenTiles.Any(k => r.Tiles.Contains(k) || r.Bounds.Contains(k) || r.Tiles.Contains(new Point(k.X, k.Y + 1)));
            r.HasBed = bedAnchorTiles.Any(b => r.Tiles.Contains(b) || r.Bounds.Contains(b));
            r.HasExitDoor = (entrySeed != Point.Zero && r.Tiles.Contains(entrySeed))
                || (exitTile != Point.Zero && r.Tiles.Any(t => Math.Abs(t.X - exitTile.X) + Math.Abs(t.Y - exitTile.Y) <= 2));

            string id = r.RoomId ?? string.Empty;
            if (r.Role == InteriorRoomRole.Hallway || ContainsAnyToken(id, "Hall", "Corridor", "Landing"))
            {
                r.Role = InteriorRoomRole.Hallway;
            }
            else if (r.HasKitchenOrFridge || ContainsAnyToken(id, "Kitchen", "Pantry"))
            {
                r.Role = InteriorRoomRole.Kitchen;
            }
            else if (r.HasBed || ContainsAnyToken(id, "Bedroom", "Master", "Dorm", "Nursery"))
            {
                r.Role = InteriorRoomRole.Bedroom;
            }
            else if (ContainsAnyToken(id, "Living", "Parlor", "Lounge"))
            {
                r.Role = InteriorRoomRole.LivingRoom;
            }
            else if (r.Area <= 14 && (r.Bounds.Width <= 3 || r.Bounds.Height <= 3))
            {
                r.Role = InteriorRoomRole.Hallway;
            }
        }

        // Ensure at least one LivingRoom (prefer room containing the exit door, or largest non-kitchen/non-hall room)
        if (!rooms.Any(r => r.Role == InteriorRoomRole.LivingRoom))
        {
            var livingCand = rooms
                .Where(r => r.Role == InteriorRoomRole.General && r.HasExitDoor)
                .OrderByDescending(r => r.Area)
                .FirstOrDefault()
                ?? rooms
                    .Where(r => r.Role == InteriorRoomRole.General)
                    .OrderByDescending(r => r.Area)
                    .FirstOrDefault()
                ?? rooms
                    .Where(r => r.Role != InteriorRoomRole.Hallway)
                    .OrderByDescending(r => r.Area)
                    .FirstOrDefault();

            if (livingCand != null)
                livingCand.Role = InteriorRoomRole.LivingRoom;
        }

        // Ensure at least one Bedroom if multi-room (prefer General room farthest from exit)
        if (!rooms.Any(r => r.Role == InteriorRoomRole.Bedroom))
        {
            var bedCand = rooms
                .Where(r => r.Role == InteriorRoomRole.General)
                .OrderByDescending(r => exitRef == Point.Zero ? r.Area : (Math.Abs(r.Center.X - exitRef.X) + Math.Abs(r.Center.Y - exitRef.Y)))
                .FirstOrDefault();
            if (bedCand != null)
                bedCand.Role = InteriorRoomRole.Bedroom;
        }

        // Any leftover General rooms become StudyOrExtra
        for (int i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Role == InteriorRoomRole.General)
                rooms[i].Role = InteriorRoomRole.StudyOrExtra;
        }
    }

    private static void MapDecorZoneRoles(
        DecoratableLocation decor,
        List<InteriorRoomZone> rooms,
        Dictionary<string, InteriorRoomRole> floorZoneRoles,
        Dictionary<string, InteriorRoomRole> wallZoneRoles)
    {
        for (int i = 0; i < rooms.Count; i++)
        {
            var r = rooms[i];
            if (!string.IsNullOrWhiteSpace(r.FloorZoneId))
                floorZoneRoles[r.FloorZoneId] = r.Role;
        }

        var wallTilesMap = decor.wallpaperTiles;
        if (wallTilesMap != null && wallTilesMap.Count > 0)
        {
            foreach (var kv in wallTilesMap)
            {
                string wid = kv.Key;
                var wTiles = kv.Value;
                if (string.IsNullOrWhiteSpace(wid) || wTiles == null || wTiles.Count == 0)
                    continue;

                // Match this wall zone's columns to the room directly below its lowest tile row (including kitchen counters)
                var maxYByX = new Dictionary<int, int>();
                for (int i = 0; i < wTiles.Count; i++)
                {
                    int wx = (int)wTiles[i].X;
                    int wy = (int)wTiles[i].Y;
                    if (!maxYByX.TryGetValue(wx, out int curMax) || wy > curMax)
                        maxYByX[wx] = wy;
                }

                InteriorRoomZone? bestRoom = null;
                int bestOverlap = 0;
                for (int rIdx = 0; rIdx < rooms.Count; rIdx++)
                {
                    var room = rooms[rIdx];
                    int overlap = 0;
                    foreach (var col in maxYByX)
                    {
                        int x = col.Key;
                        int baseY = col.Value;
                        if (room.Tiles.Contains(new Point(x, baseY + 1))
                            || room.Tiles.Contains(new Point(x, baseY + 2))
                            || room.Tiles.Contains(new Point(x, baseY + 3)))
                        {
                            overlap++;
                        }
                    }
                    if (overlap > bestOverlap)
                    {
                        bestOverlap = overlap;
                        bestRoom = room;
                    }
                }

                if (bestRoom != null)
                {
                    wallZoneRoles[wid] = bestRoom.Role;
                    bestRoom.WallZoneId ??= wid;
                }
                else if (floorZoneRoles.TryGetValue(wid, out var byNameRole))
                {
                    wallZoneRoles[wid] = byNameRole;
                }
            }
            return;
        }

        // Fallback by zone name if wallpaperTiles wasn't populated yet
        if (decor.wallpaperIDs != null)
        {
            for (int i = 0; i < decor.wallpaperIDs.Count; i++)
            {
                string wid = decor.wallpaperIDs[i];
                if (!string.IsNullOrWhiteSpace(wid) && floorZoneRoles.TryGetValue(wid, out var byNameRole))
                    wallZoneRoles[wid] = byNameRole;
            }
        }
    }

    private static InteriorLayoutKind ClassifyLayoutKind(
        GameLocation loc,
        DecoratableLocation? decor,
        int mapW,
        int mapH,
        List<InteriorRoomZone> rooms,
        bool usedRealMultiRoomSplit)
    {
        if (decor != null && GrownChildBuildingCatalogService.IsFarmHouse1Layout(decor)
            && !string.Equals(loc.NameOrUniqueName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase))
        {
            return InteriorLayoutKind.FarmHouse1MultiRoom;
        }

        if (usedRealMultiRoomSplit)
            return InteriorLayoutKind.CustomMultiRoom;

        // Standard Maps/Shed is 13x14 (or upgraded Shed2 ~19x17) with single FloorID "Floor"
        bool looksLikeShed = decor != null
            && mapW is >= 11 and <= 20
            && mapH is >= 12 and <= 18
            && (decor.floorIDs == null || decor.floorIDs.Count <= 1)
            && (string.Equals(decor.floorIDs?.FirstOrDefault(), "Floor", StringComparison.OrdinalIgnoreCase)
                || (loc.mapPath.Value?.Contains("Shed", StringComparison.OrdinalIgnoreCase) == true));

        return looksLikeShed
            ? InteriorLayoutKind.ShedSingleRoom
            : InteriorLayoutKind.CustomSingleRoom;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. Sacred Tiles (Claude REQ + BFS Minimal Corridors)
    // ─────────────────────────────────────────────────────────────────────────

    private static HashSet<Point> ComputeSacredTiles(
        HashSet<Point> reachableFloor,
        Point exitTile,
        Point entrySeed,
        HashSet<Point> warpAndDoorTiles,
        HashSet<Point> bottleneckTiles,
        HashSet<Point> bedApronTiles,
        List<Point> bedFootTargets,
        HashSet<Point> kitchenTiles,
        List<Point> playerInteractiveTargets)
    {
        var sacred = new HashSet<Point>();
        if (entrySeed != Point.Zero && reachableFloor.Contains(entrySeed))
            sacred.Add(entrySeed);

        // 1. 1-tile breathing apron around exit and every warp/door/stair
        foreach (Point w in warpAndDoorTiles)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Point p = new(w.X + dx, w.Y + dy);
                    if (reachableFloor.Contains(p))
                        sacred.Add(p);
                }
            }
        }

        // 2. Internal doorways / bottlenecks
        foreach (Point b in bottleneckTiles)
        {
            if (reachableFloor.Contains(b))
                sacred.Add(b);
        }

        // 3. Bed 1-tile apron + Kitchen/Fridge front tiles
        foreach (Point bp in bedApronTiles)
        {
            if (reachableFloor.Contains(bp))
                sacred.Add(bp);
        }
        foreach (Point kp in kitchenTiles)
        {
            if (reachableFloor.Contains(kp))
                sacred.Add(kp);
        }

        // 4. Collect walkable sacred corridor goals (beds, kitchen, doors/warps, bottlenecks, player chest/machine fronts)
        var corridorTargets = new HashSet<Point>();
        void AddWalkableOrNearest(Point raw)
        {
            if (reachableFloor.Contains(raw))
            {
                corridorTargets.Add(raw);
                return;
            }
            for (int i = 0; i < CardinalOffsets.Length; i++)
            {
                Point adj = new(raw.X + CardinalOffsets[i].X, raw.Y + CardinalOffsets[i].Y);
                if (reachableFloor.Contains(adj))
                {
                    corridorTargets.Add(adj);
                    return;
                }
            }
        }

        // C2: at most 1 representative corridor target per kitchen (walkable counter/fridge front closest to entrySeed)
        if (entrySeed != Point.Zero)
        {
            Point? bestKitchen = null;
            int bestKitchenDist = int.MaxValue;
            foreach (Point kp in kitchenTiles)
            {
                if (!reachableFloor.Contains(kp))
                    continue;
                int d = Math.Abs(kp.X - entrySeed.X) + Math.Abs(kp.Y - entrySeed.Y);
                if (bestKitchen == null || d < bestKitchenDist
                    || (d == bestKitchenDist && (kp.X > bestKitchen.Value.X || (kp.X == bestKitchen.Value.X && kp.Y > bestKitchen.Value.Y))))
                {
                    bestKitchenDist = d;
                    bestKitchen = kp;
                }
            }
            if (bestKitchen.HasValue)
                corridorTargets.Add(bestKitchen.Value);
        }
        // C2: 1 corridor target per bed = accessible foot tile (bed apron itself is already protected above)
        for (int i = 0; i < bedFootTargets.Count; i++)
            AddWalkableOrNearest(bedFootTargets[i]);
        foreach (Point w in warpAndDoorTiles)
            AddWalkableOrNearest(w);
        foreach (Point b in bottleneckTiles)
            AddWalkableOrNearest(b);
        for (int i = 0; i < playerInteractiveTargets.Count; i++)
        {
            Point pt = playerInteractiveTargets[i];
            if (reachableFloor.Contains(pt))
            {
                sacred.Add(pt);
                corridorTargets.Add(pt);
            }
        }

        // 5. Single BFS tree from entrySeed -> trace minimal corridor to every sacred target!
        if (entrySeed != Point.Zero && reachableFloor.Contains(entrySeed) && corridorTargets.Count > 0)
        {
            var parent = new Dictionary<Point, Point>(reachableFloor.Count);
            var q = new Queue<Point>(reachableFloor.Count);
            parent[entrySeed] = entrySeed;
            q.Enqueue(entrySeed);

            while (q.Count > 0)
            {
                Point cur = q.Dequeue();
                for (int i = 0; i < CorridorOffsets.Length; i++)
                {
                    Point next = new(cur.X + CorridorOffsets[i].X, cur.Y + CorridorOffsets[i].Y);
                    if (!reachableFloor.Contains(next) || parent.ContainsKey(next))
                        continue;
                    parent[next] = cur;
                    q.Enqueue(next);
                }
            }

            foreach (Point target in corridorTargets)
            {
                if (!parent.ContainsKey(target))
                    continue;
                Point cur = target;
                int guard = 0;
                while (guard++ < reachableFloor.Count + 4)
                {
                    sacred.Add(cur);
                    Point prev = parent[cur];
                    if (prev == cur)
                        break;
                    cur = prev;
                }
            }
        }

        // Keep exit 1-tile front clear if exitTile is directly south of floor
        if (exitTile != Point.Zero)
        {
            Point front = new(exitTile.X, exitTile.Y - 1);
            if (reachableFloor.Contains(front))
                sacred.Add(front);
        }

        return sacred;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. North Wall Spans (Valid Hanging Zones Per Room)
    // ─────────────────────────────────────────────────────────────────────────

    private static List<InteriorWallSpan> DetectNorthWallSpans(
        GameLocation loc,
        DecoratableLocation? decor,
        xTile.Layers.Layer backLayer,
        xTile.Layers.Layer? bldgLayer,
        xTile.Layers.Layer? frontLayer,
        int mapW,
        int mapH,
        HashSet<Point> reachableFloor,
        List<InteriorRoomZone> rooms,
        HashSet<Point> warpAndDoorTiles,
        HashSet<Point> kitchenTiles,
        List<Rectangle> protectedWallRects,
        HashSet<Point> tallPlayerWallBlockingTiles)
    {
        bool useDecWalls = decor != null && decor.wallpaperIDs != null && decor.wallpaperIDs.Count > 0;

        string? ResolveWallZoneId(int wx, int wy)
        {
            if (!useDecWalls)
                return null;
            try
            {
                string? wid = decor!.GetWallpaperID(wx, wy);
                return string.IsNullOrWhiteSpace(wid) ? null : wid;
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] GetWallpaperID skipped: {ex.Message}", LogLevel.Trace);
                return null;
            }
        }

        // Map each floor tile to its owning room
        var roomByTile = new Dictionary<Point, InteriorRoomZone>(reachableFloor.Count);
        for (int i = 0; i < rooms.Count; i++)
        {
            foreach (Point t in rooms[i].Tiles)
                roomByTile[t] = rooms[i];
        }

        // Group valid wall columns by (RoomId, WallY, FloorY, WallZoneId)
        var validColumns = new Dictionary<(string RoomId, InteriorRoomRole Role, int WallY, int FloorY, string WallZone), List<int>>();

        foreach (Point floorPt in reachableFloor)
        {
            // North edge of a room: tile above floorPt is NOT reachable floor
            if (reachableFloor.Contains(new Point(floorPt.X, floorPt.Y - 1)))
                continue;
            if (floorPt.X < 1 || floorPt.X >= mapW - 1)
                continue;
            if (kitchenTiles.Contains(floorPt) || kitchenTiles.Contains(new Point(floorPt.X, floorPt.Y - 1)))
                continue;
            if (tallPlayerWallBlockingTiles.Contains(floorPt))
                continue;

            bool nearWarp = false;
            foreach (Point w in warpAndDoorTiles)
            {
                if (Math.Abs(floorPt.X - w.X) <= 1 && Math.Abs(floorPt.Y - w.Y) <= 2)
                {
                    nearWarp = true;
                    break;
                }
            }
            if (nearWarp)
                continue;

            // Try 3-tile-high wall first (FarmHouse1, Shed, IslandFarmHouse), then 2-tile-high custom wall
            int chosenWallY = -1;
            int[] offsets = { 3, 2 };
            for (int oi = 0; oi < offsets.Length; oi++)
            {
                int off = offsets[oi];
                int wy = floorPt.Y - off;
                if (wy < 1 || wy >= mapH)
                    continue;

                bool blockedByReach = false;
                for (int k = 0; k < off; k++)
                {
                    if (reachableFloor.Contains(new Point(floorPt.X, wy + k)))
                    {
                        blockedByReach = true;
                        break;
                    }
                }
                if (blockedByReach)
                    continue;

                bool hasBack = floorPt.X < backLayer.LayerWidth && wy < backLayer.LayerHeight && backLayer.Tiles[floorPt.X, wy] != null;
                bool hasBldgOnWall = bldgLayer != null && floorPt.X < bldgLayer.LayerWidth && wy < bldgLayer.LayerHeight && bldgLayer.Tiles[floorPt.X, wy] != null;
                bool hasBldgMidWall = off >= 3 && bldgLayer != null && floorPt.X < bldgLayer.LayerWidth && (wy + 1) < bldgLayer.LayerHeight && bldgLayer.Tiles[floorPt.X, wy + 1] != null;
                bool hasFrontOnWall = frontLayer != null && floorPt.X < frontLayer.LayerWidth && wy < frontLayer.LayerHeight && frontLayer.Tiles[floorPt.X, wy] != null;

                // v9.4.0 Phase 2B.5 (C1): on vanilla FarmHouse1/IslandFarmHouse the Front layer at the top wall row (y=1)
                // is the roof molding, not an obstacle. For DecoratableLocation trust isTileOnWall + Buildings layers;
                // for generic GameLocation only top-row Front trim is ignored (Buildings obstacles still block).
                bool isTopWallRow = wy == floorPt.Y - off;
                bool isWallTopRow = false;
                if (useDecWalls)
                {
                    try { isWallTopRow = decor!.GetWallTopY(floorPt.X, wy) == wy; }
                    catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Scanner] GetWallTopY skipped: {ex.Message}", LogLevel.Trace); }
                }
                bool frontBlocksWall = hasFrontOnWall && !isTopWallRow && !isWallTopRow && !useDecWalls;
                if (!hasBack || hasBldgOnWall || hasBldgMidWall || frontBlocksWall)
                    continue;

                if (useDecWalls && !decor!.isTileOnWall(floorPt.X, wy))
                    continue;

                Rectangle colProbe = new(floorPt.X * 64, wy * 64, 64, 128);
                bool hitsPlayerWall = false;
                for (int pi = 0; pi < protectedWallRects.Count; pi++)
                {
                    if (protectedWallRects[pi].Intersects(colProbe))
                    {
                        hitsPlayerWall = true;
                        break;
                    }
                }
                if (hitsPlayerWall)
                    continue;

                chosenWallY = wy;
                break;
            }

            if (chosenWallY < 1)
                continue;

            roomByTile.TryGetValue(floorPt, out var ownerRoom);
            string rId = ownerRoom?.RoomId ?? "MainRoom";
            InteriorRoomRole rRole = ownerRoom?.Role ?? InteriorRoomRole.LivingRoom;
            string wZone = ResolveWallZoneId(floorPt.X, chosenWallY) ?? ownerRoom?.WallZoneId ?? string.Empty;

            var key = (rId, rRole, chosenWallY, floorPt.Y, wZone);
            if (!validColumns.TryGetValue(key, out var xs))
            {
                xs = new List<int>();
                validColumns[key] = xs;
            }
            xs.Add(floorPt.X);
        }

        // Merge contiguous X columns into InteriorWallSpans
        var spans = new List<InteriorWallSpan>();
        foreach (var kv in validColumns)
        {
            var xs = kv.Value;
            xs.Sort();
            int runStart = xs[0];
            int runEnd = xs[0];

            for (int i = 1; i < xs.Count; i++)
            {
                if (xs[i] == runEnd + 1)
                {
                    runEnd = xs[i];
                }
                else if (xs[i] > runEnd + 1)
                {
                    spans.Add(new InteriorWallSpan(
                        RoomId: kv.Key.RoomId,
                        RoomRole: kv.Key.Role,
                        StartX: runStart,
                        EndX: runEnd,
                        WallY: kv.Key.WallY,
                        FloorY: kv.Key.FloorY,
                        WallHeight: kv.Key.FloorY - kv.Key.WallY,
                        WallZoneId: string.IsNullOrEmpty(kv.Key.WallZone) ? null : kv.Key.WallZone));
                    runStart = xs[i];
                    runEnd = xs[i];
                }
            }

            spans.Add(new InteriorWallSpan(
                RoomId: kv.Key.RoomId,
                RoomRole: kv.Key.Role,
                StartX: runStart,
                EndX: runEnd,
                WallY: kv.Key.WallY,
                FloorY: kv.Key.FloorY,
                WallHeight: kv.Key.FloorY - kv.Key.WallY,
                WallZoneId: string.IsNullOrEmpty(kv.Key.WallZone) ? null : kv.Key.WallZone));
        }

        spans.Sort((a, b) =>
        {
            int c = a.WallY.CompareTo(b.WallY);
            return c != 0 ? c : a.StartX.CompareTo(b.StartX);
        });
        return spans;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 6. True Architectural Corner Slots (Never Mid-Floor)
    // ─────────────────────────────────────────────────────────────────────────

    private static List<InteriorCornerSlot> DetectCornerSlots(
        HashSet<Point> reachableFloor,
        List<InteriorRoomZone> rooms,
        HashSet<Point> sacredTiles,
        HashSet<Point> protectedTiles,
        Point exitTile)
    {
        var roomByTile = new Dictionary<Point, InteriorRoomZone>(reachableFloor.Count);
        for (int i = 0; i < rooms.Count; i++)
        {
            foreach (Point t in rooms[i].Tiles)
                roomByTile[t] = rooms[i];
        }

        var corners = new List<InteriorCornerSlot>();
        foreach (Point p in reachableFloor)
        {
            if (sacredTiles.Contains(p) || protectedTiles.Contains(p))
                continue;
            if (exitTile != Point.Zero && Math.Max(Math.Abs(p.X - exitTile.X), Math.Abs(p.Y - exitTile.Y)) <= 1)
                continue;

            bool blockedN = !reachableFloor.Contains(new Point(p.X, p.Y - 1));
            bool blockedS = !reachableFloor.Contains(new Point(p.X, p.Y + 1));
            bool blockedW = !reachableFloor.Contains(new Point(p.X - 1, p.Y));
            bool blockedE = !reachableFloor.Contains(new Point(p.X + 1, p.Y));

            CornerOrientation? orient = null;
            if (blockedN && blockedW) orient = CornerOrientation.NorthWest;
            else if (blockedN && blockedE) orient = CornerOrientation.NorthEast;
            else if (blockedS && blockedW) orient = CornerOrientation.SouthWest;
            else if (blockedS && blockedE) orient = CornerOrientation.SouthEast;

            if (!orient.HasValue)
                continue;

            // Require at least 1 walkable neighbor so a corner slot isn't a sealed 1x1 pocket
            int openSides = (blockedN ? 0 : 1) + (blockedS ? 0 : 1) + (blockedW ? 0 : 1) + (blockedE ? 0 : 1);
            if (openSides == 0)
                continue;

            roomByTile.TryGetValue(p, out var room);
            int distExit = exitTile != Point.Zero
                ? Math.Abs(p.X - exitTile.X) + Math.Abs(p.Y - exitTile.Y)
                : 0;

            corners.Add(new InteriorCornerSlot(
                Tile: p,
                RoomId: room?.RoomId ?? "MainRoom",
                RoomRole: room?.Role ?? InteriorRoomRole.LivingRoom,
                Orientation: orient.Value,
                DistanceFromExit: distExit,
                IsNorthBacked: blockedN));
        }

        corners.Sort((a, b) =>
        {
            int c = b.IsNorthBacked.CompareTo(a.IsNorthBacked);
            if (c != 0) return c;
            c = a.DistanceFromExit.CompareTo(b.DistanceFromExit);
            if (c != 0) return c;
            c = a.Tile.Y.CompareTo(b.Tile.Y);
            return c != 0 ? c : a.Tile.X.CompareTo(b.Tile.X);
        });

        return corners;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static Rectangle ComputeBounds(HashSet<Point> tiles)
    {
        if (tiles.Count == 0)
            return Rectangle.Empty;

        int minX = int.MaxValue;
        int minY = int.MaxValue;
        int maxX = int.MinValue;
        int maxY = int.MinValue;

        foreach (Point p in tiles)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }

        return new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private static bool ContainsAnyToken(string? value, params string[] tokens)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        for (int i = 0; i < tokens.Length; i++)
        {
            if (value.Contains(tokens[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
