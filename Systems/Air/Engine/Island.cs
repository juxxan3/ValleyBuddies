using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Air.Engine;

/// <summary>How something stands on the ground.</summary>
internal enum Shape : byte
{
    /// <summary>Always faces whoever looks: a tree, a lamp, a neighbor.</summary>
    Stand,

    /// <summary>Always faces south: a fence, a sign.</summary>
    Fence,

    /// <summary>Has walls and a roof.</summary>
    House,

    /// <summary>A cloud: it has its own light and comes apart when it is too close.</summary>
    Cloud,

    /// <summary>Always goes from north to south: the side of a fence. As the map of always, it is what was drawn there.</summary>
    Side
}

/// <summary>Whether something is there both in the map of always and in the world that stands, or only in one of them.</summary>
internal enum Only : byte
{
    Both,
    Map,
    World
}

/// <summary>Something that stands on an island. Everything is in tiles.</summary>
internal sealed class Piece
{
    public Picture Art = null!;

    /// <summary>The middle, the line of the feet and the height of the ground there.</summary>
    public float X, Foot, Base;

    /// <summary>How much of that height is a hill, and goes away when the island is folded.</summary>
    public float Hill;

    /// <summary>Half its width, its height and, for a house, how deep it is and where the roof begins.</summary>
    public float Half, High, Deep, Eave;

    public Shape Shape;
    public bool Flip;

    /// <summary>For a roof that ends in a point: how high the drawing gets every eight pixels, and its tiles.</summary>
    public float[]? Outline;

    /// <summary>The tiles of that roof or, for the side of a fence, the fence as it is seen from there.</summary>
    public Picture? Roof;

    /// <summary>The same house without the holes that its drawing has: from the side one would see through them.</summary>
    public Picture? Body;

    /// <summary>The walls of its sides, from the ground up to where the roof begins there.</summary>
    public Picture? West, East;

    public Only Only;

    /// <summary>Whether the wind moves it.</summary>
    public bool Sway;

    /// <summary>How transparent it is, from 0 to 16.</summary>
    public byte Veil;

    /// <summary>How much light of the lamps it gets when it is dark.</summary>
    public byte Lamp;

    /// <summary>It has been cut since the island was built, and it is not painted any more. It is the only thing that can change in one that is being shown.</summary>
    public volatile bool IsGone;
}

/// <summary>A flat piece of ground, a slope or a wall: four corners and the drawing that goes on them.</summary>
internal readonly struct Slab
{
    public enum Kind : byte { Ground, Wall, Leaves, Falls }

    public readonly Vector3 A, B, C, D, Middle;
    public readonly Vector2 Ta, Tb, Tc, Td;
    public readonly float Radius;
    public readonly Kind Type;
    public readonly short Tone;
    public readonly Picture? Art;

    public Slab(Kind type, int tone, Vector3 a, Vector2 ta, Vector3 b, Vector2 tb, Vector3 c, Vector2 tc, Vector3 d, Vector2 td, Picture? art = null)
    {
        (Type, Tone, Art) = (type, (short)tone, art);
        (A, B, C, D) = (a, b, c, d);
        (Ta, Tb, Tc, Td) = (ta, tb, tc, td);
        Middle = (a + b + c + d) / 4f;
        Radius = MathF.Sqrt(MathF.Max(MathF.Max(Vector3.DistanceSquared(a, Middle), Vector3.DistanceSquared(b, Middle)), MathF.Max(Vector3.DistanceSquared(c, Middle), Vector3.DistanceSquared(d, Middle))));
    }
}

/// <summary>
/// A place of the game turned into a model that floats in the sky: the ground in one sheet with its hills and, apart, everything
/// that stands on it. Once it is built nothing changes in it, so it can be painted while the game goes on.
/// </summary>
internal sealed class Island
{
    /// <summary>Pixels of a tile, and small copies of the ground.</summary>
    public const int T = 16, Levels = 5;

    /// <summary>What the alpha of the ground says: this is water, and here there is nothing.</summary>
    public const uint Water = 250, Nothing = 240;

    /// <summary>Side of the squares in which what stands is kept, to skip at once whatever is not seen.</summary>
    public const int CellSide = 16;

    public sealed class Cell
    {
        public Vector3 Middle;
        public float Radius;
        public Piece[] Pieces = Array.Empty<Piece>();
    }

    public readonly string Name;
    public readonly int Cols, Rows;

    /// <summary>Where its corner is in the sky, in tiles, and how high it floats.</summary>
    public float X, Y;

    /// <summary>How much higher than the others it floats.</summary>
    public float Lift { get; init; }

    public uint[][] Ground = Array.Empty<uint[]>();

    /// <summary>The first sheet of the ground that it has: from far away the big ones are let go.</summary>
    public int Least;

    /// <summary>How high the south edge of each tile is, and how much it climbs until the north one.</summary>
    public sbyte[] High = Array.Empty<sbyte>(), Climb = Array.Empty<sbyte>();

    /// <summary>How high whoever flies has to be over each tile not to hit anything: hills, thick forests and roofs.</summary>
    public float[] Tops = Array.Empty<float>();

    /// <summary>The top of a tile in which there is no ground at all.</summary>
    public const float Bottomless = -99f;

    public Slab[] Slabs = Array.Empty<Slab>();
    public Cell[] Cells = Array.Empty<Cell>();

    /// <summary>The tops of the chimneys, seen from the south and from the north: both walls of a house have the same drawing.</summary>
    public readonly List<(Vector3 Front, Vector3 Back)> Smokes = new();

    /// <summary>The rock of its walls.</summary>
    public Picture? Rock;

    /// <summary>The light of the lamps on the ground, four by four in each tile; null when there are none.</summary>
    public byte[]? Lamps;

    public Island(string name, int cols, int rows)
    {
        (Name, Cols, Rows) = (name, cols, rows);
    }

    public Vector2 Middle => new(X + Cols / 2f, Y + Rows / 2f);

    public bool Has(float x, float y) => x >= X && y >= Y && x < X + Cols && y < Y + Rows;

    /// <summary>How high the ground is at a point of the sky.</summary>
    public float HighAt(float x, float y)
    {
        if (High.Length == 0 || !Has(x, y))
            return Lift;
        float lx = x - X, ly = y - Y;
        int at = (int)ly * Cols + (int)lx;
        return Lift + High[at] + Climb[at] * (1f - (ly - MathF.Floor(ly)));
    }

    /// <summary>How high whoever flies over that point has to be.</summary>
    public float TopAt(float x, float y) => Tops.Length == 0 || !Has(x, y) ? Lift : Lift + Tops[(int)(y - Y) * Cols + (int)(x - X)];

    /// <summary>The same island without its two biggest sheets: they are almost all of what it takes up, and from far away nobody misses them.</summary>
    public Island Light()
    {
        var copy = (Island)MemberwiseClone();
        copy.Ground = (uint[][])Ground.Clone();
        for (int n = 0; n < 2; n++)
            copy.Ground[n] = Array.Empty<uint>();
        copy.Least = 2;
        return copy;
    }

    /// <summary>The same island with a ground of its own, to paint on it: the other one does not change.</summary>
    public Island Copy()
    {
        var copy = (Island)MemberwiseClone();
        copy.Ground = (uint[][])Ground.Clone();
        copy.Ground[0] = (uint[])Ground[0].Clone();
        return copy;
    }

    public byte LampAt(float x, float y)
    {
        if (Lamps == null || !Has(x, y))
            return 0;
        return Lamps[(int)((y - Y) * 4f) * Cols * 4 + (int)((x - X) * 4f)];
    }

    /// <summary>Makes the small copies of the ground. What is water or nothing in one of the four is so in the copy.</summary>
    public void Shrink()
    {
        for (int n = 1; n < Levels; n++)
        {
            int full = Cols * T >> (n - 1), w = Cols * T >> n, h = Rows * T >> n;
            uint[] from = Ground[n - 1], to = Ground[n] = new uint[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * 2 * full + x * 2;
                    uint p = from[i], q = from[i + 1], r = from[i + full], s = from[i + full + 1];
                    uint odd = ((p & 0xff00ff) + (q & 0xff00ff) + (r & 0xff00ff) + (s & 0xff00ff)) >> 2 & 0xff00ff;
                    uint even = ((p >> 8 & 0xff) + (q >> 8 & 0xff) + (r >> 8 & 0xff) + (s >> 8 & 0xff)) >> 2 & 0xff;
                    to[y * w + x] = odd | even << 8 | Math.Min(Math.Min(p >> 24, q >> 24), Math.Min(r >> 24, s >> 24)) << 24;
                }
            }
        }
    }

    /// <summary>Keeps what stands in squares, so the ones that are not seen are skipped at once.</summary>
    public void Sort(IEnumerable<Piece> pieces)
    {
        var by = new Dictionary<(int, int), List<Piece>>();
        foreach (Piece piece in pieces)
        {
            var key = ((int)MathF.Floor(piece.X / CellSide), (int)MathF.Floor(piece.Foot / CellSide));
            if (!by.TryGetValue(key, out List<Piece>? list))
                by[key] = list = new List<Piece>();
            list.Add(piece);
        }
        var cells = new List<Cell>();
        foreach (List<Piece> list in by.Values)
        {
            var low = new Vector3(float.MaxValue);
            var top = new Vector3(float.MinValue);
            foreach (Piece piece in list)
            {
                low = Vector3.Min(low, new Vector3(piece.X - piece.Half, piece.Foot - piece.Deep, piece.Base));
                top = Vector3.Max(top, new Vector3(piece.X + piece.Half, piece.Foot, piece.Base + piece.High));
            }
            cells.Add(new Cell { Middle = (low + top) / 2f, Radius = Vector3.Distance(low, top) / 2f + 1f, Pieces = list.ToArray() });
        }
        Cells = cells.ToArray();
    }
}
