using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;

namespace ValleyBuddies.Systems.Swim;

/// <summary>Where one can bathe in a place: the water itself, and the tiles through which one goes in and out.</summary>
internal sealed class SwimPlace
{
    /// <summary>A way in: the last dry tile and the first one with deep water.</summary>
    internal readonly record struct Way(Point Dry, Point Wet)
    {
        /// <summary>The direction, as the game counts them, that takes one out of the water.</summary>
        internal int Out => Wet.Y > Dry.Y ? 0 : Wet.X < Dry.X ? 1 : Wet.Y < Dry.Y ? 2 : 3;
    }

    /// <summary>How far from the shore one can swim, in tiles.</summary>
    private const int Far = 9;

    private static readonly Point[] Sides = { new(0, 1), new(-1, 0), new(1, 0), new(0, -1) };
    private static readonly Dictionary<string, (xTile.Map Map, SwimPlace Water)> Known = new(StringComparer.Ordinal);

    /// <summary>Every tile where one swims, with the number of its pool: two waters with a pier between them are two pools.</summary>
    private readonly Dictionary<Point, int> _water = new();
    private readonly List<Way> _ways = new();

    private SwimPlace(GameLocation place)
    {
        int wide = place.map.Layers[0].LayerWidth, tall = place.map.Layers[0].LayerHeight;
        bool isPool = IsPool(place);
        for (int y = 0; y < tall; y++)
        {
            for (int x = 0; x < wide; x++)
            {
                if (isPool)
                    AddSteps(place, x, y);
                else
                    AddFoam(place, x, y);
            }
        }
        Spread(place, isPool);
        NumberPools();
    }

    internal static bool IsPool(GameLocation? place) =>
        place is BathHousePool || place?.NameOrUniqueName?.Contains("BathHouse_Pool", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool IsSeaside(GameLocation? place)
    {
        if (place is not { IsOutdoors: true })
            return false;
        string name = place.NameOrUniqueName ?? string.Empty;
        return place is Beach || name.Contains("Beach", StringComparison.OrdinalIgnoreCase)
            || name.Contains("IslandSouth", StringComparison.OrdinalIgnoreCase) || name.Contains("IslandWest", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nobody goes into the sea in the rain or in the winter. On the island it is always summer.</summary>
    internal static bool IsGoodWeather(GameLocation place) => !place.IsRainingHere() && !place.IsSnowingHere() && place.GetSeason() != Season.Winter;

    /// <summary>The water of a place, or nothing where nobody bathes.</summary>
    internal static SwimPlace? Of(GameLocation? place)
    {
        if (place?.map is not { } map || !IsPool(place) && !IsSeaside(place))
            return null;
        string name = place.NameOrUniqueName;
        if (!Known.TryGetValue(name, out var known) || !ReferenceEquals(known.Map, map))
            Known[name] = known = (map, new SwimPlace(place));
        return known.Water._ways.Count > 0 ? known.Water : null;
    }

    internal static void Forget() => Known.Clear();

    /// <summary>Whoever is still in the water when something takes them away ends up on dry land.</summary>
    internal static void BringOut(NPC who)
    {
        bool wasSwimming = who.swimming.Value;
        who.swimming.Value = false;
        who.drawOffset = Vector2.Zero;
        if (wasSwimming && Of(who.currentLocation) is { } water && water.IsWater(who.TilePoint))
            who.Position = water.Nearest(who.Tile, who.TilePoint).Dry.ToVector2() * 64f;
    }

    internal static Point TileOf(Vector2 feet) => new((int)MathF.Floor(feet.X / 64f), (int)MathF.Floor(feet.Y / 64f));

    internal static Vector2 CenterOf(Point tile) => new(tile.X * 64f + 32f, tile.Y * 64f + 32f);

    internal bool IsWater(Point tile) => _water.ContainsKey(tile);

    internal bool IsSamePool(Point one, Point other) => _water.TryGetValue(one, out int a) && _water.TryGetValue(other, out int b) && a == b;

    /// <summary>The way into the water from this dry tile, if there is one.</summary>
    internal Way? WayIn(Point dry)
    {
        foreach (Way way in _ways)
        {
            if (way.Dry == dry)
                return way;
        }
        return null;
    }

    /// <summary>The way out for somebody in this tile who pushes that way.</summary>
    internal Way? WayOut(Point wet, List<int> directions)
    {
        foreach (Way way in _ways)
        {
            if (way.Wet == wet && directions.Contains(way.Out))
                return way;
        }
        return null;
    }

    /// <summary>The nearest way in or out. With <paramref name="inside"/>, only those of that same pool.</summary>
    internal Way Nearest(Vector2 tile, Point? inside = null)
    {
        int pool = inside is { } wet && _water.TryGetValue(wet, out int found) ? found : -1;
        Way best = _ways[0];
        float least = float.MaxValue;
        foreach (Way way in _ways)
        {
            if (pool >= 0 && _water[way.Wet] != pool)
                continue;
            float far = Vector2.DistanceSquared(way.Wet.ToVector2(), tile);
            if (far < least)
                (best, least) = (way, far);
        }
        return best;
    }

    /// <summary>The next tile to swim to when there is something in the middle.</summary>
    internal Point Next(Point from, Point to)
    {
        if (!_water.ContainsKey(to))
            return from;
        var seen = new HashSet<Point> { to };
        var line = new Queue<Point>();
        line.Enqueue(to);
        while (line.TryDequeue(out Point tile))
        {
            foreach (Point side in Sides)
            {
                Point next = new(tile.X + side.X, tile.Y + side.Y);
                if (next == from)
                    return tile;
                if (_water.ContainsKey(next) && seen.Add(next))
                    line.Enqueue(next);
            }
        }
        return from;
    }

    private static bool IsWalked(GameLocation place, int x, int y) => place.isTileOnMap(x, y) && place.isTilePassable(new xTile.Dimensions.Location(x, y), Game1.viewport);

    private static bool IsOpenSea(GameLocation place, int x, int y) => IsWalked(place, x, y) && place.isWaterTile(x, y) && !place.hasTileAt(x, y, "Buildings");

    /// <summary>The spa: the steps are where the game itself changes from walking to swimming.</summary>
    private void AddSteps(GameLocation place, int x, int y)
    {
        if (place.doesTileHaveProperty(x, y, "TouchAction", "Back")?.StartsWith("PoolEntrance", StringComparison.Ordinal) == true)
            _ways.Add(new Way(new Point(x, y - 1), new Point(x, y)));
    }

    /// <summary>A beach: the foam is water that one walks on, and the sea begins after a line that nobody crosses.</summary>
    private void AddFoam(GameLocation place, int x, int y)
    {
        if (!place.isWaterTile(x, y) || !place.hasTileAt(x, y, "Buildings") || !IsWalked(place, x, y))
            return;
        foreach (Point side in Sides)
        {
            for (int step = 1; step <= 3; step++)
            {
                int nextX = x + side.X * step, nextY = y + side.Y * step;
                if (IsOpenSea(place, nextX, nextY))
                {
                    _ways.Add(new Way(new Point(x, y), new Point(nextX, nextY)));
                    break;
                }
                // sand, more foam or the edge of the map: the sea does not begin on this side
                if (!place.isTileOnMap(nextX, nextY) || !place.isWaterTile(nextX, nextY) || IsWalked(place, nextX, nextY))
                    break;
            }
        }
    }

    private void Spread(GameLocation place, bool isPool)
    {
        var steps = new HashSet<Point>();
        var line = new Queue<(Point Tile, int Depth)>();
        foreach (Way way in _ways)
        {
            steps.Add(way.Dry);
            if (_water.TryAdd(way.Wet, -1))
                line.Enqueue((way.Wet, 0));
        }
        while (line.TryDequeue(out var here))
        {
            if (!isPool && here.Depth >= Far)
                continue;
            foreach (Point side in Sides)
            {
                Point tile = new(here.Tile.X + side.X, here.Tile.Y + side.Y);
                if (steps.Contains(tile) || _water.ContainsKey(tile) || !(isPool ? IsWalked(place, tile.X, tile.Y) : IsOpenSea(place, tile.X, tile.Y)))
                    continue;
                _water.Add(tile, -1);
                line.Enqueue((tile, here.Depth + 1));
            }
        }
    }

    private void NumberPools()
    {
        int pool = 0;
        var line = new Queue<Point>();
        foreach (Way way in _ways)
        {
            if (_water[way.Wet] >= 0)
                continue;
            _water[way.Wet] = pool;
            line.Enqueue(way.Wet);
            while (line.TryDequeue(out Point here))
            {
                foreach (Point side in Sides)
                {
                    Point tile = new(here.X + side.X, here.Y + side.Y);
                    if (!_water.TryGetValue(tile, out int number) || number >= 0)
                        continue;
                    _water[tile] = pool;
                    line.Enqueue(tile);
                }
            }
            pool++;
        }
    }
}
