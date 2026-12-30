using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.4.1 Chooses WHERE a grown child puts a building, instead of taking the first free rectangle near the porch.
/// Rules that are never broken: everything that could be reached on foot before (map exits, cave, doors, mailbox,
/// every map action) stays reachable afterwards, and no exit, door or action tile ends up under the building.
/// What it looks for, best first: a short walk from home, no detour on the daily routes, two-tile wide lanes kept open,
/// a walkway between buildings, roofs that hide nothing, the family's crops / paths / machines and the children's own
/// gardens left alone, tidy rows with the child's other buildings, and cliffs or edges rather than open fields.
/// Built once per decision (a building is raised every few days) and thrown away: nothing runs per frame,
/// nothing is cached between days, 0 Game1.viewport, 0 Game1.ticks, 0 Harmony patches.
/// </summary>
internal sealed class GrownChildSitePlanner
{
    /// <summary>Marks a building whose site was already chosen by this planner or by the player (never auto-moved).</summary>
    public const string SiteCheckedModDataKey = "Juxxan.ValleyBuddies/SiteChecked";

    private const int SearchReach = 48;
    private const int TidyDetour = 3;
    private const int LooseDetour = 16;
    private const int LoosePocketTiles = 4;
    private const int ExitLane = 3;
    private const int GardenHalfWidth = 4;
    private const int GardenDepth = 5;
    private const int MaxMachineChecks = 120;
    private const string ScarceSoilProperty = "Diggable";

    private static readonly string[] EstateTypes =
    {
        "Shipping Bin", "Shed", "Big Shed", "Coop", "Big Coop", "Deluxe Coop", "Barn", "Big Barn", "Deluxe Barn",
        GrownChildBuildingCatalogService.ChildCottageBuildingId, GrownChildBuildingCatalogService.BigChildCottageBuildingId, Storefront.ShopHouse.BuildingId
    };

    private enum SiteTile : byte { Unknown, Clear, Blocked }

    private enum TreeKind : byte { None, Trunk, Tall }

    /// <summary>How many rows a grown tree covers above its trunk, and what a step onto a weed, a twig or a small stone costs when looking for a way.</summary>
    private const int CrownTiles = 5, WeedStep = 12;

    private readonly GameLocation _loc;
    private readonly GrownChildProfile? _profile;
    private readonly Building? _ignore;
    private readonly bool _ignoreCharacters;
    private readonly int _w;
    private readonly int _h;
    private readonly bool[] _walk;
    private readonly bool[] _weed;
    private readonly TreeKind[] _tree;
    private int[]? _amongTrees;
    private readonly int[] _region;
    private readonly List<int> _regionSize = new();
    private readonly List<(Point Tile, bool IsExit)> _goals = new();
    private readonly Dictionary<int, (Point Start, int[] Distance, bool[] Wide)> _routes = new();
    private readonly SiteTile[] _footprintTile;
    private readonly SiteTile[] _apronTile;
    private readonly List<(Rectangle Body, int Roof, bool Own)> _bodies = new();
    private readonly List<Rectangle> _gardens = new();
    private readonly Point _home;
    private readonly bool _scarceSoil;
    private readonly int[] _queue;
    private readonly int[] _scratch;
    private int _machineChecks;

    public GrownChildSitePlanner(GameLocation loc, GrownChildProfile? profile, Building? ignoreBuilding = null, bool ignoreCharactersAndAnimals = false)
    {
        _loc = loc;
        _profile = profile;
        _ignore = ignoreBuilding;
        _ignoreCharacters = ignoreCharactersAndAnimals;
        _w = loc.map.Layers[0].LayerWidth;
        _h = loc.map.Layers[0].LayerHeight;
        int size = _w * _h;
        _walk = new bool[size];
        _weed = new bool[size];
        _tree = new TreeKind[size];
        _region = new int[size];
        _footprintTile = new SiteTile[size];
        _apronTile = new SiteTile[size];
        _queue = new int[size];
        _scratch = new int[size];

        ReadGround(out int soil);
        LabelRegions();
        _scarceSoil = soil * 3 < CountWalkable();
        _home = loc is Farm farm ? NearestWalkable(farm.GetMainFarmHouseEntry(), 3) : Point.Zero;
        ReadGoals();
        ReadBuildings();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Public questions
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Search area around a child's home when no territory was painted.</summary>
    public static Rectangle Around(Point anchor)
        => new(anchor.X - SearchReach, anchor.Y - SearchReach, SearchReach * 2 + 1, SearchReach * 2 + 1);

    /// <summary>
    /// Same rules for a one-tile machine on an outdoor patio. <paramref name="tidy"/> also keeps it away from exits,
    /// doors, building fronts and gardens; without it only the ways through are protected.
    /// </summary>
    public bool IsGoodMachineSpot(int x, int y, bool tidy)
    {
        if (!OnMap(x, y + 1) || !_walk[At(x, y)] || _machineChecks++ >= MaxMachineChecks)
            return false;
        Point at = new(x, y);
        if (tidy)
        {
            for (int i = 0; i < _goals.Count; i++)
            {
                int room = _goals[i].IsExit ? ExitLane : 1;
                if (Math.Abs(_goals[i].Tile.X - x) <= room && Math.Abs(_goals[i].Tile.Y - y) <= room)
                    return false;
            }
            for (int i = 0; i < _bodies.Count; i++)
            {
                Rectangle body = _bodies[i].Body;
                if (new Rectangle(body.X, body.Bottom, body.Width, 2).Contains(at))
                    return false;
            }
            for (int i = 0; i < _gardens.Count; i++)
            {
                if (_gardens[i].Contains(at))
                    return false;
            }
        }
        return KeepsRoutes(new Rectangle(x, y, 1, 1), tidy);
    }

    /// <summary>
    /// Puts the given machines back one by one on an otherwise identical map and returns the ones that close a way
    /// through. Several machines in a row can do together what none of them does alone.
    /// </summary>
    public static List<Vector2> FindMachinesInTheWay(GameLocation loc, GrownChildProfile profile, List<Vector2> machines)
    {
        var inTheWay = new List<Vector2>();
        var plan = new GrownChildSitePlanner(loc, profile, null, ignoreCharactersAndAnimals: true);
        for (int i = 0; i < machines.Count; i++)
        {
            int x = (int)machines[i].X, y = (int)machines[i].Y;
            if (plan.OnMap(x, y))
                plan._walk[plan.At(x, y)] = true;
        }
        plan.Reread();
        for (int i = 0; i < machines.Count; i++)
        {
            int x = (int)machines[i].X, y = (int)machines[i].Y;
            if (!plan.OnMap(x, y + 1))
                continue;
            // An isolated spot has nothing to close; a spot on a door or an exit always has
            if (plan.HasGoalFor(new Point(x, y)) && !plan.KeepsRoutes(new Rectangle(x, y, 1, 1), tidy: false, needsFront: false))
            {
                inTheWay.Add(machines[i]);
                continue;
            }
            plan._walk[plan.At(x, y)] = false;
            plan.Reread();
        }
        return inTheWay;
    }

    private bool HasGoalFor(Point tile)
    {
        int region = _region[At(tile.X, tile.Y)];
        for (int i = 0; i < _goals.Count; i++)
        {
            if (_region[At(_goals[i].Tile.X, _goals[i].Tile.Y)] == region)
                return true;
        }
        return false;
    }

    private void Reread()
    {
        _regionSize.Clear();
        _goals.Clear();
        _routes.Clear();
        LabelRegions();
        ReadGoals();
    }

    /// <summary>Best origin tile for a <paramref name="footW"/> x <paramref name="footH"/> building inside <paramref name="search"/>.</summary>
    public bool TryPick(Rectangle search, int footW, int footH, Point anchor, Func<Point, bool>? accept, out Point origin)
    {
        origin = Point.Zero;
        var sites = new List<(float Cost, Point Origin)>();
        int roof = RoofTilesFor(footW, footH, _ignore);
        int maxX = Math.Min(_w - footW - 2, search.Right - 1);
        int maxY = Math.Min(_h - footH - 3, search.Bottom - 1);
        // v13.0.0 Many farms have land around them that is only there to be looked at. It is left out here, or it would use up
        // all the places that are tried and none of the good ones would be reached.
        var lived = new HashSet<int>();
        foreach (var goal in _goals)
            lived.Add(_region[At(goal.Tile.X, goal.Tile.Y)]);
        for (int y = Math.Max(4, search.Top); y <= maxY; y++)
        {
            for (int x = Math.Max(2, search.Left); x <= maxX; x++)
            {
                Point at = new(x, y);
                if (!IsFree(x, y, footW, footH) || !lived.Contains(RegionUnder(new Rectangle(x, y, footW, footH))) || (accept != null && !accept(at)))
                    continue;
                // Untidiness counts as extra steps: a neat place a little farther away beats a cramped one next door
                sites.Add((Cost(x, y, footW, footH, anchor) + Untidiness(x, y, footW, footH, roof) + Shade(x, y, footW, footH), at));
            }
        }
        if (sites.Count == 0)
            return false;

        sites.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        int budget = _w * _h > 15000 ? 160 : 400;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < sites.Count && i < budget; i++)
            {
                Point at = sites[i].Origin;
                if (!KeepsRoutes(new Rectangle(at.X, at.Y, footW, footH), tidy: pass == 0))
                    continue;
                origin = at;
                return true;
            }
        }
        return false;
    }

    /// <summary>True when one given origin passes every rule, the tidy ones included.</summary>
    public bool IsGoodSite(Point at, int footW, int footH)
    {
        return at.X >= 2 && at.Y >= 4 && at.X <= _w - footW - 2 && at.Y <= _h - footH - 3
            && IsFree(at.X, at.Y, footW, footH)
            && Untidiness(at.X, at.Y, footW, footH, RoofTilesFor(footW, footH, _ignore)) <= 0f
            && KeepsRoutes(new Rectangle(at.X, at.Y, footW, footH), tidy: true);
    }

    /// <summary>
    /// True when <paramref name="building"/>, where it stands now, cuts off something that could be reached without it
    /// (a map exit, a door, a map action) or leaves a whole piece of land behind it.
    /// </summary>
    public static bool IsCuttingOffSomething(GameLocation loc, GrownChildProfile profile, Building building, out string what)
    {
        what = string.Empty;
        if (loc?.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;
        var plan = new GrownChildSitePlanner(loc, profile, building, ignoreCharactersAndAnimals: true);
        Rectangle body = new(building.tileX.Value, building.tileY.Value, Math.Max(1, building.tilesWide.Value), Math.Max(1, building.tilesHigh.Value));
        int region = plan.RegionUnder(body);
        if (region < 0)
            return false;

        var (start, _, _) = plan.RouteFrom(region, body);
        if (start == Point.Zero)
            return false;
        int reached = plan.Walk(start, body, plan._scratch);
        for (int i = 0; i < plan._goals.Count; i++)
        {
            Point g = plan._goals[i].Tile;
            if (plan._region[plan.At(g.X, g.Y)] == region && plan._scratch[plan.At(g.X, g.Y)] < 0)
            {
                what = $"({g.X},{g.Y})";
                return true;
            }
        }
        int behind = plan._regionSize[region] - plan.WalkableUnder(body, region) - reached;
        if (behind < 40)
            return false;
        what = $"{behind} tiles";
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Reading the map
    // ─────────────────────────────────────────────────────────────────────────

    private int At(int x, int y) => y * _w + x;

    private bool OnMap(int x, int y) => x >= 0 && y >= 0 && x < _w && y < _h;

    private void ReadGround(out int soil)
    {
        soil = 0;
        var back = _loc.map.GetLayer("Back");
        for (int y = 0; y < _h; y++)
        {
            for (int x = 0; x < _w; x++)
            {
                if (back == null || x >= back.LayerWidth || y >= back.LayerHeight || back.Tiles[x, y] == null)
                    continue;
                if (!_loc.isTilePassable(new Vector2(x, y)))
                    continue;
                _walk[At(x, y)] = true;
                if (_loc.doesTileHaveProperty(x, y, ScarceSoilProperty, "Back") != null)
                    soil++;
            }
        }

        if (_loc.buildings != null)
        {
            for (int i = 0; i < _loc.buildings.Count; i++)
            {
                var b = _loc.buildings[i];
                if (b == null || ReferenceEquals(b, _ignore))
                    continue;
                for (int y = b.tileY.Value - 2; y < b.tileY.Value + b.tilesHigh.Value + 2; y++)
                {
                    for (int x = b.tileX.Value - 2; x < b.tileX.Value + b.tilesWide.Value + 2; x++)
                    {
                        if (OnMap(x, y) && !b.isTilePassable(new Vector2(x, y)))
                            _walk[At(x, y)] = false;
                    }
                }
            }
        }

        if (_loc.resourceClumps != null)
        {
            foreach (var clump in _loc.resourceClumps)
                BlockPixels(clump?.getBoundingBox() ?? Rectangle.Empty);
        }
        if (_loc.largeTerrainFeatures != null)
        {
            foreach (var bush in _loc.largeTerrainFeatures)
            {
                Rectangle stem = bush?.getBoundingBox() ?? Rectangle.Empty;
                BlockPixels(stem);
                // A big bush hides what is behind it as much as a tree does, and nobody will cut it down
                for (int by = stem.Top / 64; by * 64 < stem.Bottom; by++)
                {
                    for (int bx = stem.Left / 64; bx * 64 < stem.Right; bx++)
                    {
                        if (OnMap(bx, by))
                            _tree[At(bx, by)] = TreeKind.Tall;
                    }
                }
            }
        }
        if (_loc.furniture != null)
        {
            foreach (var piece in _loc.furniture)
            {
                if (piece != null && !piece.isPassable())
                    BlockPixels(piece.GetBoundingBox());
            }
        }
        foreach (var pair in _loc.objects.Pairs)
        {
            // Weeds, twigs and stones get cleared sooner or later; anything the family placed is part of the farm
            int x = (int)pair.Key.X;
            int y = (int)pair.Key.Y;
            if (pair.Value == null || !OnMap(x, y) || pair.Value.isPassable() || (pair.Value is Fence fence && fence.isGate.Value))
                continue;
            if (!GrownChildMiniFarmService.IsClearableNaturalFarmDebris(_loc, pair.Key, pair.Value, out _, out _))
                _walk[At(x, y)] = false;
            else
                _weed[At(x, y)] = true;
        }
        foreach (var pair in _loc.terrainFeatures.Pairs)
        {
            int x = (int)pair.Key.X;
            int y = (int)pair.Key.Y;
            if (OnMap(x, y))
                _tree[At(x, y)] = KindOf(pair.Value);
        }
    }

    /// <summary>
    /// A wood is not a wall for the rules about routes, because trees come and go. But nobody likes one in front of their door,
    /// and the children never cut one down on their own.
    /// </summary>
    private static TreeKind KindOf(TerrainFeature? thing) => thing switch
    {
        Tree tree => tree.growthStage.Value >= 5 && !tree.stump.Value ? TreeKind.Tall : tree.growthStage.Value >= 1 ? TreeKind.Trunk : TreeKind.None,
        FruitTree tree => tree.growthStage.Value >= 4 && !tree.stump.Value ? TreeKind.Tall : TreeKind.Trunk,
        Bush => TreeKind.Trunk,
        _ => TreeKind.None
    };

    private void BlockPixels(Rectangle box)
    {
        if (box.Width <= 0 || box.Height <= 0)
            return;
        for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
        {
            for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
            {
                if (OnMap(x, y))
                    _walk[At(x, y)] = false;
            }
        }
    }

    private int CountWalkable()
    {
        int n = 0;
        for (int i = 0; i < _regionSize.Count; i++)
            n += _regionSize[i];
        return n;
    }

    private void LabelRegions()
    {
        Array.Fill(_region, -1);
        for (int i = 0; i < _walk.Length; i++)
        {
            if (!_walk[i] || _region[i] >= 0)
                continue;
            int id = _regionSize.Count;
            int head = 0, tail = 0;
            _region[i] = id;
            _queue[tail++] = i;
            while (head < tail)
            {
                int c = _queue[head++];
                int cx = c % _w;
                if (cx > 0) tail = Label(c - 1, id, tail);
                if (cx < _w - 1) tail = Label(c + 1, id, tail);
                if (c >= _w) tail = Label(c - _w, id, tail);
                if (c + _w < _walk.Length) tail = Label(c + _w, id, tail);
            }
            _regionSize.Add(tail);
        }
    }

    private int Label(int tile, int id, int tail)
    {
        if (!_walk[tile] || _region[tile] >= 0)
            return tail;
        _region[tile] = id;
        _queue[tail] = tile;
        return tail + 1;
    }

    private Point NearestWalkable(Point p, int reach)
    {
        Point best = Point.Zero;
        int bestD = int.MaxValue;
        for (int y = p.Y - reach; y <= p.Y + reach; y++)
        {
            for (int x = p.X - reach; x <= p.X + reach; x++)
            {
                if (!OnMap(x, y) || !_walk[At(x, y)])
                    continue;
                // On a tie the tile below wins: that is where people stand to use a door or a sign
                int d = (Math.Abs(x - p.X) + Math.Abs(y - p.Y)) * 2 + (y > p.Y ? 0 : 1);
                if (d >= bestD)
                    continue;
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    private void AddGoal(Point p, int reach, bool isExit)
    {
        Point tile = NearestWalkable(p, reach);
        if (tile == Point.Zero)
            return;
        for (int i = 0; i < _goals.Count; i++)
        {
            if (_goals[i].Tile != tile)
                continue;
            if (isExit)
                _goals[i] = (tile, true);
            return;
        }
        _goals.Add((tile, isExit));
    }

    private void ReadGoals()
    {
        if (_home != Point.Zero)
            AddGoal(_home, 0, isExit: false);
        if (_loc.warps != null)
        {
            for (int i = 0; i < _loc.warps.Count; i++)
            {
                var warp = _loc.warps[i];
                if (warp != null)
                    AddGoal(new Point(warp.X, warp.Y), 3, isExit: true);
            }
        }

        // Every door, sign, shrine or shop window of the map itself
        ReadActions("Buildings", "Action", 1);
        ReadActions("Back", "TouchAction", 0);

        if (_loc.buildings == null)
            return;
        for (int i = 0; i < _loc.buildings.Count; i++)
        {
            var b = _loc.buildings[i];
            if (b == null || ReferenceEquals(b, _ignore))
                continue;
            Point origin = new(b.tileX.Value, b.tileY.Value);
            if (b.humanDoor.Value.X >= 0)
                AddGoal(new Point(origin.X + b.humanDoor.Value.X, origin.Y + b.humanDoor.Value.Y + 1), 0, isExit: false);
            if (b.animalDoor.Value.X >= 0)
                AddGoal(new Point(origin.X + b.animalDoor.Value.X, origin.Y + b.animalDoor.Value.Y + 1), 0, isExit: false);
            var actions = b.GetData()?.ActionTiles;
            if (actions == null)
                continue;
            for (int a = 0; a < actions.Count; a++)
            {
                if (actions[a] != null)
                    AddGoal(new Point(origin.X + actions[a].Tile.X, origin.Y + actions[a].Tile.Y), 1, isExit: false);
            }
        }
    }

    private void ReadActions(string layerName, string property, int reach)
    {
        var layer = _loc.map.GetLayer(layerName);
        if (layer == null)
            return;
        for (int y = 0; y < Math.Min(_h, layer.LayerHeight); y++)
        {
            for (int x = 0; x < Math.Min(_w, layer.LayerWidth); x++)
            {
                if (layer.Tiles[x, y] != null && !string.IsNullOrEmpty(_loc.doesTileHaveProperty(x, y, property, layerName)))
                    AddGoal(new Point(x, y), reach, isExit: false);
            }
        }
    }

    private void ReadBuildings()
    {
        if (_loc.buildings != null)
        {
            for (int i = 0; i < _loc.buildings.Count; i++)
            {
                var b = _loc.buildings[i];
                if (b == null || ReferenceEquals(b, _ignore))
                    continue;
                int bw = Math.Max(1, b.tilesWide.Value);
                int bh = Math.Max(1, b.tilesHigh.Value);
                bool own = _profile != null && GrownChildYard.IsOf(b, _profile);
                _bodies.Add((new Rectangle(b.tileX.Value, b.tileY.Value, bw, bh), b is FishPond ? 0 : RoofTilesFor(bw, bh, b), own));
            }
        }

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            if (p == null || !p.IsIndependent || !GrownChildTerritoryHelper.IsHomeExteriorOnLocation(p, _loc)
                || GrownChildTerritoryHelper.HasColoredZones(p))
            {
                continue;
            }
            // Children whose parent painted no zones plant right in front of their porch
            Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(p);
            if (porch != Point.Zero)
                _gardens.Add(new Rectangle(porch.X - GardenHalfWidth, porch.Y, GardenHalfWidth * 2 + 1, GardenDepth));
        }
        if (_profile != null && _profile.HasCustomMiniFarmZone
            && string.Equals(_loc.NameOrUniqueName, _profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
        {
            _gardens.Add(_profile.GetCustomMiniFarmRect());
        }
    }

    /// <summary>How many tiles the sprite rises above its footprint, counting the taller upgrades it will grow into.</summary>
    private static int RoofTilesFor(int footW, int footH, Building? existing)
    {
        int tall = 0;
        if (existing != null && existing is not FishPond)
            tall = (existing.getSourceRect().Height + 15) / 16 - footH;
        if (Game1.buildingData != null && existing is not FishPond)
        {
            for (int i = 0; i < EstateTypes.Length; i++)
            {
                if (Game1.buildingData.TryGetValue(EstateTypes[i], out var data) && data != null
                    && data.Size.X == footW && data.Size.Y == footH)
                {
                    // Buildings without their own source area use the whole texture
                    int height = data.SourceRect.Height > 0 ? data.SourceRect.Height : Game1.content.Load<Texture2D>(data.Texture).Height;
                    tall = Math.Max(tall, (height + 15) / 16 - footH);
                }
            }
        }
        return Math.Clamp(tall, 0, 6);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Judging one site
    // ─────────────────────────────────────────────────────────────────────────

    private bool IsFree(int x, int y, int footW, int footH)
    {
        for (int ty = y; ty <= y + footH; ty++)
        {
            for (int tx = x; tx < x + footW; tx++)
            {
                if (!IsTileFree(tx, ty, ty < y + footH))
                    return false;
            }
        }
        return true;
    }

    private bool IsTileFree(int x, int y, bool footprint)
    {
        var memo = footprint ? _footprintTile : _apronTile;
        int i = At(x, y);
        if (memo[i] != SiteTile.Unknown)
            return memo[i] == SiteTile.Clear;

        bool free = _walk[i]
            && GrownChildRanchService.IsSingleTileClearForRanchBuilding(_loc, x, y, footprint, _ignore, _ignoreCharacters, allowClearableNaturalDebris: true, ownerChildNpcId: _profile?.ChildNpcId)
            && !GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(_loc, _profile, x, y)
            && (_profile == null || !GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(_loc.NameOrUniqueName, new Rectangle(x, y, 1, 1), _profile.ChildNpcId, out _));
        memo[i] = free ? SiteTile.Clear : SiteTile.Blocked;
        return free;
    }

    /// <summary>0 = a neat place. Otherwise, how many extra steps a neat place elsewhere would be worth.</summary>
    private float Untidiness(int x, int y, int footW, int footH, int roof)
    {
        float trouble = 0f;
        Rectangle body = new(x, y, footW, footH);
        Rectangle apart = new(x - 1, y - 1, footW + 2, footH + 2);
        Rectangle hidden = new(x, y - roof, footW, roof);
        Rectangle front = new(x, y + footH - 1, footW, 2);
        for (int i = 0; i < _bodies.Count; i++)
        {
            var (other, otherRoof, _) = _bodies[i];
            if (apart.Intersects(other))
                trouble += 16f;
            if (roof > 0 && hidden.Intersects(new Rectangle(other.X, other.Bottom - 1, other.Width, 2)))
                trouble += 14f;
            if (otherRoof > 0 && new Rectangle(other.X, other.Y - otherRoof, other.Width, otherRoof).Intersects(front))
                trouble += 14f;
        }
        Rectangle used = new(x, y, footW, footH + 1);
        for (int i = 0; i < _gardens.Count; i++)
        {
            if (_gardens[i].Intersects(used))
                trouble += 26f;
        }
        Rectangle lane = new(x - ExitLane, y - ExitLane, footW + ExitLane * 2, footH + ExitLane * 2);
        for (int i = 0; i < _goals.Count; i++)
        {
            if ((_goals[i].IsExit ? lane : apart).Contains(_goals[i].Tile) && !body.Contains(_goals[i].Tile))
                trouble += _goals[i].IsExit ? 40f : 12f;
        }
        int work = 0;
        for (int ty = y - 1; ty <= y + footH + 1; ty++)
        {
            for (int tx = x - 1; tx <= x + footW; tx++)
            {
                if (IsFamilyWork(tx, ty))
                    work++;
            }
        }
        return work == 0 ? trouble : trouble + 12f + Math.Min(work, 12);
    }

    /// <summary>
    /// v13.0.0 How many extra steps it is worth to have an open front: a trunk just outside the door, a tall tree that hides the building,
    /// or a place where one can only get by going through the trees.
    /// </summary>
    private float Shade(int x, int y, int footW, int footH)
    {
        float trouble = 0f;
        int front = y + footH;
        bool isOpen = false;
        int[] steps = StepsAmongTrees();
        for (int ty = front; ty < Math.Min(_h, front + CrownTiles); ty++)
        {
            for (int tx = Math.Max(0, x - 1); tx <= Math.Min(_w - 1, x + footW); tx++)
            {
                TreeKind tree = _tree[At(tx, ty)];
                if (tree != TreeKind.None && ty < front + 2 && tx >= x && tx < x + footW)
                    trouble += 14f;
                else if (tree == TreeKind.Tall)
                    trouble += 9f;
                isOpen |= ty == front && steps[At(tx, ty)] >= 0;
            }
        }
        return isOpen ? trouble : trouble + 20f;
    }

    /// <summary>Where the walks of this map start: the front of the main house, or the first way out when the house is elsewhere.</summary>
    private Point Origin => _home != Point.Zero ? _home : _goals.Count > 0 ? _goals[0].Tile : Point.Zero;

    /// <summary>Steps from the main house without going through any tree.</summary>
    private int[] StepsAmongTrees()
    {
        if (_amongTrees != null)
            return _amongTrees;
        _amongTrees = new int[_walk.Length];
        Array.Fill(_amongTrees, -1);
        if (Origin is var start && start == Point.Zero)
            return _amongTrees;
        var shut = new List<int>();
        for (int i = 0; i < _walk.Length; i++)
        {
            if (!_walk[i] || _tree[i] == TreeKind.None)
                continue;
            _walk[i] = false;
            shut.Add(i);
        }
        Walk(start, Rectangle.Empty, _amongTrees);
        for (int i = 0; i < shut.Count; i++)
            _walk[shut[i]] = true;
        return _amongTrees;
    }

    /// <summary>
    /// v13.0.0 The weeds, twigs and small stones that have to go so that somebody can walk from the main house to each of
    /// <paramref name="fronts"/> without crossing a tree. A clean way round wins while it is not much longer, and what cannot be reached is left alone.
    /// </summary>
    internal HashSet<Vector2> WeedsOnTheWayTo(IEnumerable<Point> fronts)
    {
        var weeds = new HashSet<Vector2>();
        if (Origin is var start && start == Point.Zero)
            return weeds;
        var cost = new int[_walk.Length];
        var from = new int[_walk.Length];
        Array.Fill(cost, int.MaxValue);
        var open = new PriorityQueue<int, int>();
        int first = At(start.X, start.Y);
        cost[first] = 0;
        from[first] = -1;
        open.Enqueue(first, 0);
        while (open.TryDequeue(out int c, out int spent))
        {
            if (spent > cost[c])
                continue;
            int cx = c % _w, cy = c / _w;
            for (int d = 0; d < 4; d++)
            {
                int nx = cx + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = cy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (!OnMap(nx, ny))
                    continue;
                int n = At(nx, ny);
                if (!_walk[n] || _tree[n] != TreeKind.None)
                    continue;
                int total = spent + (_weed[n] ? WeedStep : 1);
                if (total >= cost[n])
                    continue;
                cost[n] = total;
                from[n] = c;
                open.Enqueue(n, total);
            }
        }
        foreach (Point front in fronts)
        {
            Point at = NearestWalkable(front, 3);
            if (at == Point.Zero || cost[At(at.X, at.Y)] == int.MaxValue)
                continue;
            for (int c = At(at.X, at.Y); c >= 0; c = from[c])
            {
                if (_weed[c])
                    weeds.Add(new Vector2(c % _w, c / _w));
            }
        }
        return weeds;
    }

    /// <summary>Crops, tilled soil, paths, fruit trees, machines, chests, fences: anything somebody took care of.</summary>
    private bool IsFamilyWork(int x, int y)
    {
        Vector2 tile = new(x, y);
        if (_loc.terrainFeatures.TryGetValue(tile, out var tf) && tf is HoeDirt or Flooring or FruitTree)
            return true;
        return _loc.objects.TryGetValue(tile, out var obj) && obj != null && !obj.IsSpawnedObject
            && !GrownChildMiniFarmService.IsClearableNaturalFarmDebris(_loc, tile, obj, out _, out _);
    }

    private float Cost(int x, int y, int footW, int footH, Point anchor)
    {
        float cx = x + footW * 0.5f;
        float cy = y + footH * 0.5f;
        float cost = Vector2.Distance(new Vector2(anchor.X + 0.5f, anchor.Y), new Vector2(cx, cy));
        if (cost < 5f)
            cost += 10f;

        // The yard around the main house belongs to the parents
        if (_home != Point.Zero)
        {
            float toHouse = Vector2.Distance(new Vector2(_home.X, _home.Y), new Vector2(cx, cy));
            if (toHouse < 12f)
                cost += (12f - toHouse) * 1.2f;
        }

        float row = 0f;
        for (int i = 0; i < _bodies.Count; i++)
        {
            var (other, _, own) = _bodies[i];
            if (!own)
                continue;
            int gap = Math.Max(other.X - (x + footW), x - other.Right);
            if (other.Bottom == y + footH && gap is >= 1 and <= 12)
                row = Math.Max(row, gap is 2 or 3 ? 6f : 3f);
            else if (gap < 0 && (other.X == x || other.Right == x + footW))
                row = Math.Max(row, 2f);
        }
        cost -= row;

        int edge = 0, pasture = 0, soil = 0;
        for (int tx = x; tx < x + footW; tx++)
        {
            if (!_walk[At(tx, y - 1)])
                edge++;
            for (int ty = y; ty < y + footH; ty++)
            {
                if (_loc.terrainFeatures.TryGetValue(new Vector2(tx, ty), out var tf) && tf is Grass)
                    pasture++;
                if (_scarceSoil && _loc.doesTileHaveProperty(tx, ty, ScarceSoilProperty, "Back") != null)
                    soil++;
            }
        }
        for (int ty = y; ty < y + footH; ty++)
        {
            if (!_walk[At(x - 1, ty)]) edge++;
            if (!_walk[At(x + footW, ty)]) edge++;
        }
        return cost - Math.Min(edge, 8) * 0.35f + pasture * 0.25f + soil * 0.3f;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Routes
    // ─────────────────────────────────────────────────────────────────────────

    private int RegionUnder(Rectangle body)
    {
        int best = -1;
        for (int y = body.Top; y <= body.Bottom; y++)
        {
            for (int x = body.Left; x < body.Right; x++)
            {
                if (!OnMap(x, y))
                    continue;
                int r = _region[At(x, y)];
                if (r >= 0 && (best < 0 || _regionSize[r] > _regionSize[best]))
                    best = r;
            }
        }
        return best;
    }

    private int WalkableUnder(Rectangle body, int region)
    {
        int n = 0;
        for (int y = body.Top; y < body.Bottom; y++)
        {
            for (int x = body.Left; x < body.Right; x++)
            {
                if (OnMap(x, y) && _region[At(x, y)] == region)
                    n++;
            }
        }
        return n;
    }

    /// <summary>Today's walking distances in a region, from the main house (or the first exit when it is elsewhere).</summary>
    private (Point Start, int[] Distance, bool[] Wide) RouteFrom(int region, Rectangle avoid)
    {
        if (_routes.TryGetValue(region, out var known) && !avoid.Contains(known.Start))
            return known;
        Point start = Point.Zero;
        for (int i = 0; i < _goals.Count; i++)
        {
            Point g = _goals[i].Tile;
            if (_region[At(g.X, g.Y)] != region || avoid.Contains(g))
                continue;
            start = g;
            break;
        }
        if (start == Point.Zero)
            return (Point.Zero, Array.Empty<int>(), Array.Empty<bool>());

        var distance = new int[_walk.Length];
        Walk(start, Rectangle.Empty, distance);
        var route = (start, distance, WideReach(start, Rectangle.Empty));
        _routes[region] = route;
        return route;
    }

    private bool KeepsRoutes(Rectangle body, bool tidy, bool needsFront = true)
    {
        int region = RegionUnder(body);
        if (region < 0)
            return false;
        // A goal under the building is lost no matter how the rest of the map looks
        for (int i = 0; i < _goals.Count; i++)
        {
            if (body.Contains(_goals[i].Tile))
                return false;
        }
        var (start, before, wideBefore) = RouteFrom(region, body);
        if (start == Point.Zero)
            return false; // nobody can walk to this piece of land

        int reached = Walk(start, body, _scratch);
        int pocket = _regionSize[region] - WalkableUnder(body, region) - reached;
        if (pocket > (tidy ? 0 : LoosePocketTiles))
            return false;
        for (int x = body.Left; needsFront && x < body.Right; x++)
        {
            if (_scratch[At(x, body.Bottom)] < 0)
                return false; // its own front must be reachable
        }
        int detour = tidy ? TidyDetour : LooseDetour;
        for (int i = 0; i < _goals.Count; i++)
        {
            int g = At(_goals[i].Tile.X, _goals[i].Tile.Y);
            if (_region[g] != region || before[g] < 0)
                continue;
            if (_scratch[g] < 0 || _scratch[g] - before[g] > detour)
                return false;
        }
        if (!tidy)
            return true;

        bool[] wideAfter = WideReach(start, body);
        for (int i = 0; i < _goals.Count; i++)
        {
            Point g = _goals[i].Tile;
            if (_region[At(g.X, g.Y)] == region && TouchesWide(wideBefore, g) && !TouchesWide(wideAfter, g))
                return false;
        }
        return true;
    }

    /// <summary>Breadth-first walk with <paramref name="body"/> as a wall; fills step counts (-1 = out of reach).</summary>
    private int Walk(Point start, Rectangle body, int[] steps)
    {
        Array.Fill(steps, -1);
        int head = 0, tail = 0;
        int s = At(start.X, start.Y);
        steps[s] = 0;
        _queue[tail++] = s;
        while (head < tail)
        {
            int c = _queue[head++];
            int cx = c % _w;
            int cy = c / _w;
            if (cx > 0) tail = Step(cx - 1, cy, steps[c] + 1, body, steps, tail);
            if (cx < _w - 1) tail = Step(cx + 1, cy, steps[c] + 1, body, steps, tail);
            if (cy > 0) tail = Step(cx, cy - 1, steps[c] + 1, body, steps, tail);
            if (cy < _h - 1) tail = Step(cx, cy + 1, steps[c] + 1, body, steps, tail);
        }
        return tail;
    }

    private int Step(int x, int y, int step, Rectangle body, int[] steps, int tail)
    {
        int i = At(x, y);
        if (!_walk[i] || steps[i] >= 0 || body.Contains(x, y))
            return tail;
        steps[i] = step;
        _queue[tail] = i;
        return tail + 1;
    }

    /// <summary>Where a two-tile wide walker (a horse, two people side by side) can get; a cell is its top-left tile.</summary>
    private bool[] WideReach(Point start, Rectangle body)
    {
        var wide = new bool[_walk.Length];
        int head = 0, tail = 0;
        for (int dy = -4; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                if (!IsWide(start.X + dx, start.Y + dy, body))
                    continue;
                int i = At(start.X + dx, start.Y + dy);
                wide[i] = true;
                _queue[tail++] = i;
            }
        }
        while (head < tail)
        {
            int c = _queue[head++];
            int cx = c % _w;
            int cy = c / _w;
            for (int d = 0; d < 4; d++)
            {
                int nx = cx + (d == 0 ? 1 : d == 1 ? -1 : 0);
                int ny = cy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (!IsWide(nx, ny, body) || wide[At(nx, ny)])
                    continue;
                wide[At(nx, ny)] = true;
                _queue[tail++] = At(nx, ny);
            }
        }
        return wide;
    }

    private bool IsWide(int x, int y, Rectangle body)
    {
        return x >= 0 && y >= 0 && x < _w - 1 && y < _h - 1
            && _walk[At(x, y)] && _walk[At(x + 1, y)] && _walk[At(x, y + 1)] && _walk[At(x + 1, y + 1)]
            && !body.Intersects(new Rectangle(x, y, 2, 2));
    }

    private bool TouchesWide(bool[] wide, Point g)
    {
        for (int y = g.Y - 2; y <= g.Y + 1; y++)
        {
            for (int x = g.X - 2; x <= g.X + 1; x++)
            {
                if (OnMap(x, y) && wide[At(x, y)])
                    return true;
            }
        }
        return false;
    }
}
