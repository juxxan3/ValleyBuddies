using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The waters of a place where a boat can go somewhere. The whole map is read only once a day; afterwards everything is asked
/// to the chart that was drawn then.
/// </summary>
internal static class BoatWater
{
    /// <summary>With less than this many places for the middle of the boat it would only turn around itself.</summary>
    private const int Least = 60;

    /// <summary>How far the water can be from the farmer, in tiles.</summary>
    private const int Reach = 14;

    /// <summary>What the boat takes of the water around its middle: seen from the side, and going up or down.</summary>
    private const float SideHalf = 136f, SideUp = 40f, SideDown = 31f, TallHalf = 58f, TallUp = 120f, TallDown = 96f;

    private static readonly Dictionary<string, Chart> Charts = new(StringComparer.Ordinal);

    internal static void Forget() => Charts.Clear();

    internal static Chart Of(GameLocation place)
    {
        string name = place.NameOrUniqueName;
        if (!Charts.TryGetValue(name, out Chart? chart))
            Charts[name] = chart = new Chart(place);
        return chart;
    }

    /// <summary>The nearest place for the boat around this tile, if there is a water worth it. A large lake is worth a few more steps than a pond.</summary>
    internal static Point? Near(GameLocation place, Point tile)
    {
        Chart chart = Of(place);
        Point? best = null;
        float most = 0f;
        for (int y = tile.Y - Reach; y <= tile.Y + Reach; y++)
        {
            for (int x = tile.X - Reach; x <= tile.X + Reach; x++)
            {
                int far = (x - tile.X) * (x - tile.X) + (y - tile.Y) * (y - tile.Y), size = far <= Reach * Reach ? chart.SizeAt(x, y) : 0;
                if (size < Least)
                    continue;
                float worth = Math.Min(size, 300) / (4f + MathF.Sqrt(far));
                if (worth > most)
                    (best, most) = (new Point(x, y), worth);
            }
        }
        return best;
    }

    /// <summary>Whether what is under the boat is the sea. Other things live in a river.</summary>
    internal static bool IsSalty(GameLocation place) =>
        place is Beach || place.InIslandContext() || place is Farm && Game1.whichFarm == Farm.beach_layout || place.Name.Contains("Beach", StringComparison.OrdinalIgnoreCase);

    internal static Vector2 Middle(Point tile) => new(tile.X * 64 + 32, tile.Y * 64 + 32);

    internal static Point TileOf(Vector2 world) => new((int)MathF.Floor(world.X / 64f), (int)MathF.Floor(world.Y / 64f));

    /// <summary>What is known of the water of a map.</summary>
    internal sealed class Chart
    {
        private readonly int _wide, _tall;
        private readonly bool[] _sea;
        private readonly int[] _pool;
        private readonly List<int> _sizes = new() { 0 };

        internal Chart(GameLocation place)
        {
            _wide = place.Map?.Layers[0].LayerWidth ?? 0;
            _tall = place.Map?.Layers[0].LayerHeight ?? 0;
            _sea = new bool[_wide * _tall];
            _pool = new int[_wide * _tall];
            xTile.Layers.Layer? walls = place.Map?.GetLayer("Buildings");
            for (int y = 0; y < _tall; y++)
            {
                for (int x = 0; x < _wide; x++)
                {
                    _sea[y * _wide + x] = place.isWaterTile(x, y) && IsBare(walls?.Tiles[x, y]) && !place.hasTileAt(x, y, "Front") && !place.hasTileAt(x, y, "AlwaysFront")
                        && !place.objects.ContainsKey(new Vector2(x, y));
                }
            }

            // every stretch of water where the middle of the boat can go from one end to the other
            var next = new Queue<Point>();
            for (int y = 0; y < _tall; y++)
            {
                for (int x = 0; x < _wide; x++)
                {
                    if (_pool[y * _wide + x] != 0 || !Fits(Middle(new Point(x, y))))
                        continue;
                    int pool = _sizes.Count, size = 0;
                    _pool[y * _wide + x] = pool;
                    next.Enqueue(new Point(x, y));
                    while (next.TryDequeue(out Point at))
                    {
                        size++;
                        for (int side = 0; side < 4; side++)
                        {
                            Point to = Beside(at, side);
                            if (to.X < 0 || to.Y < 0 || to.X >= _wide || to.Y >= _tall || _pool[to.Y * _wide + to.X] != 0 || !Fits(Middle(to)))
                                continue;
                            _pool[to.Y * _wide + to.X] = pool;
                            next.Enqueue(to);
                        }
                    }
                    _sizes.Add(size);
                }
            }
        }

        /// <summary>
        /// Whether nothing stands there. Some maps cover a whole lake with tiles of the game's sheet that have nothing drawn in
        /// them, or a thread of foam: they only keep people from walking in, and a boat does not mind them.
        /// </summary>
        private static bool IsBare(xTile.Tiles.Tile? wall) =>
            wall == null || (wall.TileIndex is 628 or 629 or 734 or 759 && wall.TileSheet.ImageSource.Contains("outdoorsTileSheet", StringComparison.OrdinalIgnoreCase));

        private static Point Beside(Point at, int side) => new(at.X + (side == 1 ? 1 : side == 3 ? -1 : 0), at.Y + (side == 2 ? 1 : side == 0 ? -1 : 0));

        /// <summary>Open water, with nothing over it.</summary>
        internal bool IsSea(int x, int y) => x >= 0 && y >= 0 && x < _wide && y < _tall && _sea[y * _wide + x];

        internal bool IsSea(Vector2 world) => IsSea((int)MathF.Floor(world.X / 64f), (int)MathF.Floor(world.Y / 64f));

        /// <summary>The stretch of water this tile belongs to; zero when the boat does not fit there.</summary>
        internal int PoolAt(int x, int y) => x >= 0 && y >= 0 && x < _wide && y < _tall ? _pool[y * _wide + x] : 0;

        internal int SizeAt(int x, int y) => _sizes[PoolAt(x, y)];

        /// <summary>Whether the boat fits with its middle here.</summary>
        internal bool Fits(Vector2 at) => Holds(at.X - SideHalf, at.Y - SideUp, at.X + SideHalf, at.Y + SideDown);

        /// <summary>Whether it could also turn its bow up or down.</summary>
        internal bool FitsTall(Vector2 at) => Holds(at.X - TallHalf, at.Y - TallUp, at.X + TallHalf, at.Y + TallDown);

        private bool Holds(float left, float top, float right, float bottom)
        {
            int toX = (int)MathF.Floor(right / 64f), toY = (int)MathF.Floor(bottom / 64f);
            for (int y = (int)MathF.Floor(top / 64f); y <= toY; y++)
            {
                for (int x = (int)MathF.Floor(left / 64f); x <= toX; x++)
                {
                    if (!IsSea(x, y))
                        return false;
                }
            }
            return true;
        }

        /// <summary>How far every place of this water is from one of them, rowing. Where the boat cannot go it says -1.</summary>
        internal int[] Far(Point from)
        {
            var far = new int[_wide * _tall];
            Array.Fill(far, -1);
            int pool = PoolAt(from.X, from.Y);
            if (pool == 0)
                return far;
            var next = new Queue<Point>();
            far[from.Y * _wide + from.X] = 0;
            next.Enqueue(from);
            while (next.TryDequeue(out Point at))
            {
                int step = far[at.Y * _wide + at.X] + 1;
                for (int side = 0; side < 4; side++)
                {
                    Point to = Beside(at, side);
                    if (PoolAt(to.X, to.Y) != pool || far[to.Y * _wide + to.X] >= 0)
                        continue;
                    far[to.Y * _wide + to.X] = step;
                    next.Enqueue(to);
                }
            }
            return far;
        }

        internal int At(int[] far, Point tile) => tile.X >= 0 && tile.Y >= 0 && tile.X < _wide && tile.Y < _tall ? far[tile.Y * _wide + tile.X] : -1;

        /// <summary>All the places of a map of distances between these two.</summary>
        internal List<Point> Between(int[] far, int least, int most)
        {
            var all = new List<Point>();
            for (int i = 0; i < far.Length; i++)
            {
                if (far[i] >= least && far[i] <= most)
                    all.Add(new Point(i % _wide, i / _wide));
            }
            return all;
        }

        /// <summary>The place of the same water that is nearest to a point of the map.</summary>
        internal Point Nearest(Vector2 world, int pool)
        {
            Point tile = TileOf(world), best = tile;
            if (PoolAt(tile.X, tile.Y) == pool)
                return tile;
            int least = int.MaxValue;
            for (int i = 0; i < _pool.Length; i++)
            {
                if (_pool[i] != pool)
                    continue;
                int x = i % _wide - tile.X, y = i / _wide - tile.Y, far = x * x + y * y;
                if (far < least)
                    (best, least) = (new Point(i % _wide, i / _wide), far);
            }
            return best;
        }

        /// <summary>The next places on the way down a map of distances: where to point the bow.</summary>
        internal Point Ahead(int[] far, Point from, int steps)
        {
            Point at = from;
            for (int i = 0; i < steps; i++)
            {
                Point best = at;
                for (int side = 0; side < 4; side++)
                {
                    Point to = Beside(at, side);
                    int there = At(far, to);
                    if (there >= 0 && there < At(far, best))
                        best = to;
                }
                if (best == at)
                    break;
                at = best;
            }
            return at;
        }
    }
}
