using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>What there is on a tile for somebody who comes on wheels.</summary>
internal enum Lot : byte
{
    Open,

    /// <summary>One can go over it, but it holds the wheels: crops, tall grass.</summary>
    Soft,

    /// <summary>Weeds, twigs, stones, what grows by itself: on a copy of the place nobody misses them.</summary>
    Litter,

    /// <summary>A tree, and a big rock or stump: they can be left out of the copy, but it is better to go around them.</summary>
    Tree, Rock,

    Water, Wall,

    /// <summary>There is no ground at all.</summary>
    Void
}

/// <summary>What the wheels sound like and how well they hold.</summary>
internal enum Floor : byte
{
    /// <summary>The map does not say what it is.</summary>
    Plain,
    Earth, Grass, Stone, Wood
}

/// <summary>
/// The ground of a place as a race sees it. The game can only be asked from its own thread, so it is read a little each time; from
/// then on nobody needs the game to look for a way through it.
/// </summary>
internal sealed class Turf
{
    public readonly string Name;
    public readonly int Cols, Rows;
    public readonly Lot[] Lots;
    public readonly Floor[] Floors;

    /// <summary>Where one can get to from the doors and the exits; what is behind the fences of the map is not worth a race.</summary>
    public readonly bool[] Reached;

    /// <summary>Doors: whoever lives there will want to see the race go by.</summary>
    public readonly List<Point> Doors = new();

    /// <summary>Everything has been read.</summary>
    public bool Done { get; private set; }

    private readonly GameLocation _place;
    private readonly IEnumerator<bool> _steps;

    private Turf(GameLocation place, int cols, int rows)
    {
        (_place, Name, Cols, Rows) = (place, place.NameOrUniqueName, cols, rows);
        Lots = new Lot[cols * rows];
        Floors = new Floor[cols * rows];
        Reached = new bool[cols * rows];
        _steps = Read().GetEnumerator();
    }

    /// <summary>Starts to read a place; null when it has no map.</summary>
    public static Turf? Of(GameLocation place)
    {
        if (place.Map is not { Layers.Count: > 0 } map || (map.GetLayer("Back") ?? map.Layers[0]) is not { } first)
            return null;
        return new Turf(place, first.LayerWidth, first.LayerHeight);
    }

    /// <summary>Reads for about that long. Returns whether it has finished.</summary>
    public bool Work(double milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (!Done && clock.Elapsed.TotalMilliseconds < milliseconds)
            Done = !_steps.MoveNext();
        return Done;
    }

    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Cols && y < Rows;

    public Lot At(int x, int y) => Inside(x, y) ? Lots[y * Cols + x] : Lot.Void;

    /// <summary>Whether it stops a wheel, even on a copy.</summary>
    public static bool IsHard(Lot lot) => lot >= Lot.Water;

    /// <summary>Whether it stops a wheel until somebody takes it away.</summary>
    public static bool IsStanding(Lot lot) => lot is Lot.Litter or Lot.Tree or Lot.Rock;

    private IEnumerable<bool> Read()
    {
        for (int y = 0; y < Rows; y++)
        {
            for (int x = 0; x < Cols; x++)
            {
                Lots[y * Cols + x] = LotOf(x, y);
                Floors[y * Cols + x] = FloorOf(x, y);
            }
            yield return true;
        }

        // what takes up more than a tile
        foreach (ResourceClump clump in _place.resourceClumps)
        {
            for (int j = 0; j < clump.height.Value; j++)
            {
                for (int i = 0; i < clump.width.Value; i++)
                    Set((int)clump.Tile.X + i, (int)clump.Tile.Y + j, Lot.Rock);
            }
        }
        foreach (LargeTerrainFeature plant in _place.largeTerrainFeatures)
        {
            Rectangle box = plant.getBoundingBox();
            for (int y = box.Top / 64; y <= (box.Bottom - 1) / 64; y++)
            {
                for (int x = box.Left / 64; x <= (box.Right - 1) / 64; x++)
                    Set(x, y, Lot.Wall);
            }
        }
        yield return true;
        foreach (int start in Starts())
            Flood(start);
        int reached = 0, open = 0;
        for (int k = 0; k < Lots.Length; k++)
        {
            reached += Reached[k] ? 1 : 0;
            open += IsHard(Lots[k]) ? 0 : 1;
        }
        // there are places that one enters in some way of their own: then everything counts
        if (reached < 160 || reached * 6 < open)
        {
            for (int k = 0; k < Lots.Length; k++)
                Reached[k] = !IsHard(Lots[k]);
        }
    }

    private void Set(int x, int y, Lot lot)
    {
        if (Inside(x, y) && !IsHard(Lots[y * Cols + x]))
            Lots[y * Cols + x] = lot;
    }

    private Lot LotOf(int x, int y)
    {
        var tile = new Vector2(x, y);
        bool isWater = _place.isWaterTile(x, y);
        if (!_place.isTilePassable(tile))
            return isWater && !_place.hasTileAt(x, y, "Buildings") ? Lot.Water : _place.hasTileAt(x, y, "Back") || _place.hasTileAt(x, y, "Buildings") ? Lot.Wall : Lot.Void;
        if (!_place.hasTileAt(x, y, "Back") && !_place.hasTileAt(x, y, "Buildings"))
            return Lot.Void;
        if (isWater && !_place.hasTileAt(x, y, "Buildings"))
            return Lot.Water;
        if (_place.IsTileOccupiedBy(tile, CollisionMask.Buildings | CollisionMask.Furniture | CollisionMask.LocationSpecific))
            return Lot.Wall;
        if (_place.objects.TryGetValue(tile, out StardewValley.Object? thing) && !thing.isPassable())
            return thing.IsWeeds() || thing.IsBreakableStone() || thing.IsTwig() || thing.IsSpawnedObject ? Lot.Litter : Lot.Wall;
        if (!_place.terrainFeatures.TryGetValue(tile, out TerrainFeature? feature))
            return Lot.Open;
        return feature switch
        {
            Tree tree => tree.growthStage.Value >= 3 ? Lot.Tree : Lot.Litter,
            FruitTree fruit => fruit.growthStage.Value >= 2 ? Lot.Tree : Lot.Litter,
            Bush => Lot.Tree,
            GiantCrop => Lot.Rock,
            HoeDirt { crop: { } crop } => crop.raisedSeeds.Value ? Lot.Wall : Lot.Soft,
            Grass => Lot.Soft,
            _ => Lot.Open
        };
    }

    private Floor FloorOf(int x, int y) => _place.doesTileHaveProperty(x, y, "Type", "Back") switch
    {
        "Dirt" => Floor.Earth,
        "Grass" => Floor.Grass,
        "Stone" => Floor.Stone,
        "Wood" => Floor.Wood,
        _ => Floor.Plain
    };

    /// <summary>From where one starts to walk there.</summary>
    private List<int> Starts()
    {
        var starts = new List<int>();
        void Add(int x, int y)
        {
            for (int k = 0; k < 9; k++)
            {
                int i = Math.Clamp(x, 0, Cols - 1) + k % 3 - 1, j = Math.Clamp(y, 0, Rows - 1) + k / 3 - 1;
                if (Inside(i, j) && !IsHard(Lots[j * Cols + i]))
                    starts.Add(j * Cols + i);
            }
        }
        foreach (Warp warp in _place.warps)
            Add(warp.X, warp.Y);
        foreach (Point door in _place.doors.Keys)
        {
            Doors.Add(door);
            Add(door.X, door.Y + 1);
        }
        foreach (GameLocation other in Game1.locations)
        {
            foreach (Warp warp in other.warps)
            {
                if (warp.TargetName == Name)
                    Add(warp.TargetX, warp.TargetY);
            }
        }
        return starts;
    }

    private void Flood(int start)
    {
        if (Reached[start])
            return;
        var next = new Queue<int>();
        Reached[start] = true;
        next.Enqueue(start);
        while (next.TryDequeue(out int at))
        {
            int x = at % Cols, y = at / Cols;
            Go(x - 1, y);
            Go(x + 1, y);
            Go(x, y - 1);
            Go(x, y + 1);
        }

        void Go(int x, int y)
        {
            if (!Inside(x, y) || Reached[y * Cols + x] || IsHard(Lots[y * Cols + x]))
                return;
            Reached[y * Cols + x] = true;
            next.Enqueue(y * Cols + x);
        }
    }
}

/// <summary>
/// How far every point of a place is from what stops whoever moves there, and less than zero inside of it. It has no corners: a
/// kart that touches a wall slides along it.
/// </summary>
internal sealed class Field
{
    /// <summary>Farther than this it does not matter how far it is.</summary>
    public const float Most = 4.5f;

    /// <summary>Points in each tile.</summary>
    private const int Part = 2;

    private readonly float[] _far;
    private readonly int _wide, _tall;

    /// <param name="stops">Whether a tile stops; outside of the place everything does.</param>
    public Field(int cols, int rows, Func<int, int, bool> stops)
    {
        (_wide, _tall) = (cols * Part + 1, rows * Part + 1);
        _far = new float[_wide * _tall];
        const int reach = (int)Most + 1;
        int w = cols + 2 * reach, h = rows + 2 * reach;
        var solid = new bool[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = x - reach, j = y - reach;
                solid[y * w + x] = i < 0 || j < 0 || i >= cols || j >= rows || stops(i, j);
            }
        }
        for (int j = 0; j < _tall; j++)
        {
            for (int i = 0; i < _wide; i++)
            {
                float px = i / (float)Part + reach, py = j / (float)Part + reach;
                int cx = (int)px, cy = (int)py;
                float wall = Most * Most, open = Most * Most;
                for (int y = Math.Max(0, cy - reach); y <= Math.Min(h - 1, cy + reach); y++)
                {
                    float dy = MathF.Max(0f, MathF.Max(y - py, py - y - 1f));
                    for (int x = Math.Max(0, cx - reach); x <= Math.Min(w - 1, cx + reach); x++)
                    {
                        float dx = MathF.Max(0f, MathF.Max(x - px, px - x - 1f)), far = dx * dx + dy * dy;
                        if (solid[y * w + x])
                            wall = MathF.Min(wall, far);
                        else
                            open = MathF.Min(open, far);
                    }
                }
                _far[j * _wide + i] = MathF.Sqrt(wall) - MathF.Sqrt(open);
            }
        }
    }

    public float At(float x, float y)
    {
        x = Math.Clamp(x * Part, 0f, _wide - 1.001f);
        y = Math.Clamp(y * Part, 0f, _tall - 1.001f);
        int i = (int)x, j = (int)y, at = j * _wide + i;
        float u = x - i, v = y - j;
        float top = _far[at] + (_far[at + 1] - _far[at]) * u, low = _far[at + _wide] + (_far[at + _wide + 1] - _far[at + _wide]) * u;
        return top + (low - top) * v;
    }

    public float At(Vector2 at) => At(at.X, at.Y);

    /// <summary>The way out: where there is more and more room, with a length of one; nothing in the middle of a wide field.</summary>
    public Vector2 Out(Vector2 at)
    {
        const float step = 0.35f;
        var way = new Vector2(At(at.X + step, at.Y) - At(at.X - step, at.Y), At(at.X, at.Y + step) - At(at.X, at.Y - step));
        float far = way.Length();
        return far < 0.01f ? Vector2.Zero : way / far;
    }
}
