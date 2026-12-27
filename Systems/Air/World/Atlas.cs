using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.WorldMaps;

namespace ValleyBuddies.Systems.Air.World;

/// <summary>The piece of sky of a place. Everything is in tiles.</summary>
internal sealed class Plot
{
    public readonly string Name;
    public readonly int Cols, Rows;

    /// <summary>Its corner in the sky.</summary>
    public float X, Y;

    /// <summary>Where it is in the map of the game, and in which of its maps; null when it is in none.</summary>
    public readonly Vector2? OnMap;
    public readonly string? Region;

    public Plot(string name, int cols, int rows, Vector2? onMap, string? region)
    {
        (Name, Cols, Rows, OnMap, Region) = (name, cols, rows, onMap, region);
    }

    public Vector2 Middle => new(X + Cols / 2f, Y + Rows / 2f);

    /// <summary>How far a point is from its shore; zero when it is over it.</summary>
    public float Away(float x, float y)
    {
        float dx = MathF.Max(0f, MathF.Max(X - x, x - X - Cols)), dy = MathF.Max(0f, MathF.Max(Y - y, y - Y - Rows));
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>
/// Where every place floats. The map of the game says how they are placed among themselves; the ones that are not in it, like many
/// of other mods, go next to the place that one walks in from. Then they are pushed apart until there is sky between all of them.
/// </summary>
internal sealed class Atlas
{
    /// <summary>The least sky between two islands, and between two groups of them.</summary>
    private const float Gap = 26f, GroupGap = 44f;

    /// <summary>The places of the game itself.</summary>
    private static readonly HashSet<string> Usual = new(StringComparer.Ordinal)
    {
        "Farm", "Town", "Beach", "Mountain", "Forest", "BusStop", "Backwoods", "Railroad", "Desert", "Woods", "Summit",
        "IslandSouth", "IslandSouthEast", "IslandEast", "IslandWest", "IslandNorth", "IslandShrine"
    };

    private sealed class Group
    {
        public readonly List<Plot> Plots = new();
        public bool Placed;
    }

    /// <summary>A way from one place to another, and the side by which one leaves.</summary>
    private readonly record struct Way(Plot From, Plot To, Point Side, Vector2 At);

    private readonly Dictionary<string, Plot> _byName = new(StringComparer.OrdinalIgnoreCase);

    public readonly List<Plot> Plots = new();

    /// <summary>What the name of each copy is: a place that takes the place of another during a festival.</summary>
    private readonly Dictionary<string, string> _copies = new(StringComparer.OrdinalIgnoreCase);

    public Plot? Of(string name) => _byName.TryGetValue(_copies.TryGetValue(name, out string? real) ? real : name, out Plot? plot) ? plot : null;

    /// <summary>The place that is there today: in some festivals another map takes its place.</summary>
    public static GameLocation? Today(string name)
    {
        foreach (string festival in Game1.netWorldState.Value.ActivePassiveFestivals)
        {
            if (Utility.TryGetPassiveFestivalData(festival, out var data) && Game1.dayOfMonth >= data.StartDay && Game1.dayOfMonth <= data.EndDay && data.Season == Game1.season
                && data.MapReplacements?.TryGetValue(name, out string? other) == true && Game1.getLocationFromName(other) is { } copy)
                return copy;
        }
        return Game1.getLocationFromName(name);
    }

    /// <summary>Draws the sky of this farm. Only from the main thread.</summary>
    public static Atlas Draw()
    {
        var atlas = new Atlas();
        foreach (var festival in DataLoader.PassiveFestivals(Game1.content).Values)
        {
            foreach ((string real, string copy) in festival.MapReplacements ?? new Dictionary<string, string>())
                atlas._copies[copy] = real;
        }
        foreach (GameLocation place in Game1.locations)
        {
            if (!place.IsOutdoors || place.IsTemporary || place.Map is not { Layers.Count: > 0 } map || atlas._copies.ContainsKey(place.NameOrUniqueName) || atlas._byName.ContainsKey(place.NameOrUniqueName))
                continue;
            int cols = map.Layers[0].LayerWidth, rows = map.Layers[0].LayerHeight;
            MapAreaPositionWithContext? found = WorldMapManager.GetPositionData(place, new Point(cols / 2, rows / 2));
            var plot = new Plot(place.NameOrUniqueName, cols, rows, found?.GetMapPixelPosition(), found?.Data.Region.Id);
            atlas._byName[plot.Name] = plot;
            atlas.Plots.Add(plot);
        }
        List<Way> ways = atlas.Ways();

        // a place that is in no map and that nobody can walk to is not a place: a stage for a scene, an arena
        var reached = ways.Select(static each => each.To).ToHashSet();
        atlas.Plots.RemoveAll(each => each.OnMap == null && !reached.Contains(each));
        foreach (string lost in atlas._byName.Where(pair => !atlas.Plots.Contains(pair.Value)).Select(static pair => pair.Key).ToList())
            atlas._byName.Remove(lost);
        ways.RemoveAll(each => !atlas.Plots.Contains(each.From));
        atlas.Arrange(ways);
        return atlas;
    }

    // ------------------------------------------------------------------ the ways on foot
    /// <summary>Every way from one place to another, straight or through the inside of something.</summary>
    private List<Way> Ways()
    {
        var ways = new List<Way>();
        var insides = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (GameLocation place in Game1.locations)
        {
            bool isInside = !_byName.TryGetValue(place.NameOrUniqueName, out Plot? from);
            if (isInside && place.IsOutdoors)
                continue;
            foreach ((string to, Point tile) in Exits(place))
            {
                if (isInside)
                {
                    if (!insides.TryGetValue(place.NameOrUniqueName, out List<string>? list))
                        insides[place.NameOrUniqueName] = list = new List<string>();
                    list.Add(to);
                }
                else if (Of(to) is { } plot && !ReferenceEquals(plot, from))
                {
                    ways.Add(new Way(from!, plot, SideOf(from!, tile), new Vector2(tile.X, tile.Y)));
                }
            }
        }
        // a tunnel, a station: in by one door and out by another, up to three rooms later
        foreach (Plot from in Plots)
        {
            if (Game1.getLocationFromName(from.Name) is not { } place)
                continue;
            foreach ((string first, Point tile) in Exits(place))
            {
                if (Of(first) != null)
                    continue;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { first };
                var next = new Queue<(string Room, int Deep)>();
                next.Enqueue((first, 0));
                while (next.TryDequeue(out (string Room, int Deep) here))
                {
                    if (!insides.TryGetValue(here.Room, out List<string>? doors))
                        continue;
                    foreach (string door in doors)
                    {
                        if (Of(door) is { } plot)
                        {
                            if (!ReferenceEquals(plot, from))
                                ways.Add(new Way(from, plot, SideOf(from, tile), new Vector2(tile.X, tile.Y)));
                        }
                        else if (here.Deep < 2 && seen.Add(door))
                        {
                            next.Enqueue((door, here.Deep + 1));
                        }
                    }
                }
            }
        }
        return ways;
    }

    private static IEnumerable<(string To, Point Tile)> Exits(GameLocation place)
    {
        foreach (Warp warp in place.warps)
        {
            if (!warp.npcOnly.Value && !string.IsNullOrEmpty(warp.TargetName))
                yield return (warp.TargetName, new Point(warp.X, warp.Y));
        }
        foreach (var door in place.doors.Pairs)
        {
            if (!string.IsNullOrEmpty(door.Value))
                yield return (door.Value, door.Key);
        }
    }

    /// <summary>The side of a place where a tile is; zero when it is in the middle.</summary>
    private static Point SideOf(Plot plot, Point tile)
    {
        int west = tile.X, east = plot.Cols - 1 - tile.X, north = tile.Y, south = plot.Rows - 1 - tile.Y, least = Math.Min(Math.Min(west, east), Math.Min(north, south));
        if (least > 6)
            return Point.Zero;
        return least == west ? new Point(-1, 0) : least == east ? new Point(1, 0) : least == north ? new Point(0, -1) : new Point(0, 1);
    }

    // ------------------------------------------------------------------ the order of the sky
    private void Arrange(List<Way> ways)
    {
        // the places of the same map keep their order; each of the others goes on its own
        var groups = new List<Group>();
        var byRegion = new Dictionary<string, Group>(StringComparer.Ordinal);
        var groupOf = new Dictionary<Plot, Group>();
        foreach (Plot plot in Plots)
        {
            Group? group = null;
            if (plot.Region != null && !byRegion.TryGetValue(plot.Region, out group))
                byRegion[plot.Region] = group = new Group();
            group ??= new Group();
            if (group.Plots.Count == 0)
                groups.Add(group);
            group.Plots.Add(plot);
            groupOf[plot] = group;
        }
        foreach (Group group in groups)
            Lay(group.Plots);

        var placed = new List<Plot>();
        void Fix(Group group)
        {
            group.Placed = true;
            placed.AddRange(group.Plots);
        }
        Group home = Of("Farm") is { } farm ? groupOf[farm] : groups.OrderByDescending(static each => each.Plots.Count).First();
        Fix(home);
        while (true)
        {
            // first whatever is next to something that is already in its place
            Way? way = null;
            foreach (Way each in ways)
            {
                if (groupOf[each.From].Placed && !groupOf[each.To].Placed && (way == null || way.Value.Side == Point.Zero && each.Side != Point.Zero))
                    way = each;
            }
            Group? next = way is { } found ? groupOf[found.To] : groups.Find(static each => !each.Placed);
            if (next == null)
                break;
            Vector2 wish = way is { } link ? Beside(link) : Aside(next, placed);
            Settle(next.Plots, wish, placed, GroupGap);
            Fix(next);
        }
    }

    /// <summary>How much a group has to move so the place that a way leads to is just outside the side where the way begins.</summary>
    private static Vector2 Beside(Way way)
    {
        Plot a = way.From, b = way.To;
        Vector2 corner = way.Side switch
        {
            { X: -1 } => new(a.X - GroupGap - b.Cols, a.Y + way.At.Y - b.Rows / 2f),
            { X: 1 } => new(a.X + a.Cols + GroupGap, a.Y + way.At.Y - b.Rows / 2f),
            { Y: -1 } => new(a.X + way.At.X - b.Cols / 2f, a.Y - GroupGap - b.Rows),
            { Y: 1 } => new(a.X + way.At.X - b.Cols / 2f, a.Y + a.Rows + GroupGap),
            _ => a.Middle - new Vector2(b.Cols, b.Rows) / 2f
        };
        return corner - new Vector2(b.X, b.Y);
    }

    /// <summary>A group that nothing leads to: the island of the south goes to the sea, and any other as near the valley as it fits.</summary>
    private static Vector2 Aside(Group group, List<Plot> placed)
    {
        var middle = new Vector2(group.Plots.Average(static each => each.Middle.X), group.Plots.Average(static each => each.Middle.Y));
        Plot home = placed.Find(static each => each.Name == "Town") ?? placed[0];
        if (group.Plots[0].Region != "GingerIsland")
            return home.Middle - middle;
        return new Vector2(home.Middle.X - middle.X, placed.Max(static each => each.Y + each.Rows) + GroupGap * 2f - group.Plots.Min(static each => each.Y));
    }

    /// <summary>Puts some places, all together, in the free sky that is nearest to where they would like to be.</summary>
    private static void Settle(List<Plot> plots, Vector2 wish, List<Plot> placed, float gap)
    {
        bool IsFree(Vector2 by)
        {
            foreach (Plot mine in plots)
            {
                foreach (Plot other in placed)
                {
                    if (mine.X + by.X < other.X + other.Cols + gap && mine.X + by.X + mine.Cols + gap > other.X && mine.Y + by.Y < other.Y + other.Rows + gap && mine.Y + by.Y + mine.Rows + gap > other.Y)
                        return false;
                }
            }
            return true;
        }

        Vector2 best = wish;
        for (int ring = 0; ring < 400; ring++)
        {
            bool found = false;
            for (int k = 0; k < (ring == 0 ? 1 : 48) && !found; k++)
            {
                (float sin, float cos) = MathF.SinCos(k * MathF.Tau / 48f);
                Vector2 by = wish + new Vector2(cos, sin) * (ring * 9f);
                if (IsFree(by))
                    (best, found) = (by, true);
            }
            if (found)
                break;
        }
        foreach (Plot plot in plots)
            (plot.X, plot.Y) = (MathF.Round(plot.X + best.X), MathF.Round(plot.Y + best.Y));
    }

    /// <summary>The places of the game keep the shape that everybody knows, and the ones that other mods put on the same map look for room around them.</summary>
    private static void Lay(List<Plot> plots)
    {
        List<Plot> usual = plots.FindAll(static each => Usual.Contains(each.Name));
        if (usual.Count < 2)
        {
            Spread(plots);
            return;
        }
        float scale = Spread(usual);
        foreach (Plot plot in plots.Except(usual).OrderByDescending(static each => each.Cols * each.Rows).ToList())
        {
            // as far from its nearest neighbor as the map says, wherever that one has ended up
            Plot near = usual.OrderBy(each => Vector2.DistanceSquared(each.OnMap!.Value, plot.OnMap!.Value)).First();
            Settle(new List<Plot> { plot }, near.Middle + (plot.OnMap!.Value - near.OnMap!.Value) * scale - new Vector2(plot.Cols, plot.Rows) / 2f, usual, Gap);
            usual.Add(plot);
        }
    }

    /// <summary>From the map of the game to tiles: as close as they can be, and then apart until there is sky between all of them.</summary>
    /// <returns>How many tiles each dot of the map has.</returns>
    private static float Spread(List<Plot> plots)
    {
        if (plots.Count == 1)
        {
            (plots[0].X, plots[0].Y) = (0f, 0f);
            return 0.5f;
        }
        // how many tiles each dot of the map has to have, for the neighbors of each place not to touch it
        var needs = new List<float>();
        foreach (Plot plot in plots)
        {
            float least = float.MaxValue;
            foreach (Plot other in plots)
            {
                if (ReferenceEquals(plot, other))
                    continue;
                Vector2 apart = plot.OnMap!.Value - other.OnMap!.Value;
                float x = MathF.Abs(apart.X), y = MathF.Abs(apart.Y);
                float need = MathF.Min(x < 1f ? float.MaxValue : ((plot.Cols + other.Cols) / 2f + Gap) / x, y < 1f ? float.MaxValue : ((plot.Rows + other.Rows) / 2f + Gap) / y);
                least = MathF.Min(least, need);
            }
            if (least < float.MaxValue)
                needs.Add(least);
        }
        needs.Sort();
        float scale = needs.Count == 0 ? 0.5f : Math.Clamp(needs[needs.Count / 2], 0.2f, 0.9f);
        foreach (Plot plot in plots)
            (plot.X, plot.Y) = (plot.OnMap!.Value.X * scale - plot.Cols / 2f, plot.OnMap.Value.Y * scale - plot.Rows / 2f);

        for (int round = 0; round < 900; round++)
        {
            bool moved = false;
            for (int i = 0; i < plots.Count; i++)
            {
                for (int j = i + 1; j < plots.Count; j++)
                {
                    Plot a = plots[i], b = plots[j];
                    Vector2 apart = b.Middle - a.Middle;
                    float x = (a.Cols + b.Cols) / 2f + Gap - MathF.Abs(apart.X), y = (a.Rows + b.Rows) / 2f + Gap - MathF.Abs(apart.Y);
                    if (x <= 0.01f || y <= 0.01f)
                        continue;
                    moved = true;
                    // the small one moves more than the big one
                    float weight = b.Cols * b.Rows / (float)(a.Cols * a.Rows + b.Cols * b.Rows), step = 0.55f;
                    if (x < y)
                    {
                        float way = apart.X < 0f ? -x : x;
                        a.X -= way * weight * step;
                        b.X += way * (1f - weight) * step;
                    }
                    else
                    {
                        float way = apart.Y < 0f ? -y : y;
                        a.Y -= way * weight * step;
                        b.Y += way * (1f - weight) * step;
                    }
                }
            }
            if (!moved)
                break;
        }
        foreach (Plot plot in plots)
            (plot.X, plot.Y) = (MathF.Round(plot.X), MathF.Round(plot.Y));
        return scale;
    }
}
